using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Net;
using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.Services
{
    /// <summary>
    /// 当前对局的客户端状态：把服务器推送的事件应用到 ClientGame（只应用、不运行规则），
    /// 并负责断线重连后的恢复（ReconnectReq：补发事件或整份快照）。
    /// 常驻于场景之外，切场景期间到达的事件也不会丢；表现层（EventPlayer）从 Events 读取。
    /// </summary>
    public sealed class GameSession : IDisposable
    {
        private readonly NetClient _net;
        private readonly Tables _tables;
        private readonly MatchService _match;
        private readonly List<IDisposable> _subs = new List<IDisposable>();
        private bool _resuming;

        /// <summary>有进行中（或刚结束、尚未离开）的对局</summary>
        public bool Active { get; private set; }
        public string GameId { get; private set; }
        public ClientGame Game { get; private set; }
        public int MySeat => Game?.ViewerSeat ?? -1;
        /// <summary>本局数据（结算页用），按收到的事件累加</summary>
        public GameStats Stats { get; } = new GameStats();
        /// <summary>正在等 ReconnectResp</summary>
        public bool Resuming => _resuming;
        /// <summary>上一局的地图（结算页“再来一局”用）</summary>
        public int LastMapId { get; private set; }

        /// <summary>新事件（已应用到 Game 之后触发）</summary>
        public event Action<IReadOnlyList<GameEvent>> EventsApplied;
        /// <summary>整份快照替换了 Game（重连或 seq 断档后），表现层需要整体刷新</summary>
        public event Action Resynced;
        /// <summary>对局开始或恢复：大厅据此切到对局场景</summary>
        public event Action Entered;
        /// <summary>断线期间对局已结束，服务器没有这局了</summary>
        public event Action Lost;

        public GameSession(NetClient net, Tables tables, MatchService match)
        {
            _net = net;
            _tables = tables;
            _match = match;
            _subs.Add(net.On<GameEventsPush>(OnEvents));
            _subs.Add(net.On<SnapshotPush>(OnSnapshot));
            net.LoggedIn += OnLoggedIn;
        }

        /// <summary>发送操作。被拒绝时返回错误码</summary>
        public async UniTask<ErrorCode> SendIntentAsync(Intent intent)
        {
            if (!Active || GameId == null) return ErrorCode.NotInGame;
            var resp = await _net.RequestAsync<IntentReq, IntentResp>(new IntentReq { GameId = GameId, Intent = intent });
            return resp.Error;
        }

        /// <summary>当前场面快照的深拷贝（ClientGame 会原地修改快照，交给别人前必须复制）</summary>
        public GameSnapshot CloneSnapshot()
        {
            var snap = Game?.Snapshot;
            if (snap == null) return null;
            var bytes = MessagePack.MessagePackSerializer.Serialize(snap, ProtocolSerializer.Options);
            return MessagePack.MessagePackSerializer.Deserialize<GameSnapshot>(bytes, ProtocolSerializer.Options);
        }

        /// <summary>离开对局（结束后回大厅）</summary>
        public void Leave()
        {
            Active = false;
            GameId = null;
            Game = null;
        }

        // ================= 推送 =================

        private void OnEvents(GameEventsPush push)
        {
            if (push.Events == null || push.Events.Count == 0) return;
            if (Game == null)
            {
                // 选角结束后的第一批事件：座位来自 MatchFound
                if (_match.MySeat < 0)
                {
                    Debug.LogWarning($"[Game] 收到对局 {push.GameId} 的事件，但不知道自己的座位，忽略");
                    return;
                }
                Begin(push.GameId, new ClientGame(_tables, _match.MySeat));
            }
            else if (GameId != null && push.GameId != GameId)
            {
                Debug.LogWarning($"[Game] 收到其他对局 {push.GameId} 的事件，当前是 {GameId}");
                return;
            }

            if (_resuming)
            {
                // 正在等 ReconnectResp：响应里会包含这些事件或更新的快照，这里先不处理
                return;
            }

            try
            {
                Game.ApplyAll(push.Events);
            }
            catch (InvalidOperationException ex)
            {
                Debug.LogWarning($"[Game] 事件无法应用（{ex.Message}），请求重新同步");
                ResumeAsync(GameId).Forget();
                return;
            }
            OnApplied(push.Events);
        }

        private void OnSnapshot(SnapshotPush push)
        {
            if (push.Snapshot == null) return;
            if (GameId != null && push.Snapshot.GameId != GameId) return;
            Begin(push.Snapshot.GameId, ClientGame.FromSnapshot(_tables, push.Snapshot));
            OnResynced();
        }

        private void Begin(string gameId, ClientGame game)
        {
            var wasActive = Active && GameId == gameId;
            if (!wasActive) Stats.Reset();
            GameId = gameId;
            Game = game;
            Active = true;
            if (!wasActive) Entered?.Invoke();
        }

        private void OnApplied(IReadOnlyList<GameEvent> events)
        {
            Stats.ApplyAll(events);
            if (Game?.Snapshot != null) LastMapId = Game.Snapshot.MapId;
            EventsApplied?.Invoke(events);
        }

        private void OnResynced()
        {
            // 快照之前的事件拿不到了：统计只能标记为不完整
            Stats.MarkPartial(Game?.Snapshot);
            if (Game?.Snapshot != null) LastMapId = Game.Snapshot.MapId;
            Resynced?.Invoke();
        }

        // ================= 重连 =================

        private void OnLoggedIn(LoginResp resp, bool isReconnect)
        {
            if (!string.IsNullOrEmpty(resp.ActiveGameId))
            {
                ResumeAsync(resp.ActiveGameId).Forget();
            }
            else if (Active && Game != null && !Game.IsOver)
            {
                // 服务器已经没有这局了（断线期间结束并销毁）
                Debug.Log($"[Game] 对局 {GameId} 已不存在");
                Lost?.Invoke();
            }
        }

        /// <summary>发送 ReconnectReq：已有本局模型时带上 lastSeq，服务器补发之后的事件；否则拿整份快照</summary>
        public async UniTaskVoid ResumeAsync(string gameId)
        {
            if (_resuming) return;
            _resuming = true;
            try
            {
                var sameGame = Game != null && GameId == gameId && Game.Started;
                var lastSeq = sameGame ? Game.LastSeq : 0;
                var resp = await _net.RequestAsync<ReconnectReq, ReconnectResp>(new ReconnectReq { GameId = gameId, LastSeq = lastSeq });
                _resuming = false;
                if (resp.Error != ErrorCode.Ok)
                {
                    Debug.LogWarning($"[Game] 重连对局 {gameId} 失败：{resp.Error}");
                    if (Active && GameId == gameId) Lost?.Invoke();
                    return;
                }

                if (resp.Mode == ReconnectMode.Delta && sameGame)
                {
                    var events = resp.Events ?? new List<GameEvent>();
                    try
                    {
                        Game.ApplyAll(events);
                    }
                    catch (InvalidOperationException ex)
                    {
                        // 理论上不会发生：补发的事件接不上，改为要快照
                        Debug.LogWarning($"[Game] 补发事件无法应用（{ex.Message}），改为整份快照");
                        Game = null;
                        _resuming = false;
                        ResumeAsync(gameId).Forget();
                        return;
                    }
                    Debug.Log($"[Game] 重连成功：补发 {events.Count} 个事件");
                    if (events.Count > 0) OnApplied(events);
                }
                else if (resp.Snapshot != null)
                {
                    Debug.Log($"[Game] 重连成功：快照 seq={resp.Snapshot.Seq}");
                    Begin(gameId, ClientGame.FromSnapshot(_tables, resp.Snapshot));
                    OnResynced();
                }
            }
            catch (Exception ex)
            {
                // 断线等：下次登录成功时会再次尝试
                Debug.LogWarning($"[Game] 重连对局失败：{ex.Message}");
            }
            finally
            {
                _resuming = false;
            }
        }

        public void Dispose()
        {
            foreach (var s in _subs) s.Dispose();
            _subs.Clear();
            _net.LoggedIn -= OnLoggedIn;
        }
    }
}
