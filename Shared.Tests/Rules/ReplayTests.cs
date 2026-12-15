using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;
using MessagePack;

namespace DiceTycoon.Shared.Tests.Rules;

/// <summary>回放：种子 + 成功的输入序列可以完全重现一局（服务器写入战绩，BotClient 用来核对结果）</summary>
public class ReplayTests
{
    private static byte[] Bytes(List<GameEvent> events) => MessagePackSerializer.Serialize(events, ProtocolSerializer.Options);

    /// <summary>用 RecordingGame 打一局：AI 决策，中间夹杂非法输入（不应被记录、不应影响随机数）和系统输入</summary>
    private static (RecordingGame Game, List<GameEvent> Events) Play(Tables tables, ulong seed)
    {
        var game = new RecordingGame(tables, seed);
        var agent = new DefaultAgent(tables);
        var noise = new SeededRandom(seed + 99);
        var events = new List<GameEvent>();
        var start = game.Start(new GameSetup
        {
            GameId = $"g{seed}", MapId = 1,
            Seats = Enumerable.Range(0, 3).Select(i => new SeatSetup { PlayerId = $"p{i}", Nickname = $"P{i}", IsAI = i == 2, CharacterId = (int)((seed + (ulong)i) % 4) + 1 }).ToList(),
        });
        events.AddRange(start.Events);

        Intent[] junk = { new RollDiceIntent(), new SkipBuyIntent(), new EndTurnIntent(), new BuyPropertyIntent { TileIndex = 3 }, new UpgradeIntent { TileIndex = 1 }, new UseCardIntent { CardInstanceId = 999 } };
        for (var step = 0; step < 5000 && game.State.Phase != Phase.GameOver; step++)
        {
            // 非法输入：别人的回合 / 错误阶段
            if (noise.Next(0, 4) == 0)
            {
                var r = game.Apply((game.State.Pending!.Seat + 1) % 3, junk[noise.Next(0, junk.Length)]);
                Assert.False(r.IsOk);
            }
            if (noise.Next(0, 20) == 0)
            {
                var seat = noise.Next(0, 3);
                events.AddRange(game.ApplySystem(new SetHostingInput { Seat = seat, Hosted = !game.State.Players[seat].Hosted, Reason = HostingReason.Timeout }).Events);
                events.AddRange(game.ApplySystem(new SetOnlineInput { Seat = seat, Online = !game.State.Players[seat].Online }).Events);
            }
            var pending = game.State.Pending!;
            var applied = game.Apply(pending.Seat, agent.Decide(GameView.Create(game.State, pending.Seat), pending, noise));
            Assert.True(applied.IsOk);
            events.AddRange(applied.Events);
        }
        Assert.Equal(Phase.GameOver, game.State.Phase);
        return (game, events);
    }

    [Fact]
    public void Replay_ReproducesIdenticalEventsAndFinalState()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var (game, events) = Play(TestGame.LiveTables, seed);

            var replayed = ReplayRunner.Run(TestGame.LiveTables, game.Replay);

            Assert.Equal(Bytes(events), Bytes(replayed.Events));
            Assert.Equal(
                MessagePackSerializer.Serialize(Visibility.Snapshot(game.State, 0), ProtocolSerializer.Options),
                MessagePackSerializer.Serialize(Visibility.Snapshot(replayed.State, 0), ProtocolSerializer.Options));
        }
    }

    [Fact]
    public void Replay_SurvivesSerialization()
    {
        var (game, events) = Play(TestGame.Tables, 7);

        var bytes = MessagePackSerializer.Serialize(game.Replay, ProtocolSerializer.Options);
        var copy = MessagePackSerializer.Deserialize<GameReplay>(bytes, ProtocolSerializer.Options);

        Assert.Equal(7UL, copy.Seed);
        Assert.Equal(3, copy.Players.Count);
        Assert.True(copy.Players[2].IsAI);
        Assert.Equal(Bytes(events), Bytes(ReplayRunner.Run(TestGame.Tables, copy).Events));
    }

    [Fact]
    public void Replay_OnlyRecordsSuccessfulInputs()
    {
        var game = new RecordingGame(TestGame.Tables, 3);
        game.Start(new GameSetup
        {
            GameId = "g", MapId = 1,
            Seats = Enumerable.Range(0, 3).Select(i => new SeatSetup { PlayerId = $"p{i}", Nickname = $"P{i}", CharacterId = i + 1 }).ToList(),
        });

        Assert.False(game.Apply(1, new RollDiceIntent()).IsOk);
        Assert.True(game.Apply(0, new RollDiceIntent()).IsOk);
        game.ApplySystem(new SetHostingInput { Seat = 2, Hosted = true, Reason = HostingReason.Disconnected });
        game.ApplySystem(new SetHostingInput { Seat = 2, Hosted = true, Reason = HostingReason.Disconnected }); // 无变化，不记录

        Assert.Equal(new[] { ReplayStepKind.Intent, ReplayStepKind.Hosting }, game.Replay.Steps.Select(s => s.Kind));
        Assert.Equal(HostingReason.Disconnected, game.Replay.Steps[1].Reason);
    }

    [Fact]
    public void Replay_WithInvalidStep_Throws()
    {
        var (game, _) = Play(TestGame.Tables, 5);
        game.Replay.Steps.Insert(0, new ReplayStep { Kind = ReplayStepKind.Intent, Seat = 1, Intent = new EndTurnIntent() });

        Assert.Throws<InvalidOperationException>(() => ReplayRunner.Run(TestGame.Tables, game.Replay));
    }
}
