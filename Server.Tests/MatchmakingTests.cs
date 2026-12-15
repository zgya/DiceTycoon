using DiceTycoon.Config;
using DiceTycoon.Server.Matching;
using DiceTycoon.Server.Tests.Infrastructure;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Tests;

/// <summary>③ 随机匹配：按地图排队、满 3 人成局、30 秒 AI 补位、取消、断线取消、不能重复排队</summary>
public class MatchmakingTests
{
    private static Task<MatchStartResp> StartAsync(TestClient c, int mapId = GameHelper.MapId)
        => c.RequestAsync<MatchStartReq, MatchStartResp>(new() { MapId = mapId });

    [Fact]
    public async Task ThreePlayers_MatchImmediately_SeatsInQueueOrder()
    {
        await using var f = new TestServerFactory();
        var clients = new List<(TestClient C, string Id)>();
        for (var i = 0; i < 3; i++)
        {
            var (c, login) = await f.LoginAsync($"d{i}");
            clients.Add((c, login.PlayerId));
            Assert.Equal(ErrorCode.Ok, (await StartAsync(c)).Error);
        }

        string? matchId = null;
        for (var i = 0; i < 3; i++)
        {
            var found = await clients[i].C.WaitAsync<MatchFoundPush>();
            Assert.Equal(i, found.YourSeat);
            Assert.Equal(clients.Select(x => x.Id), found.Players.Select(p => p.PlayerId));
            Assert.All(found.Players, p => Assert.False(p.IsAI));
            matchId ??= found.MatchId;
            Assert.Equal(matchId, found.MatchId);
            var cs = await clients[i].C.WaitAsync<CharSelectStartPush>();
            Assert.Equal(matchId, cs.MatchId);
        }
        Assert.Equal(0, f.Get<Matchmaker>().QueuedCount(GameHelper.MapId));
        foreach (var (c, _) in clients) await c.DisposeAsync();
    }

    [Fact]
    public async Task NotEnoughPlayers_FilledWithAi_AfterFillTimeout()
    {
        await using var f = new TestServerFactory();
        var (c, login) = await f.LoginAsync("solo");
        await using var _ = c;
        await StartAsync(c);
        var status = await c.WaitAsync<MatchStatusPush>();
        Assert.Equal(1, status.MatchedCount);
        Assert.Equal((long)f.ServerSettings.MatchFillTimeout.TotalMilliseconds, status.FillTimeoutMs);

        await f.AdvanceAsync(f.ServerSettings.MatchFillTimeout - TimeSpan.FromMilliseconds(1));
        await c.AssertNoneAsync<MatchFoundPush>();

        await f.AdvanceAsync(TimeSpan.FromMilliseconds(1));
        var found = await c.WaitAsync<MatchFoundPush>();

        Assert.Equal(3, found.Players.Count);
        Assert.Equal(login.PlayerId, found.Players[0].PlayerId);
        Assert.Equal(0, found.YourSeat);
        var ais = found.Players.Where(p => p.IsAI).ToList();
        Assert.Equal(2, ais.Count);
        Assert.Equal(new[] { 1, 2 }, ais.Select(p => p.Seat));
        Assert.All(ais, p => Assert.StartsWith("ai-", p.PlayerId));
        var names = f.Get<Tables>().TbAiName.DataList.Select(n => n.Name).ToHashSet();
        Assert.All(ais, p => Assert.Contains(p.Nickname, names));
        Assert.NotEqual(ais[0].Nickname, ais[1].Nickname);
    }

    [Fact]
    public async Task FillTimeout_CountsFromFirstPlayerInQueue()
    {
        await using var f = new TestServerFactory();
        var (a, _) = await f.LoginAsync("a");
        var (b, _) = await f.LoginAsync("b");
        await StartAsync(a);
        await f.AdvanceAsync(TimeSpan.FromSeconds(20));
        await StartAsync(b);

        await f.AdvanceAsync(f.ServerSettings.MatchFillTimeout - TimeSpan.FromSeconds(20));

        var found = await b.WaitAsync<MatchFoundPush>();
        Assert.Equal(1, found.YourSeat);
        Assert.Equal(new[] { false, false, true }, found.Players.Select(p => p.IsAI));
        await a.WaitAsync<MatchFoundPush>();
        await a.DisposeAsync();
        await b.DisposeAsync();
    }

    [Fact]
    public async Task Cancel_RemovesFromQueue()
    {
        await using var f = new TestServerFactory();
        var (c, _) = await f.LoginAsync("solo");
        await using var _ = c;
        await StartAsync(c);

        var cancel = await c.RequestAsync<MatchCancelReq, MatchCancelResp>(new());
        var again = await c.RequestAsync<MatchCancelReq, MatchCancelResp>(new());

        Assert.Equal(ErrorCode.Ok, cancel.Error);
        Assert.Equal(ErrorCode.NotInQueue, again.Error);
        await f.AdvanceAsync(f.ServerSettings.MatchFillTimeout * 2);
        await c.AssertNoneAsync<MatchFoundPush>();
        // 取消后可以重新排队
        Assert.Equal(ErrorCode.Ok, (await StartAsync(c)).Error);
    }

    [Fact]
    public async Task SamePlayer_CannotQueueTwice()
    {
        await using var f = new TestServerFactory();
        var (c, _) = await f.LoginAsync("solo");
        await using var _ = c;

        Assert.Equal(ErrorCode.Ok, (await StartAsync(c)).Error);
        Assert.Equal(ErrorCode.AlreadyInQueue, (await StartAsync(c)).Error);
        Assert.Equal(1, f.Get<Matchmaker>().QueuedCount(GameHelper.MapId));
    }

    [Fact]
    public async Task InvalidMap_IsRejected()
    {
        await using var f = new TestServerFactory();
        var (c, _) = await f.LoginAsync("solo");
        await using var _ = c;

        Assert.Equal(ErrorCode.InvalidMap, (await StartAsync(c, 999)).Error);
    }

    [Fact]
    public async Task DisconnectWhileQueued_CancelsMatching()
    {
        await using var f = new TestServerFactory();
        var mm = f.Get<Matchmaker>();
        var (a, loginA) = await f.LoginAsync("a");
        await StartAsync(a);
        await a.DisposeAsync();
        await TestServerFactory.WaitUntilAsync(() => !mm.IsQueued(loginA.PlayerId), "断线后取消排队");

        var others = new List<(TestClient C, string Id)>();
        foreach (var d in new[] { "b", "c", "d" })
        {
            var (c, login) = await f.LoginAsync(d);
            others.Add((c, login.PlayerId));
            await StartAsync(c);
        }

        var found = await others[0].C.WaitAsync<MatchFoundPush>();
        Assert.Equal(others.Select(o => o.Id), found.Players.Select(p => p.PlayerId));
        foreach (var (c, _) in others) await c.DisposeAsync();
    }

    [Fact]
    public async Task DuplicateLogin_WhileQueued_OldConnectionDoesNotCancelNewQueue()
    {
        await using var f = new TestServerFactory();
        var mm = f.Get<Matchmaker>();
        var (oldC, login) = await f.LoginAsync("a");
        await StartAsync(oldC);

        var (newC, _) = await f.LoginAsync("a");
        await using var _ = newC;
        Assert.True(await oldC.WaitClosedAsync());
        // 旧连接断开取消了旧的排队；新连接可以重新排队，且之后不受旧连接影响
        await TestServerFactory.WaitUntilAsync(() => !mm.IsQueued(login.PlayerId), "旧连接断开取消排队");
        Assert.Equal(ErrorCode.Ok, (await StartAsync(newC)).Error);
        await Task.Delay(100);
        Assert.True(mm.IsQueued(login.PlayerId));
        await oldC.DisposeAsync();
    }

    [Fact]
    public async Task PlayerInCharSelectOrGame_CannotQueue()
    {
        await using var f = new TestServerFactory();
        var (c, _) = await f.LoginAsync("solo");
        await using var _ = c;
        await StartAsync(c);
        await f.AdvanceAsync(f.ServerSettings.MatchFillTimeout);
        var found = await c.WaitAsync<MatchFoundPush>();

        // 选角中
        Assert.Equal(ErrorCode.AlreadyInGame, (await StartAsync(c)).Error);

        await c.RequestAsync<CharSelectReq, CharSelectResp>(new() { MatchId = found.MatchId, CharacterId = 1 });
        await c.WaitAsync<GameStartedEvent>();
        // 对局中
        Assert.Equal(ErrorCode.AlreadyInGame, (await StartAsync(c)).Error);
    }
}
