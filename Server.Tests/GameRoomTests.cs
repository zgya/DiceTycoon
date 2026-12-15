using DiceTycoon.Config;
using DiceTycoon.Server.Tests.Infrastructure;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;
using Microsoft.Extensions.DependencyInjection;

namespace DiceTycoon.Server.Tests;

/// <summary>⑤ 对局：串行执行、Intent → 规则 → 带 seq 的事件广播、脱敏、AI 由服务器行动</summary>
public class GameRoomTests
{
    private static void AssertConsecutiveFromOne(IReadOnlyList<GameEvent> events)
    {
        for (var i = 0; i < events.Count; i++) Assert.Equal(i + 1, events[i].Seq);
    }

    [Fact]
    public async Task GameStart_BroadcastsSameSeqToAll_WithDeadlineAndRedaction()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var room = f.Room(game.GameId);
        var state = room.State!;
        var c0 = game.Client(0);
        var c1 = game.Client(1);
        await c0.WaitAsync<AwaitingInputEvent>();
        await c1.WaitAsync<AwaitingInputEvent>();

        var e0 = c0.Events;
        var e1 = c1.Events;
        AssertConsecutiveFromOne(e0);
        Assert.Equal(e0.Select(e => e.Seq), e1.Select(e => e.Seq));
        Assert.Equal(state.LastSeq, e0.Count);
        Assert.IsType<GameStartedEvent>(e0[0]);
        Assert.Equal(game.GameId, ((GameStartedEvent)e0[0]).GameId);

        Assert.Equal(0, state.Pending.Seat);
        var mine = e0.OfType<AwaitingInputEvent>().Last();
        var theirs = e1.OfType<AwaitingInputEvent>().Last();
        Assert.Equal(0, mine.Seat);
        Assert.NotNull(mine.Options);
        Assert.Null(theirs.Options);
        // 截止时间 = 现在 + 表现预算（≤ 上限）+ 15 秒
        var s = f.ServerSettings;
        Assert.InRange(mine.DeadlineMs, f.NowMs + (long)s.TurnTimeout.TotalMilliseconds, f.NowMs + (long)s.TurnTimeout.TotalMilliseconds + s.AnimBudgetCapMs);
        Assert.Equal(mine.DeadlineMs, theirs.DeadlineMs);
        Assert.Equal(mine.DeadlineMs, room.CurrentDeadlineMs);
        foreach (var (c, _, _, _) in game.Humans) await c.DisposeAsync();
    }

    [Fact]
    public async Task Intent_IsValidatedByRules_AndResultBroadcast()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var c0 = game.Client(0);
        var c1 = game.Client(1);
        var before = f.Room(game.GameId).State!.LastSeq;

        // 不是自己的回合：规则拒绝，没有事件
        Assert.Equal(ErrorCode.NotYourTurn, (await c1.SendIntentAsync(game.GameId, new RollDiceIntent())).Error);
        // gameId 不对
        Assert.Equal(ErrorCode.GameNotFound, (await c0.SendIntentAsync("g-wrong", new RollDiceIntent())).Error);
        // 阶段不对
        Assert.Equal(ErrorCode.InvalidPhase, (await c0.SendIntentAsync(game.GameId, new SkipBuyIntent())).Error);
        await f.WaitIdleAsync();
        Assert.Equal(before, f.Room(game.GameId).State!.LastSeq);

        // 合法：先回 IntentResp，再广播事件
        Assert.Equal(ErrorCode.Ok, (await c0.SendIntentAsync(game.GameId, new RollDiceIntent())).Error);
        var rolled0 = await c0.WaitAsync<DiceRolledEvent>();
        var rolled1 = await c1.WaitAsync<DiceRolledEvent>();
        Assert.Equal(0, rolled0.Seat);
        Assert.Equal(before + 1, rolled0.Seq);
        Assert.Equal(rolled0.Seq, rolled1.Seq);
        Assert.Equal(rolled0.Total, rolled1.Total);
        foreach (var (c, _, _, _) in game.Humans) await c.DisposeAsync();
    }

    [Fact]
    public async Task PlayerNotInGame_CannotSendIntent()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var (outsider, _) = await f.LoginAsync("outsider");
        await using var _ = outsider;

        var resp = await outsider.SendIntentAsync(game.GameId, new RollDiceIntent());

        Assert.Equal(ErrorCode.NotInGame, resp.Error);
        foreach (var (c, _, _, _) in game.Humans) await c.DisposeAsync();
    }

    [Fact]
    public async Task AiSeats_AreActedByServerAgent()
    {
        var counting = new CountingAgent();
        await using var f = new TestServerFactory
        {
            ExtraServices = s => s.AddSingleton<IPlayerAgent>(sp =>
            {
                counting.Inner = new DefaultAgent(sp.GetRequiredService<Tables>());
                return counting;
            }),
        };
        var game = await GameHelper.StartSoloAsync(f);
        var c = game.Humans[0].Client;
        var room = f.Room(game.GameId);

        // 真人走完自己的回合
        while (room.State!.Pending?.Seat == 0)
        {
            var resp = await c.SendIntentAsync(game.GameId, GameHelper.SimpleIntent(room.State.Pending.Phase));
            Assert.Equal(ErrorCode.Ok, resp.Error);
            await f.WaitIdleAsync();
        }
        Assert.Equal(0, counting.Calls);

        // AI 在表现预算 + 思考延迟后行动，直到又轮到真人
        await f.AdvanceUntilAsync(() => room.State!.Pending?.Seat == 0, "轮回真人");

        Assert.True(counting.Calls >= 2);
        Assert.Contains(counting.Seats, s => s == 1);
        Assert.Contains(counting.Seats, s => s == 2);
        await c.WaitAsync<TurnStartedEvent>(e => e.Seat == 1);
        await c.WaitAsync<TurnStartedEvent>(e => e.Seat == 2);
        AssertConsecutiveFromOne(c.Events);
        await c.DisposeAsync();
    }

    [Fact]
    public async Task AiSeat_WaitsForThinkDelay_BeforeActing()
    {
        await using var f = new TestServerFactory { Settings = s => { s.ThinkDelayMinMs = 1500; s.ThinkDelayMaxMs = 1500; } };
        var game = await GameHelper.StartSoloAsync(f);
        var c = game.Humans[0].Client;
        var room = f.Room(game.GameId);
        while (room.State!.Pending?.Seat == 0)
        {
            await c.SendIntentAsync(game.GameId, GameHelper.SimpleIntent(room.State.Pending.Phase));
            await f.WaitIdleAsync();
        }
        Assert.Equal(1, room.State.Pending!.Seat);
        var seq = room.State.LastSeq;

        // 结束回合这一批事件的预算很小，1.5 秒思考延迟之前 AI 不会动
        await f.AdvanceMsAsync(1000);
        Assert.Equal(seq, room.State.LastSeq);
        await f.AdvanceUntilAsync(() => room.State.LastSeq > seq, "AI 行动", stepMs: 100, maxSteps: 200);
        await c.DisposeAsync();
    }

    private sealed class CountingAgent : IPlayerAgent
    {
        public IPlayerAgent Inner = null!;
        public int Calls;
        public readonly List<int> Seats = new();

        public Intent Decide(GameView view, PendingInput pending, IRandom random)
        {
            Calls++;
            Seats.Add(pending.Seat);
            return Inner.Decide(view, pending, random);
        }
    }
}
