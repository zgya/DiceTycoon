using DiceTycoon.Config;
using DiceTycoon.Server.Game;
using DiceTycoon.Server.Gateway;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;

namespace DiceTycoon.Server.Matching;

/// <summary>匹配成功的一组玩家；座位按入队顺序分配，AI 排在真人之后</summary>
public sealed class MatchGroup
{
    public string MatchId { get; init; } = "";
    public int MapId { get; init; }
    public List<MatchPlayer> Players { get; init; } = new();
}

/// <summary>
/// 随机匹配（Architecture.md §5.6）：
/// - 按地图分队列，同一玩家只能排一个队；
/// - 凑满 playerCount 人立即成局；
/// - 队首玩家等待满 matchFillTimeoutSec 仍不足，用 AI 补满后成局（每个队列一个定时器，到点检查）；
/// - 可以取消；排队时断线视为取消。
/// 所有状态在一把锁内修改。
/// </summary>
public sealed class Matchmaker : IDisposable
{
    private sealed class Entry
    {
        public string PlayerId = "";
        public string Nickname = "";
        public long SessionId;
        public DateTimeOffset EnqueuedAt;
    }

    private sealed class MapQueue
    {
        public readonly List<Entry> Entries = new();
        public ITimer? FillTimer;
    }

    private readonly object _lock = new();
    private readonly Dictionary<int, MapQueue> _queues = new();
    private readonly Dictionary<string, int> _queuedMap = new();
    private readonly Tables _tables;
    private readonly ServerSettings _settings;
    private readonly TimeProvider _time;
    private readonly SessionManager _sessions;
    private readonly CharSelectService _charSelect;
    private readonly GameRoomManager _rooms;
    private readonly ILogger<Matchmaker> _log;
    private readonly IRandom _random = new SeededRandom(RandomSeed.Next());

    public Matchmaker(Tables tables, ServerSettings settings, TimeProvider time, SessionManager sessions,
        CharSelectService charSelect, GameRoomManager rooms, ILogger<Matchmaker> log)
    {
        _tables = tables;
        _settings = settings;
        _time = time;
        _sessions = sessions;
        _charSelect = charSelect;
        _rooms = rooms;
        _log = log;
    }

    public bool IsQueued(string playerId)
    {
        lock (_lock) return _queuedMap.ContainsKey(playerId);
    }

    public int QueuedCount(int mapId)
    {
        lock (_lock) return _queues.TryGetValue(mapId, out var q) ? q.Entries.Count : 0;
    }

    public ErrorCode Enqueue(Session session, int mapId)
    {
        var playerId = session.PlayerId ?? throw new InvalidOperationException("未登录");
        var map = _tables.TbMap.GetOrDefault(mapId);
        if (map == null || !map.Enabled) return ErrorCode.InvalidMap;

        lock (_lock)
        {
            if (_queuedMap.ContainsKey(playerId)) return ErrorCode.AlreadyInQueue;
            if (_charSelect.IsSelecting(playerId) || _rooms.FindByPlayer(playerId) != null) return ErrorCode.AlreadyInGame;

            if (!_queues.TryGetValue(mapId, out var queue)) _queues[mapId] = queue = new MapQueue();
            queue.Entries.Add(new Entry { PlayerId = playerId, Nickname = session.Nickname, SessionId = session.Id, EnqueuedAt = _time.GetUtcNow() });
            _queuedMap[playerId] = mapId;
            _log.LogInformation("玩家 {PlayerId} 开始匹配，地图 {MapId}，队列 {Count} 人", playerId, mapId, queue.Entries.Count);
            Process(mapId, queue);
        }
        return ErrorCode.Ok;
    }

    /// <summary>主动取消；不在队列中返回 false</summary>
    public bool Cancel(string playerId) => Remove(playerId, null);

    /// <summary>连接断开：只取消由这条连接发起的排队（新连接顶号后不受旧连接断开影响）</summary>
    public bool OnDisconnected(string playerId, long sessionId) => Remove(playerId, sessionId);

    private bool Remove(string playerId, long? sessionId)
    {
        lock (_lock)
        {
            if (!_queuedMap.TryGetValue(playerId, out var mapId)) return false;
            var queue = _queues[mapId];
            var index = queue.Entries.FindIndex(e => e.PlayerId == playerId);
            if (sessionId.HasValue && queue.Entries[index].SessionId != sessionId.Value) return false;
            queue.Entries.RemoveAt(index);
            _queuedMap.Remove(playerId);
            _log.LogInformation("玩家 {PlayerId} 取消匹配{Reason}", playerId, sessionId.HasValue ? "（断线）" : "");
            Process(mapId, queue);
            return true;
        }
    }

    /// <summary>检查成局并重新设置补位定时器；调用方持有锁</summary>
    private void Process(int mapId, MapQueue queue)
    {
        var n = _settings.PlayerCount;
        while (true)
        {
            if (queue.Entries.Count >= n)
            {
                CreateMatch(mapId, queue, n);
                continue;
            }
            if (queue.Entries.Count > 0 && _time.GetUtcNow() - queue.Entries[0].EnqueuedAt >= _settings.MatchFillTimeout)
            {
                CreateMatch(mapId, queue, queue.Entries.Count);
                continue;
            }
            break;
        }

        // 定时器只在到期时间 > 0 时创建，避免虚拟时钟在锁内同步回调
        queue.FillTimer?.Dispose();
        queue.FillTimer = null;
        if (queue.Entries.Count > 0)
        {
            var due = queue.Entries[0].EnqueuedAt + _settings.MatchFillTimeout - _time.GetUtcNow();
            queue.FillTimer = _time.CreateTimer(_ => OnFillTimer(mapId), null, due, Timeout.InfiniteTimeSpan);
        }
        PushStatus(mapId, queue);
    }

    private void OnFillTimer(int mapId)
    {
        lock (_lock)
        {
            if (_queues.TryGetValue(mapId, out var queue)) Process(mapId, queue);
        }
    }

    private void CreateMatch(int mapId, MapQueue queue, int humanCount)
    {
        var humans = queue.Entries.GetRange(0, humanCount);
        queue.Entries.RemoveRange(0, humanCount);
        var group = new MatchGroup { MatchId = "m-" + Guid.NewGuid().ToString("N"), MapId = mapId };
        foreach (var h in humans)
        {
            _queuedMap.Remove(h.PlayerId);
            group.Players.Add(new MatchPlayer { Seat = group.Players.Count, PlayerId = h.PlayerId, Nickname = h.Nickname, IsAI = false });
        }
        var names = PickAiNames(_settings.PlayerCount - humanCount);
        foreach (var name in names)
            group.Players.Add(new MatchPlayer { Seat = group.Players.Count, PlayerId = "ai-" + Guid.NewGuid().ToString("N"), Nickname = name, IsAI = true });

        _log.LogInformation("匹配成功 {MatchId}：地图 {MapId}，真人 {Humans}，AI {Ais}", group.MatchId, mapId, humanCount, names.Count);
        _charSelect.Begin(group);
    }

    private List<string> PickAiNames(int count)
    {
        var pool = _tables.TbAiName.DataList.Select(x => x.Name).ToList();
        var result = new List<string>();
        for (var i = 0; i < count; i++)
        {
            if (pool.Count == 0) { result.Add("电脑" + (i + 1)); continue; }
            var k = _random.Next(0, pool.Count);
            result.Add(pool[k]);
            pool.RemoveAt(k);
        }
        return result;
    }

    private void PushStatus(int mapId, MapQueue queue)
    {
        if (queue.Entries.Count == 0) return;
        var push = new MatchStatusPush
        {
            MapId = mapId,
            WaitedMs = (long)(_time.GetUtcNow() - queue.Entries[0].EnqueuedAt).TotalMilliseconds,
            FillTimeoutMs = (long)_settings.MatchFillTimeout.TotalMilliseconds,
            MatchedCount = queue.Entries.Count,
        };
        foreach (var e in queue.Entries) _sessions.Get(e.PlayerId)?.Send(push);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var q in _queues.Values) q.FillTimer?.Dispose();
        }
    }
}
