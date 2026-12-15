using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Net;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Client.Services
{
    public enum MatchPhase
    {
        Idle,
        /// <summary>排队中</summary>
        Matching,
        /// <summary>匹配成功，选角中</summary>
        CharSelect,
        /// <summary>选角结束，等待进入对局</summary>
        Starting,
    }

    /// <summary>
    /// 匹配与选角的客户端状态。常驻订阅相关推送：服务器可能在 MatchStartResp 之前就推送 MatchFound，
    /// 所以不能等界面打开后才订阅。界面只读这里的状态，并监听 Changed。
    /// </summary>
    public sealed class MatchService : IDisposable
    {
        private readonly NetClient _net;
        private readonly List<IDisposable> _subs = new List<IDisposable>();
        private long _matchStartLocalMs;

        public MatchPhase Phase { get; private set; } = MatchPhase.Idle;
        public int MapId { get; private set; }
        /// <summary>已匹配到的真人数（含自己）</summary>
        public int MatchedCount { get; private set; }
        /// <summary>补位等待总时长（毫秒）：等满后服务器用 AI 补位</summary>
        public long FillTimeoutMs { get; private set; } = 30000;

        public MatchFoundPush Found { get; private set; }
        public CharSelectStartPush CharSelect { get; private set; }
        public CharSelectDonePush Done { get; private set; }
        public int MySeat => Found?.YourSeat ?? -1;
        /// <summary>座位 → 已选角色</summary>
        public IReadOnlyDictionary<int, int> Picks => _picks;
        private readonly Dictionary<int, int> _picks = new Dictionary<int, int>();

        /// <summary>任何状态变化</summary>
        public event Action Changed;
        /// <summary>需要提示玩家的消息（例如断线导致匹配取消）</summary>
        public event Action<string> Notice;

        public MatchService(NetClient net)
        {
            _net = net;
            _subs.Add(net.On<MatchStatusPush>(OnStatus));
            _subs.Add(net.On<MatchFoundPush>(OnFound));
            _subs.Add(net.On<CharSelectStartPush>(OnCharSelectStart));
            _subs.Add(net.On<CharSelectUpdatePush>(OnCharSelectUpdate));
            _subs.Add(net.On<CharSelectDonePush>(OnCharSelectDone));
            net.LoggedIn += OnLoggedIn;
            net.StateChanged += OnNetState;
        }

        /// <summary>已等待秒数（本地计时，收到 MatchStatusPush 时校正）</summary>
        public float WaitedSeconds => Phase == MatchPhase.Matching ? Math.Max(0, ServerClock.LocalNowMs - _matchStartLocalMs) / 1000f : 0;

        /// <summary>已等满补位时间：服务器会用 AI 补位</summary>
        public bool AiFillDue => Phase == MatchPhase.Matching && WaitedSeconds * 1000 >= FillTimeoutMs;

        /// <summary>选角剩余秒数</summary>
        public float CharSelectRemainingSeconds
        {
            get
            {
                if (CharSelect == null) return 0;
                return Math.Max(0, CharSelect.DeadlineMs - _net.Clock.NowMs) / 1000f;
            }
        }

        public bool IsTaken(int characterId) => _picks.ContainsValue(characterId);
        public int MyPick => _picks.TryGetValue(MySeat, out var c) ? c : 0;

        /// <summary>开始匹配。失败抛 NetException</summary>
        public async UniTask StartMatchAsync(int mapId)
        {
            if (Phase != MatchPhase.Idle) throw new InvalidOperationException("已经在匹配中");
            Reset();
            MapId = mapId;
            MatchedCount = 1;
            _matchStartLocalMs = ServerClock.LocalNowMs;
            // 先进入 Matching：MatchFound 可能比响应先到
            SetPhase(MatchPhase.Matching);
            MatchStartResp resp;
            try
            {
                resp = await _net.RequestAsync<MatchStartReq, MatchStartResp>(new MatchStartReq { MapId = mapId });
            }
            catch
            {
                if (Phase == MatchPhase.Matching) SetPhase(MatchPhase.Idle);
                throw;
            }
            if (resp.Error != ErrorCode.Ok)
            {
                if (Phase == MatchPhase.Matching) SetPhase(MatchPhase.Idle);
                throw new NetException(resp.Error, "开始匹配失败");
            }
        }

        /// <summary>取消匹配。已经匹配成功时取消无效，返回 false</summary>
        public async UniTask<bool> CancelMatchAsync()
        {
            if (Phase != MatchPhase.Matching) return false;
            var resp = await _net.RequestAsync<MatchCancelReq, MatchCancelResp>(new MatchCancelReq());
            if (Phase != MatchPhase.Matching) return false; // 等响应期间已匹配成功
            if (resp.Error == ErrorCode.Ok || resp.Error == ErrorCode.NotInQueue)
            {
                SetPhase(MatchPhase.Idle);
                return true;
            }
            throw new NetException(resp.Error, "取消匹配失败");
        }

        /// <summary>选角。返回服务器的错误码（CharacterTaken 等不抛异常，由界面提示）</summary>
        public async UniTask<ErrorCode> SelectCharacterAsync(int characterId)
        {
            if (Phase != MatchPhase.CharSelect || Found == null) return ErrorCode.CharSelectClosed;
            var resp = await _net.RequestAsync<CharSelectReq, CharSelectResp>(new CharSelectReq { MatchId = Found.MatchId, CharacterId = characterId });
            if (resp.Error == ErrorCode.Ok && !_picks.ContainsKey(MySeat))
            {
                // 正常情况下服务器也会广播 CharSelectUpdate；这里先记上，界面不用等
                _picks[MySeat] = characterId;
                Changed?.Invoke();
            }
            return resp.Error;
        }

        /// <summary>进入对局后清空，回到 Idle</summary>
        public void Reset()
        {
            Found = null;
            CharSelect = null;
            Done = null;
            _picks.Clear();
            MatchedCount = 0;
            if (Phase != MatchPhase.Idle) SetPhase(MatchPhase.Idle);
        }

        // ================= 推送 =================

        private void OnStatus(MatchStatusPush p)
        {
            if (Phase != MatchPhase.Matching) return;
            MapId = p.MapId;
            MatchedCount = p.MatchedCount;
            FillTimeoutMs = p.FillTimeoutMs;
            // WaitedMs 是队首玩家的等待时间，补位计时以它为准
            _matchStartLocalMs = Math.Min(_matchStartLocalMs, ServerClock.LocalNowMs - p.WaitedMs);
            Changed?.Invoke();
        }

        private void OnFound(MatchFoundPush p)
        {
            Found = p;
            MapId = p.MapId;
            MatchedCount = p.Players?.Count(x => !x.IsAI) ?? MatchedCount;
            CharSelect = null;
            Done = null;
            _picks.Clear();
            SetPhase(MatchPhase.CharSelect);
        }

        private void OnCharSelectStart(CharSelectStartPush p)
        {
            if (Found == null || p.MatchId != Found.MatchId) return;
            CharSelect = p;
            Changed?.Invoke();
        }

        private void OnCharSelectUpdate(CharSelectUpdatePush p)
        {
            if (Phase != MatchPhase.CharSelect) return;
            _picks[p.Seat] = p.CharacterId;
            Changed?.Invoke();
        }

        private void OnCharSelectDone(CharSelectDonePush p)
        {
            if (Found == null || p.MatchId != Found.MatchId) return;
            Done = p;
            foreach (var a in p.Assignments) _picks[a.Seat] = a.CharacterId;
            SetPhase(MatchPhase.Starting);
        }

        // ================= 断线 =================

        private void OnNetState(NetState state)
        {
            if (state == NetState.Offline && Phase != MatchPhase.Idle && Phase != MatchPhase.Starting)
            {
                Reset();
                Notice?.Invoke("与服务器断开，已退出匹配");
            }
        }

        private void OnLoggedIn(LoginResp resp, bool isReconnect)
        {
            if (!isReconnect) return;
            // 断线时服务器已把我们移出匹配队列；选角阶段不受影响（推送按玩家发往新连接）
            if (Phase == MatchPhase.Matching)
            {
                SetPhase(MatchPhase.Idle);
                Notice?.Invoke("网络中断，匹配已取消，请重新开始");
            }
        }

        private void SetPhase(MatchPhase phase)
        {
            Phase = phase;
            Changed?.Invoke();
        }

        public void Dispose()
        {
            foreach (var s in _subs) s.Dispose();
            _subs.Clear();
            _net.LoggedIn -= OnLoggedIn;
            _net.StateChanged -= OnNetState;
        }
    }
}
