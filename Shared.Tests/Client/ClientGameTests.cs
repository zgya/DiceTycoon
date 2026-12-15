using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;
using DiceTycoon.Shared.Tests.Rules;
using MessagePack;

namespace DiceTycoon.Shared.Tests.Client;

/// <summary>
/// 客户端事件模型：只用收到的（脱敏）事件重建场面，每一步都必须和服务器按该座位生成的快照完全一致。
/// </summary>
public class ClientGameTests
{
    private static string Json(GameSnapshot s) => MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(s, ProtocolSerializer.Options));

    private static void AssertSameSnapshot(GameSnapshot expected, GameSnapshot actual, string where)
    {
        var e = Json(expected);
        var a = Json(actual);
        if (e != a) Assert.Fail($"{where}\n期望：{e}\n实际：{a}");
    }

    /// <summary>用 AI 打一整局；每一批事件按座位脱敏后喂给对应的 ClientGame，并和快照比对</summary>
    private static int PlayAndMirror(Tables tables, ulong seed, int[] characters, int resyncAtStep = -1)
    {
        var engine = new GameEngine(tables, new SeededRandom(seed));
        var agent = new DefaultAgent(tables);
        var aiRandom = new SeededRandom(seed * 31 + 7);
        var setup = new GameSetup
        {
            GameId = $"g{seed}",
            MapId = 1,
            Seats = characters.Select((c, i) => new SeatSetup { PlayerId = $"p{i}", Nickname = $"P{i}", CharacterId = c }).ToList(),
        };
        var start = engine.Start(setup);
        var state = start.State;
        var mirrors = Enumerable.Range(0, characters.Length).Select(seat => new ClientGame(tables, seat)).ToList();

        void Feed(List<GameEvent> events, string where)
        {
            for (var seat = 0; seat < mirrors.Count; seat++)
            {
                mirrors[seat].ApplyAll(Visibility.RedactAll(events, seat));
                AssertSameSnapshot(Visibility.Snapshot(state, seat), mirrors[seat].Snapshot, $"seed={seed} seat={seat} {where}");
            }
        }

        Feed(start.Events, "开局");
        var steps = 0;
        for (; steps < 5000 && state.Phase != Phase.GameOver; steps++)
        {
            // 偶尔插入托管 / 离线变化（服务器的系统输入）
            if (steps % 37 == 5)
            {
                var s = steps % 3;
                var hosting = engine.ApplySystem(state, new SetHostingInput { Seat = s, Hosted = !state.Players[s].Hosted, Reason = HostingReason.Timeout });
                Feed(hosting.Events, $"step={steps} 托管");
                var online = engine.ApplySystem(state, new SetOnlineInput { Seat = s, Online = !state.Players[s].Online });
                Feed(online.Events, $"step={steps} 在线");
            }

            // 断线重连：用快照重建其中一个座位
            if (steps == resyncAtStep) mirrors[1] = ClientGame.FromSnapshot(tables, Visibility.Snapshot(state, 1));

            var pending = state.Pending!;
            // AI 用客户端模型生成的视图做决策（与 BotClient 相同）
            var intent = agent.Decide(mirrors[pending.Seat].ToView(), pending, aiRandom);
            var r = engine.Apply(state, pending.Seat, intent);
            Assert.True(r.IsOk, $"seed={seed} step={steps} {intent.GetType().Name}: {r.Error}");
            Feed(r.Events, $"step={steps} {intent.GetType().Name}");
        }
        Assert.Equal(Phase.GameOver, state.Phase);
        return steps;
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void FixtureTables_MirrorMatchesSnapshotAfterEveryBatch(ulong seed)
        => PlayAndMirror(TestGame.Tables, seed, new[] { 1, 2, 3 });

    [Fact]
    public void LiveTables_ManyGames_MirrorMatchesSnapshotAfterEveryBatch()
    {
        var characters = new[] { new[] { 1, 2, 3 }, new[] { 2, 3, 4 }, new[] { 4, 1, 2 }, new[] { 3, 4, 1 } };
        for (ulong seed = 100; seed < 140; seed++)
            PlayAndMirror(TestGame.LiveTables, seed, characters[seed % 4]);
    }

    [Fact]
    public void FromSnapshot_ThenContinueWithEvents_StaysInSync()
    {
        for (ulong seed = 200; seed < 210; seed++)
            PlayAndMirror(TestGame.LiveTables, seed, new[] { 1, 2, 4 }, resyncAtStep: 40);
    }

    [Fact]
    public void Apply_RejectsGapInSeq()
    {
        var engine = new GameEngine(TestGame.Tables, new SeededRandom(1));
        var start = engine.Start(new GameSetup
        {
            GameId = "g", MapId = 1,
            Seats = Enumerable.Range(0, 3).Select(i => new SeatSetup { PlayerId = $"p{i}", Nickname = $"P{i}", CharacterId = i + 1 }).ToList(),
        });
        var mirror = new ClientGame(TestGame.Tables, 0);

        mirror.Apply(start.Events[0]);
        Assert.Throws<InvalidOperationException>(() => mirror.Apply(start.Events[2]));
        // 重复的旧事件直接忽略（断线重连补发时可能重叠）
        mirror.Apply(start.Events[0]);
        Assert.Equal(1, mirror.Snapshot.Seq);
    }

    [Fact]
    public void Apply_BeforeGameStarted_Throws()
    {
        var mirror = new ClientGame(TestGame.Tables, 0);
        Assert.Throws<InvalidOperationException>(() => mirror.Apply(new RoundStartedEvent { Seq = 1, Round = 1 }));
    }
}
