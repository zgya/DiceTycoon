using DiceTycoon.Server.Tests.Infrastructure;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Tests;

/// <summary>⑦ 断线托管、保留席位 120 秒、按 lastSeq 补发或发送脱敏快照</summary>
public class ReconnectTests
{
    [Fact]
    public async Task Disconnect_MarksOfflineAndHosted()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);

        await game.Client(0).DisposeAsync();

        var observer = game.Client(1);
        var offline = await observer.WaitAsync<ConnectionChangedEvent>(e => e.Seat == 0);
        var hosted = await observer.WaitAsync<HostingChangedEvent>(e => e.Seat == 0);
        Assert.False(offline.Online);
        Assert.True(hosted.Hosted);
        Assert.Equal(HostingReason.Disconnected, hosted.Reason);
        await f.WaitIdleAsync();
        var p0 = f.Room(game.GameId).State!.Players[0];
        Assert.False(p0.Online);
        Assert.True(p0.Hosted);
        foreach (var (c, _, _, _) in game.Humans.Skip(1)) await c.DisposeAsync();
    }

    [Fact]
    public async Task Reconnect_WithRecentLastSeq_ReplaysMissedEvents()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var room = f.Room(game.GameId);
        var old = game.Client(0);
        var lastSeq = old.LastSeq;
        await old.DisposeAsync();
        await game.Client(1).WaitAsync<HostingChangedEvent>(e => e.Seat == 0);
        // 断线期间托管：AI 替座位 0 行动
        await f.AdvanceMsAsync(f.ServerSettings.AnimBudgetCapMs + f.ServerSettings.ThinkDelayMaxMs);
        Assert.True(room.State!.LastSeq > lastSeq + 2);

        var (c, login) = await f.LoginAsync(game.Humans[0].DeviceId);
        await using var _ = c;
        Assert.Equal(game.GameId, login.ActiveGameId);
        // 重连之前的新连接不能操作
        Assert.Equal(ErrorCode.NotInGame, (await c.SendIntentAsync(game.GameId, new EndTurnIntent())).Error);

        var resp = await c.RequestAsync<ReconnectReq, ReconnectResp>(new() { GameId = game.GameId, LastSeq = lastSeq });

        Assert.Equal(ErrorCode.Ok, resp.Error);
        Assert.Equal(ReconnectMode.Delta, resp.Mode);
        Assert.Null(resp.Snapshot);
        Assert.Equal(Enumerable.Range((int)lastSeq + 1, resp.Events.Count).Select(i => (long)i), resp.Events.Select(e => e.Seq));
        Assert.Contains(resp.Events, e => e is ConnectionChangedEvent { Seat: 0, Online: false });
        // 补发的事件同样脱敏
        Assert.All(resp.Events.OfType<AwaitingInputEvent>().Where(e => e.Seat != 0), e => Assert.Null(e.Options));

        // 然后广播上线 + 取消托管
        var online = await c.WaitAsync<ConnectionChangedEvent>(e => e.Seat == 0 && e.Online);
        var unhosted = await c.WaitAsync<HostingChangedEvent>(e => e.Seat == 0 && !e.Hosted);
        Assert.Equal(resp.Events[^1].Seq + 1, online.Seq);
        Assert.Equal(HostingReason.Reconnected, unhosted.Reason);
        await f.WaitIdleAsync();
        Assert.True(room.State.Players[0].Online);
        Assert.False(room.State.Players[0].Hosted);
        foreach (var (h, _, _, _) in game.Humans.Skip(1)) await h.DisposeAsync();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task Reconnect_WithoutUsableLastSeq_SendsRedactedSnapshot(long lastSeq)
    {
        await using var f = new TestServerFactory { Settings = s => s.DeltaReplayMaxEvents = 3 };
        var game = await GameHelper.StartThreeHumansAsync(f);
        var room = f.Room(game.GameId);
        await game.Client(0).DisposeAsync();
        await game.Client(1).WaitAsync<HostingChangedEvent>(e => e.Seat == 0);
        await f.WaitIdleAsync();
        Assert.True(room.State!.LastSeq - lastSeq > 3);

        var (c, _) = await f.LoginAsync(game.Humans[0].DeviceId);
        await using var _ = c;
        var resp = await c.RequestAsync<ReconnectReq, ReconnectResp>(new() { GameId = game.GameId, LastSeq = lastSeq });

        Assert.Equal(ErrorCode.Ok, resp.Error);
        Assert.Equal(ReconnectMode.Snapshot, resp.Mode);
        var snap = resp.Snapshot;
        Assert.Equal(game.GameId, snap.GameId);
        Assert.Equal(0, snap.ViewerSeat);
        Assert.NotNull(snap.Players[0].Hand);
        Assert.Null(snap.Players[1].Hand);
        Assert.Null(snap.Players[2].Hand);
        Assert.Equal(room.CurrentDeadlineMs, snap.Pending.DeadlineMs);
        // 快照之后的事件从 snap.Seq + 1 继续
        var online = await c.WaitAsync<ConnectionChangedEvent>(e => e.Seat == 0 && e.Online);
        Assert.Equal(snap.Seq + 1, online.Seq);
        foreach (var (h, _, _, _) in game.Humans.Skip(1)) await h.DisposeAsync();
    }

    [Fact]
    public async Task SeatIsHeldForReconnectHold_ThenReleased()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var (_, _, playerId, deviceId) = game.Humans[0];
        await game.Client(0).DisposeAsync();
        await game.Client(1).WaitAsync<HostingChangedEvent>(e => e.Seat == 0);
        await f.WaitIdleAsync();

        await f.AdvanceAsync(f.ServerSettings.ReconnectHold - TimeSpan.FromSeconds(1));
        Assert.Equal(game.GameId, f.Rooms.FindByPlayer(playerId)?.GameId);

        await f.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Null(f.Rooms.FindByPlayer(playerId));

        var (c, login) = await f.LoginAsync(deviceId);
        await using var _ = c;
        Assert.Null(login.ActiveGameId);
        var resp = await c.RequestAsync<ReconnectReq, ReconnectResp>(new() { GameId = game.GameId, LastSeq = 0 });
        Assert.Equal(ErrorCode.NotInGame, resp.Error);
        // 席位释放后可以开始新的匹配；原座位继续由 AI 托管
        Assert.Equal(ErrorCode.Ok, (await c.RequestAsync<MatchStartReq, MatchStartResp>(new() { MapId = GameHelper.MapId })).Error);
        Assert.True(f.Room(game.GameId).State!.Players[0].Hosted);
        foreach (var (h, _, _, _) in game.Humans.Skip(1)) await h.DisposeAsync();
    }

    [Fact]
    public async Task DuplicateLogin_DuringGame_HostsUntilReconnect()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartThreeHumansAsync(f);
        var old = game.Client(0);

        var (c, login) = await f.LoginAsync(game.Humans[0].DeviceId);
        await using var _ = c;
        await old.WaitAsync<KickedPush>();
        Assert.Equal(game.GameId, login.ActiveGameId);
        await game.Client(1).WaitAsync<HostingChangedEvent>(e => e.Seat == 0 && e.Hosted);

        var resp = await c.RequestAsync<ReconnectReq, ReconnectResp>(new() { GameId = game.GameId, LastSeq = old.LastSeq });
        Assert.Equal(ErrorCode.Ok, resp.Error);
        await c.WaitAsync<HostingChangedEvent>(e => e.Seat == 0 && !e.Hosted && e.Reason == HostingReason.Reconnected);
        await old.DisposeAsync();
        foreach (var (h, _, _, _) in game.Humans.Skip(1)) await h.DisposeAsync();
    }
}
