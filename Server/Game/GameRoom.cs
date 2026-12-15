using System.Threading.Channels;
using MessagePack;
using DiceTycoon.Config;
using DiceTycoon.Server.Data;
using DiceTycoon.Server.Gateway;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;

namespace DiceTycoon.Server.Game;

/// <summary>
/// 一局对局（Architecture.md §5）。
/// 所有输入（玩家 Intent、超时、AI 行动、断线、重连、销毁）都进入同一个 Channel，由唯一的循环串行执行，房间内部没有锁。
/// - Intent → GameEngine.Apply → 事件（引擎分配 seq）→ 填写截止时间 → 写入事件日志 → 按座位脱敏广播；
/// - 等待真人输入：deadline = now + 本批表现预算 + 15 秒，超时由 IPlayerAgent 代打，连续超时 2 次进入托管；
/// - AI 和托管座位：表现预算 + 思考延迟后由 IPlayerAgent 行动，走与玩家完全相同的 Apply；
/// - 断线：在线 → 离线并托管，保留席位 reconnectHoldSec 秒；重连按 lastSeq 补发或发送快照；
/// - 结束：写战绩，保留房间 60 秒供查看结算，然后销毁。
/// </summary>
public sealed class GameRoom
{
    private abstract record Command;
    private sealed record InitCmd : Command;
    private sealed record IntentCmd(Session Session, uint ReqId, Intent Intent) : Command;
    private sealed record ActCmd(long Version, bool IsTimeout) : Command;
    private sealed record DisconnectCmd(string PlayerId, long SessionId) : Command;
    private sealed record ReconnectCmd(Session Session, uint ReqId, long LastSeq) : Command;
    private sealed record HoldExpiredCmd(int Seat, long Version) : Command;
    private sealed record DestroyCmd : Command;

    private sealed class SeatInfo
    {
        public int Seat;
        public string PlayerId = "";
        public string Nickname = "";
        public bool IsAI;
        public int CharacterId;
        public Session? Session;
        public int Timeouts;
        public ITimer? HoldTimer;
        public long HoldVersion;
        /// <summary>断线超过保留时间：席位不再属于该玩家（AI 托管到结束）</summary>
        public bool Released;
    }

    private readonly Channel<Command> _inbox = Channel.CreateUnbounded<Command>(new UnboundedChannelOptions { SingleReader = true });
    private readonly RecordingGame _game;
    private readonly ServerSettings _settings;
    private readonly TimeProvider _time;
    private readonly IPlayerAgent _agent;
    private readonly IGameRecordStore _records;
    private readonly GameRoomManager _manager;
    private readonly ILogger _log;
    private readonly IRandom _aiRandom = new SeededRandom(RandomSeed.Next());
    private readonly List<SeatInfo> _seats;
    private readonly List<GameEvent> _eventLog = new();

    private GameState? _state;
    private DateTimeOffset _startedAt;
    private long _deadlineMs;
    private long _actionVersion;
    private ITimer? _actionTimer;
    private ITimer? _destroyTimer;
    private int _inflight;
    private bool _over;

    public string GameId { get; }
    public int MapId { get; }
    public Task Completion { get; }
    public bool IsOver => Volatile.Read(ref _over);

    /// <summary>没有待处理的命令（测试用：推进虚拟时钟后等待房间处理完）</summary>
    public bool IsIdle => Volatile.Read(ref _inflight) == 0;

    /// <summary>当前状态（只供测试和诊断在房间空闲时读取）</summary>
    public GameState? State => _state;

    /// <summary>当前等待输入的截止时间（Unix 毫秒）</summary>
    public long CurrentDeadlineMs => _deadlineMs;

    public GameRoom(string gameId, int mapId, IEnumerable<(MatchPlayer Player, int CharacterId, Session? Session)> seats,
        Tables tables, ServerSettings settings, TimeProvider time, IPlayerAgent agent, IGameRecordStore records,
        GameRoomManager manager, ILogger log)
    {
        GameId = gameId;
        MapId = mapId;
        _game = new RecordingGame(tables, RandomSeed.Next());
        _settings = settings;
        _time = time;
        _agent = agent;
        _records = records;
        _manager = manager;
        _log = log;
        _seats = seats.OrderBy(s => s.Player.Seat).Select(s => new SeatInfo
        {
            Seat = s.Player.Seat, PlayerId = s.Player.PlayerId, Nickname = s.Player.Nickname, IsAI = s.Player.IsAI,
            CharacterId = s.CharacterId, Session = s.Session,
        }).ToList();

        Post(new InitCmd());
        Completion = Task.Run(RunAsync);
    }

    public IEnumerable<string> HumanPlayerIds => _seats.Where(s => !s.IsAI).Select(s => s.PlayerId);

    // ==================== 外部入口（任意线程） ====================

    public void PostIntent(Session session, uint reqId, Intent intent) => Post(new IntentCmd(session, reqId, intent));
    public void PostDisconnect(string playerId, long sessionId) => Post(new DisconnectCmd(playerId, sessionId));
    public void PostReconnect(Session session, uint reqId, long lastSeq) => Post(new ReconnectCmd(session, reqId, lastSeq));

    private void Post(Command cmd)
    {
        Interlocked.Increment(ref _inflight);
        if (!_inbox.Writer.TryWrite(cmd)) Interlocked.Decrement(ref _inflight);
    }

    private async Task RunAsync()
    {
        await foreach (var cmd in _inbox.Reader.ReadAllAsync())
        {
            try
            {
                await HandleAsync(cmd);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "对局 {GameId} 处理 {Command} 出错", GameId, cmd.GetType().Name);
            }
            finally
            {
                Interlocked.Decrement(ref _inflight);
            }
        }
    }

    private Task HandleAsync(Command cmd) => cmd switch
    {
        InitCmd => InitAsync(),
        IntentCmd c => OnIntentAsync(c),
        ActCmd c => OnActAsync(c),
        DisconnectCmd c => OnDisconnectAsync(c),
        ReconnectCmd c => OnReconnectAsync(c),
        HoldExpiredCmd c => OnHoldExpired(c),
        DestroyCmd => OnDestroy(),
        _ => Task.CompletedTask,
    };

    // ==================== 命令处理 ====================

    private async Task InitAsync()
    {
        _startedAt = _time.GetUtcNow();
        var setup = new GameSetup { GameId = GameId, MapId = MapId };
        foreach (var s in _seats)
            setup.Seats.Add(new SeatSetup { PlayerId = s.PlayerId, Nickname = s.Nickname, IsAI = s.IsAI, CharacterId = s.CharacterId });
        var start = _game.Start(setup);
        _state = start.State;
        var events = start.Events;
        _log.LogInformation("对局 {GameId} 开始：{Players}", GameId, string.Join(", ", _seats.Select(s => $"{s.Seat}:{s.Nickname}{(s.IsAI ? "(AI)" : "")}")));

        // 选角期间已经断线的真人：开局即离线托管
        foreach (var s in _seats.Where(s => !s.IsAI && (s.Session == null || s.Session.IsClosing)))
        {
            s.Session = null;
            events.AddRange(MarkOffline(s));
        }
        await CommitAsync(events);
    }

    private async Task OnIntentAsync(IntentCmd c)
    {
        var state = _state!;
        var seat = SeatOf(c.Session.PlayerId);
        if (seat == null || seat.Released || seat.Session != c.Session)
        {
            c.Session.Send(new IntentResp { Error = ErrorCode.NotInGame }, c.ReqId);
            return;
        }

        var result = _game.Apply(seat.Seat, c.Intent);
        if (!result.IsOk)
        {
            c.Session.Send(new IntentResp { Error = result.Error }, c.ReqId);
            return;
        }

        // 有效操作：连续超时清零；托管中的玩家发出任意有效 Intent 即取消托管
        seat.Timeouts = 0;
        var events = result.Events;
        if (state.Players[seat.Seat].Hosted && c.Intent is not CancelHostingIntent)
            events.AddRange(_game.ApplySystem(new SetHostingInput { Seat = seat.Seat, Hosted = false, Reason = HostingReason.Manual }).Events);

        c.Session.Send(new IntentResp { Error = ErrorCode.Ok }, c.ReqId);
        await CommitAsync(events);
    }

    /// <summary>超时代打 / AI 行动 / 托管行动</summary>
    private async Task OnActAsync(ActCmd c)
    {
        var state = _state!;
        if (c.Version != _actionVersion || _over || state.Pending == null) return;
        var pending = state.Pending;
        var seat = _seats[pending.Seat];

        var events = DecideAndApply(pending);
        if (c.IsTimeout && !seat.IsAI)
        {
            seat.Timeouts++;
            _log.LogInformation("对局 {GameId} 座位 {Seat} 超时（连续 {Count} 次）", GameId, seat.Seat, seat.Timeouts);
            if (seat.Timeouts >= _settings.TimeoutsToHost && !state.Players[seat.Seat].Hosted)
                events.AddRange(_game.ApplySystem(new SetHostingInput { Seat = seat.Seat, Hosted = true, Reason = HostingReason.Timeout }).Events);
        }
        await CommitAsync(events);
    }

    private List<GameEvent> DecideAndApply(PendingInput pending)
    {
        var state = _state!;
        Intent? decided = null;
        try
        {
            decided = _agent.Decide(GameView.Create(state, pending.Seat), pending, _aiRandom);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "对局 {GameId} AI 决策出错", GameId);
        }

        // AI 的结果同样经过 Apply 校验；万一不合法，按阶段退回到最保守的操作
        var candidates = new List<Intent>();
        if (decided != null) candidates.Add(decided);
        candidates.Add(pending.Phase switch
        {
            Phase.PreRoll => new RollDiceIntent(),
            Phase.AwaitBuy => new SkipBuyIntent(),
            _ => new EndTurnIntent(),
        });
        foreach (var intent in candidates)
        {
            var r = _game.Apply(pending.Seat, intent);
            if (r.IsOk) return r.Events;
            _log.LogWarning("对局 {GameId} 座位 {Seat} 代打 {Intent} 不合法：{Error}", GameId, pending.Seat, intent.GetType().Name, r.Error);
        }
        return new List<GameEvent>();
    }

    private async Task OnDisconnectAsync(DisconnectCmd c)
    {
        var seat = SeatOf(c.PlayerId);
        if (seat == null || seat.Session == null || seat.Session.Id != c.SessionId) return;
        seat.Session = null;
        if (_over) return;
        _log.LogInformation("对局 {GameId} 座位 {Seat} 断线", GameId, seat.Seat);
        await CommitAsync(MarkOffline(seat));
    }

    private List<GameEvent> MarkOffline(SeatInfo seat)
    {
        var state = _state!;
        var events = new List<GameEvent>();
        events.AddRange(_game.ApplySystem(new SetOnlineInput { Seat = seat.Seat, Online = false }).Events);
        events.AddRange(_game.ApplySystem(new SetHostingInput { Seat = seat.Seat, Hosted = true, Reason = HostingReason.Disconnected }).Events);

        seat.HoldTimer?.Dispose();
        var version = ++seat.HoldVersion;
        var index = seat.Seat;
        seat.HoldTimer = _time.CreateTimer(_ => Post(new HoldExpiredCmd(index, version)), null, _settings.ReconnectHold, Timeout.InfiniteTimeSpan);
        return events;
    }

    private Task OnHoldExpired(HoldExpiredCmd c)
    {
        var seat = _seats[c.Seat];
        if (c.Version != seat.HoldVersion || seat.Session != null || seat.Released) return Task.CompletedTask;
        seat.Released = true;
        seat.HoldTimer?.Dispose();
        seat.HoldTimer = null;
        _manager.ReleasePlayer(seat.PlayerId, this);
        _log.LogInformation("对局 {GameId} 座位 {Seat} 超过重连保留时间，席位释放", GameId, seat.Seat);
        return Task.CompletedTask;
    }

    private async Task OnReconnectAsync(ReconnectCmd c)
    {
        var state = _state!;
        var seat = SeatOf(c.Session.PlayerId);
        if (seat == null || seat.Released)
        {
            c.Session.Send(new ReconnectResp { Error = ErrorCode.NotInGame }, c.ReqId);
            return;
        }

        var latest = state.LastSeq;
        var resp = new ReconnectResp { Error = ErrorCode.Ok };
        if (c.LastSeq > 0 && c.LastSeq <= latest && latest - c.LastSeq <= _settings.DeltaReplayMaxEvents)
        {
            resp.Mode = ReconnectMode.Delta;
            resp.Events = Visibility.RedactAll(_eventLog.Where(e => e.Seq > c.LastSeq), seat.Seat);
        }
        else
        {
            resp.Mode = ReconnectMode.Snapshot;
            resp.Snapshot = Visibility.Snapshot(state, seat.Seat, _deadlineMs);
        }

        seat.Session = c.Session;
        seat.HoldTimer?.Dispose();
        seat.HoldTimer = null;
        seat.HoldVersion++;
        seat.Timeouts = 0;
        c.Session.Send(resp, c.ReqId);
        _log.LogInformation("对局 {GameId} 座位 {Seat} 重连（{Mode}，lastSeq={LastSeq}，最新 {Latest}）", GameId, seat.Seat, resp.Mode, c.LastSeq, latest);

        if (_over) return;
        var events = new List<GameEvent>();
        events.AddRange(_game.ApplySystem(new SetOnlineInput { Seat = seat.Seat, Online = true }).Events);
        events.AddRange(_game.ApplySystem(new SetHostingInput { Seat = seat.Seat, Hosted = false, Reason = HostingReason.Reconnected }).Events);
        await CommitAsync(events);
    }

    private Task OnDestroy()
    {
        _actionTimer?.Dispose();
        _destroyTimer?.Dispose();
        foreach (var s in _seats) s.HoldTimer?.Dispose();
        _manager.Remove(this);
        _inbox.Writer.TryComplete();
        _log.LogInformation("对局 {GameId} 房间销毁", GameId);
        return Task.CompletedTask;
    }

    // ==================== 提交事件 ====================

    /// <summary>
    /// 一批事件的统一出口：填写截止时间 → 写日志 → 安排下一次行动（先于广播，保证客户端看到 AwaitingInput 时计时已经开始）
    /// → 按座位脱敏广播 → 处理结束。
    /// </summary>
    private async Task CommitAsync(List<GameEvent> events)
    {
        if (events.Count == 0) return;
        var state = _state!;
        var now = _time.GetUtcNow();
        var budgetMs = AnimBudget.Compute(events, _settings);
        foreach (var e in events.OfType<AwaitingInputEvent>())
        {
            e.DeadlineMs = now.ToUnixTimeMilliseconds() + budgetMs + (long)_settings.TurnTimeout.TotalMilliseconds;
            _deadlineMs = e.DeadlineMs;
        }
        _eventLog.AddRange(events);

        ScheduleNextAction(now, budgetMs);

        // 结束：先释放玩家（客户端收到 GameOver 后可以立即开始下一局），再广播，最后写战绩
        var justEnded = state.Phase == Phase.GameOver && !_over;
        if (justEnded)
        {
            Volatile.Write(ref _over, true);
            _manager.OnGameOver(this);
        }

        foreach (var seat in _seats)
            seat.Session?.Send(new GameEventsPush { GameId = GameId, Events = Visibility.RedactAll(events, seat.Seat) });

        if (justEnded) await OnGameOverAsync();
    }

    private void ScheduleNextAction(DateTimeOffset now, int budgetMs)
    {
        var state = _state!;
        _actionVersion++;
        _actionTimer?.Dispose();
        _actionTimer = null;
        if (state.Phase == Phase.GameOver || state.Pending == null) return;

        var seat = _seats[state.Pending.Seat];
        var version = _actionVersion;
        TimeSpan delay;
        bool isTimeout;
        if (seat.IsAI || state.Players[seat.Seat].Hosted)
        {
            var think = _aiRandom.Next(_settings.ThinkDelayMinMs, Math.Max(_settings.ThinkDelayMinMs, _settings.ThinkDelayMaxMs) + 1);
            delay = TimeSpan.FromMilliseconds(budgetMs + think);
            isTimeout = false;
        }
        else
        {
            delay = DateTimeOffset.FromUnixTimeMilliseconds(_deadlineMs) - now;
            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
            isTimeout = true;
        }
        _actionTimer = _time.CreateTimer(_ => Post(new ActCmd(version, isTimeout)), null, delay, Timeout.InfiniteTimeSpan);
    }

    private async Task OnGameOverAsync()
    {
        var state = _state!;
        _actionTimer?.Dispose();
        _actionTimer = null;

        var record = new GameRecord
        {
            GameId = GameId,
            MapId = MapId,
            StartedAt = _startedAt,
            EndedAt = _time.GetUtcNow(),
            TotalRounds = state.Round,
            Reason = state.EndReason?.ToString() ?? "",
            Replay = MessagePackSerializer.Serialize(_game.Replay, ProtocolSerializer.Options),
        };
        foreach (var r in state.Rankings ?? new List<RankEntry>())
        {
            var s = _seats[r.Seat];
            record.Players.Add(new GameRecordPlayer
            {
                GameId = GameId, Seat = r.Seat, PlayerId = s.PlayerId, Nickname = s.Nickname, IsAI = s.IsAI, CharacterId = s.CharacterId,
                Rank = r.Rank, TotalAssets = r.TotalAssets, Cash = r.Cash, BankruptRound = r.BankruptRound,
            });
        }
        try
        {
            await _records.SaveAsync(record);
            _log.LogInformation("对局 {GameId} 结束（{Reason}，{Rounds} 轮），战绩已写入", GameId, record.Reason, record.TotalRounds);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "对局 {GameId} 写战绩失败", GameId);
        }

        // 房间保留一段时间供重连查看结算
        _destroyTimer = _time.CreateTimer(_ => Post(new DestroyCmd()), null, _settings.RoomKeepAfterGameOver, Timeout.InfiniteTimeSpan);
    }

    private SeatInfo? SeatOf(string? playerId) => playerId == null ? null : _seats.FirstOrDefault(s => !s.IsAI && s.PlayerId == playerId);
}
