using DiceTycoon.Server.Game;
using DiceTycoon.Server.Tests.Infrastructure;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Tests;

/// <summary>⑥ 超时代打、连续 2 次超时托管、有效 Intent 取消托管</summary>
public class HostingTests
{
    /// <summary>推进到当前等待输入的截止时间，触发一次超时</summary>
    private static Task TimeoutCurrentAsync(TestServerFactory f, GameRoom room)
        => f.AdvanceMsAsync(room.CurrentDeadlineMs - f.NowMs);

    /// <summary>让座位 0 连续超时直到进入托管（期间其他真人座位也会超时）</summary>
    private static async Task MakeSeat0HostedAsync(TestServerFactory f, GameRoom room)
    {
        for (var guard = 0; guard < 50 && !room.State!.Players[0].Hosted; guard++)
            await TimeoutCurrentAsync(f, room);
        Assert.True(room.State!.Players[0].Hosted);
    }

    [Fact]
    public async Task Timeout_AgentActsForPlayer_SecondConsecutiveTimeout_EntersHosting()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var room = f.Room(game.GameId);
        var observer = game.Client(1);
        Assert.Equal(0, room.State!.Pending!.Seat);
        Assert.Equal(Phase.PreRoll, room.State.Pending.Phase);
        var seq = room.State.LastSeq;

        // 截止前 1 毫秒什么都不会发生
        await f.AdvanceMsAsync(room.CurrentDeadlineMs - f.NowMs - 1);
        Assert.Equal(seq, room.State.LastSeq);

        // 第 1 次超时：服务器代掷骰，不托管
        await f.AdvanceMsAsync(1);
        var rolled = await observer.WaitAsync<DiceRolledEvent>();
        Assert.Equal(0, rolled.Seat);
        Assert.False(room.State.Players[0].Hosted);

        // 第 2 次连续超时（座位 0 的下一次等待输入）：进入托管
        while (room.State.Pending!.Seat != 0) await TimeoutCurrentAsync(f, room);
        await TimeoutCurrentAsync(f, room);
        var hosted = await observer.WaitAsync<HostingChangedEvent>(e => e.Seat == 0);
        Assert.True(hosted.Hosted);
        Assert.Equal(HostingReason.Timeout, hosted.Reason);
        Assert.True(room.State.Players[0].Hosted);
        foreach (var (c, _, _, _) in game.Humans) await c.DisposeAsync();
    }

    [Fact]
    public async Task ValidIntent_ResetsConsecutiveTimeoutCount()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var room = f.Room(game.GameId);
        var c0 = game.Client(0);

        // 超时 1 次（代掷骰），然后自己操作一次，再超时 1 次：不托管
        await TimeoutCurrentAsync(f, room);
        // 掷骰后可能直接结束回合（例如进拘留所）：其他座位超时不影响座位 0 的计数
        while (room.State!.Pending!.Seat != 0) await TimeoutCurrentAsync(f, room);
        Assert.Equal(ErrorCode.Ok,(await c0.SendIntentAsync(game.GameId, GameHelper.SimpleIntent(room.State.Pending.Phase))).Error);
        await f.WaitIdleAsync();
        while (room.State.Pending!.Seat != 0) await TimeoutCurrentAsync(f, room);
        await TimeoutCurrentAsync(f, room);

        Assert.False(room.State.Players[0].Hosted);
        foreach (var (c, _, _, _) in game.Humans) await c.DisposeAsync();
    }

    [Fact]
    public async Task HostedPlayer_IsActedQuickly_AndAnyValidIntentCancelsHosting()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var room = f.Room(game.GameId);
        var c0 = game.Client(0);
        await MakeSeat0HostedAsync(f, room);

        // 等到再次轮到座位 0：托管时由 AI 在表现预算 + 思考延迟内行动，不用等 15 秒
        await f.AdvanceUntilAsync(() => room.State!.Pending?.Seat == 0, "轮到座位 0", stepMs: 500);
        var seq = room.State!.LastSeq;
        await f.AdvanceMsAsync(f.ServerSettings.AnimBudgetCapMs + f.ServerSettings.ThinkDelayMaxMs);
        Assert.True(room.State.LastSeq > seq);

        // 再次轮到座位 0 时，玩家自己操作 → 取消托管
        await f.AdvanceUntilAsync(() => room.State!.Pending?.Seat == 0, "轮到座位 0", stepMs: 500);
        Assert.True(room.State.Players[0].Hosted);
        var resp = await c0.SendIntentAsync(game.GameId, GameHelper.SimpleIntent(room.State.Pending!.Phase));
        Assert.Equal(ErrorCode.Ok, resp.Error);
        var changed = await game.Client(2).WaitAsync<HostingChangedEvent>(e => e.Seat == 0 && !e.Hosted);
        Assert.Equal(HostingReason.Manual, changed.Reason);
        await f.WaitIdleAsync();
        Assert.False(room.State.Players[0].Hosted);
        foreach (var (c, _, _, _) in game.Humans) await c.DisposeAsync();
    }

    [Fact]
    public async Task CancelHostingIntent_WorksOutsideOwnTurn()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var room = f.Room(game.GameId);
        await MakeSeat0HostedAsync(f, room);
        await f.AdvanceUntilAsync(() => room.State!.Pending?.Seat != 0, "轮到别人", stepMs: 500);

        var resp = await game.Client(0).SendIntentAsync(game.GameId, new CancelHostingIntent());

        Assert.Equal(ErrorCode.Ok, resp.Error);
        var changed = await game.Client(1).WaitAsync<HostingChangedEvent>(e => e.Seat == 0 && !e.Hosted);
        Assert.Equal(HostingReason.Manual, changed.Reason);
        foreach (var (c, _, _, _) in game.Humans) await c.DisposeAsync();
    }
}
