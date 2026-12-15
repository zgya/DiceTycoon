using DiceTycoon.Config;
using DiceTycoon.Server.Game;
using DiceTycoon.Server.Gateway;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;

namespace DiceTycoon.Server.Matching;

/// <summary>
/// 选角阶段（GDD §3）：匹配成功后 charSelectSec 秒内选角。
/// - 角色不可重复，先选先得；每个座位只能选一次；
/// - 所有真人都选完立即结束，否则到时结束；
/// - 未选的真人随机分配，AI 最后从剩余角色中随机选；
/// - 结束后创建对局房间。
/// </summary>
public sealed class CharSelectService
{
    private sealed class Selection
    {
        public MatchGroup Match = null!;
        public DateTimeOffset Deadline;
        public readonly Dictionary<int, int> Picks = new();
        public ITimer? Timer;
        public bool Done;
    }

    private readonly object _lock = new();
    private readonly Dictionary<string, Selection> _byMatch = new();
    private readonly Dictionary<string, Selection> _byPlayer = new();
    private readonly Tables _tables;
    private readonly ServerSettings _settings;
    private readonly TimeProvider _time;
    private readonly SessionManager _sessions;
    private readonly GameRoomManager _rooms;
    private readonly ILogger<CharSelectService> _log;
    private readonly IRandom _random = new SeededRandom(RandomSeed.Next());

    public CharSelectService(Tables tables, ServerSettings settings, TimeProvider time, SessionManager sessions,
        GameRoomManager rooms, ILogger<CharSelectService> log)
    {
        _tables = tables;
        _settings = settings;
        _time = time;
        _sessions = sessions;
        _rooms = rooms;
        _log = log;
    }

    public List<int> AvailableCharacters() => _tables.TbCharacter.DataList.Where(c => c.Enabled).Select(c => c.Id).ToList();

    public bool IsSelecting(string playerId)
    {
        lock (_lock) return _byPlayer.ContainsKey(playerId);
    }

    public void Begin(MatchGroup match)
    {
        lock (_lock)
        {
            var sel = new Selection { Match = match, Deadline = _time.GetUtcNow() + _settings.CharSelectDuration };
            _byMatch[match.MatchId] = sel;
            foreach (var p in match.Players.Where(p => !p.IsAI)) _byPlayer[p.PlayerId] = sel;
            // 先建定时器再推送：客户端收到推送时超时一定已经登记
            sel.Timer = _time.CreateTimer(_ => OnTimeout(match.MatchId), null, _settings.CharSelectDuration, Timeout.InfiniteTimeSpan);

            var available = AvailableCharacters();
            foreach (var p in match.Players.Where(p => !p.IsAI))
            {
                var s = _sessions.Get(p.PlayerId);
                s?.Send(new MatchFoundPush { MatchId = match.MatchId, MapId = match.MapId, Players = match.Players, YourSeat = p.Seat });
                s?.Send(new CharSelectStartPush { MatchId = match.MatchId, DeadlineMs = sel.Deadline.ToUnixTimeMilliseconds(), AvailableCharacterIds = available });
            }
        }
    }

    public ErrorCode Select(string playerId, string matchId, int characterId)
    {
        lock (_lock)
        {
            if (!_byPlayer.TryGetValue(playerId, out var sel) || sel.Done || sel.Match.MatchId != matchId) return ErrorCode.CharSelectClosed;
            var character = _tables.TbCharacter.GetOrDefault(characterId);
            if (character == null || !character.Enabled) return ErrorCode.InvalidCharacter;
            var seat = sel.Match.Players.First(p => p.PlayerId == playerId).Seat;
            if (sel.Picks.ContainsKey(seat)) return ErrorCode.CharSelectClosed;
            if (sel.Picks.ContainsValue(characterId)) return ErrorCode.CharacterTaken;

            sel.Picks[seat] = characterId;
            Broadcast(sel, new CharSelectUpdatePush { Seat = seat, CharacterId = characterId });
            if (sel.Match.Players.Where(p => !p.IsAI).All(p => sel.Picks.ContainsKey(p.Seat))) Finish(sel);
            return ErrorCode.Ok;
        }
    }

    private void OnTimeout(string matchId)
    {
        lock (_lock)
        {
            if (_byMatch.TryGetValue(matchId, out var sel) && !sel.Done) Finish(sel);
        }
    }

    private void Finish(Selection sel)
    {
        sel.Done = true;
        sel.Timer?.Dispose();
        var remaining = AvailableCharacters().Where(id => !sel.Picks.ContainsValue(id)).ToList();
        var assignments = new List<CharAssignment>();
        // 先给超时的真人，再给 AI
        foreach (var p in sel.Match.Players.OrderBy(p => p.IsAI).ThenBy(p => p.Seat))
        {
            if (sel.Picks.TryGetValue(p.Seat, out var picked))
            {
                assignments.Add(new CharAssignment { Seat = p.Seat, CharacterId = picked, Random = false });
                continue;
            }
            var k = _random.Next(0, remaining.Count);
            sel.Picks[p.Seat] = remaining[k];
            assignments.Add(new CharAssignment { Seat = p.Seat, CharacterId = remaining[k], Random = true });
            remaining.RemoveAt(k);
        }
        assignments.Sort((a, b) => a.Seat.CompareTo(b.Seat));
        Broadcast(sel, new CharSelectDonePush { MatchId = sel.Match.MatchId, Assignments = assignments });
        _log.LogInformation("选角结束 {MatchId}：{Picks}", sel.Match.MatchId, string.Join(",", assignments.Select(a => $"{a.Seat}:{a.CharacterId}{(a.Random ? "*" : "")}")));

        // 先登记房间（玩家 → 对局），再移除选角记录，保证期间重复匹配一定被拒绝
        _rooms.Create(sel.Match, assignments);
        _byMatch.Remove(sel.Match.MatchId);
        foreach (var p in sel.Match.Players.Where(p => !p.IsAI)) _byPlayer.Remove(p.PlayerId);
    }

    private void Broadcast<T>(Selection sel, T message)
    {
        foreach (var p in sel.Match.Players.Where(p => !p.IsAI)) _sessions.Get(p.PlayerId)?.Send(message);
    }
}
