using System.Collections.Concurrent;
using DiceTycoon.Config;
using DiceTycoon.Server.Gateway;
using DiceTycoon.Server.Matching;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules.AI;

namespace DiceTycoon.Server.Game;

/// <summary>对局房间的创建、查找（按 gameId / 玩家）、结束和销毁</summary>
public sealed class GameRoomManager(
    Tables tables, ServerSettings settings, TimeProvider time, IPlayerAgent agent, IGameRecordStore records,
    SessionManager sessions, ILoggerFactory loggers)
{
    private readonly ConcurrentDictionary<string, GameRoom> _rooms = new();
    private readonly ConcurrentDictionary<string, GameRoom> _byPlayer = new();
    private readonly ILogger _roomLog = loggers.CreateLogger<GameRoom>();

    public ICollection<GameRoom> Rooms => _rooms.Values;

    public GameRoom? Find(string? gameId) => gameId != null && _rooms.TryGetValue(gameId, out var r) ? r : null;

    /// <summary>玩家当前所在（未结束、席位未释放）的对局</summary>
    public GameRoom? FindByPlayer(string playerId) => _byPlayer.TryGetValue(playerId, out var r) ? r : null;

    /// <summary>所有房间都处理完了已收到的命令（测试用）</summary>
    public bool AllIdle => _rooms.Values.All(r => r.IsIdle);

    public GameRoom Create(MatchGroup match, List<CharAssignment> assignments)
    {
        var gameId = "g-" + Guid.NewGuid().ToString("N");
        var seats = match.Players.Select(p => (p, assignments.First(a => a.Seat == p.Seat).CharacterId,
            p.IsAI ? null : sessions.Get(p.PlayerId)));
        var room = new GameRoom(gameId, match.MapId, seats, tables, settings, time, agent, records, this, _roomLog);
        _rooms[gameId] = room;
        foreach (var id in room.HumanPlayerIds) _byPlayer[id] = room;
        return room;
    }

    /// <summary>席位释放（断线超时）：玩家不再属于这局，可以重新匹配</summary>
    public void ReleasePlayer(string playerId, GameRoom room)
        => _byPlayer.TryRemove(new KeyValuePair<string, GameRoom>(playerId, room));

    public void OnGameOver(GameRoom room)
    {
        foreach (var id in room.HumanPlayerIds) ReleasePlayer(id, room);
    }

    public void Remove(GameRoom room)
    {
        _rooms.TryRemove(new KeyValuePair<string, GameRoom>(room.GameId, room));
        OnGameOver(room);
    }
}
