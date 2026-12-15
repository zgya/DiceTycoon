using DiceTycoon.Server.Matching;
using DiceTycoon.Server.Tests.Infrastructure;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Tests;

/// <summary>④ 选角：10 秒、不可重复、先选先得、超时随机、AI 选剩余</summary>
public class CharSelectTests
{
    private static Task<CharSelectResp> PickAsync(TestClient c, string matchId, int characterId)
        => c.RequestAsync<CharSelectReq, CharSelectResp>(new() { MatchId = matchId, CharacterId = characterId });

    private static async Task<List<(TestClient C, MatchFoundPush Found)>> MatchThreeAsync(TestServerFactory f)
    {
        var list = new List<(TestClient, MatchFoundPush)>();
        var clients = new List<TestClient>();
        for (var i = 0; i < 3; i++)
        {
            var (c, _) = await f.LoginAsync($"d{i}");
            await c.RequestAsync<MatchStartReq, MatchStartResp>(new() { MapId = GameHelper.MapId });
            clients.Add(c);
        }
        foreach (var c in clients) list.Add((c, await c.WaitAsync<MatchFoundPush>()));
        return list;
    }

    [Fact]
    public async Task CharSelectStart_HasDeadlineAndEnabledCharacters()
    {
        await using var f = new TestServerFactory();
        var players = await MatchThreeAsync(f);

        var start = await players[0].C.WaitAsync<CharSelectStartPush>();

        Assert.Equal(f.NowMs + (long)f.ServerSettings.CharSelectDuration.TotalMilliseconds, start.DeadlineMs);
        Assert.Equal(f.Get<CharSelectService>().AvailableCharacters(), start.AvailableCharacterIds);
        Assert.True(start.AvailableCharacterIds.Count >= 3);
        foreach (var (c, _) in players) await c.DisposeAsync();
    }

    [Fact]
    public async Task FirstComeFirstServed_NoDuplicates_DoneWhenAllHumansPicked()
    {
        await using var f = new TestServerFactory();
        var p = await MatchThreeAsync(f);
        var matchId = p[0].Found.MatchId;

        Assert.Equal(ErrorCode.Ok, (await PickAsync(p[0].C, matchId, 1)).Error);
        Assert.Equal(ErrorCode.CharacterTaken, (await PickAsync(p[1].C, matchId, 1)).Error);
        Assert.Equal(ErrorCode.InvalidCharacter, (await PickAsync(p[1].C, matchId, 999)).Error);
        Assert.Equal(ErrorCode.CharSelectClosed, (await PickAsync(p[1].C, "m-wrong", 2)).Error);
        Assert.Equal(ErrorCode.Ok, (await PickAsync(p[1].C, matchId, 2)).Error);
        // 每个座位只能选一次
        Assert.Equal(ErrorCode.CharSelectClosed, (await PickAsync(p[0].C, matchId, 3)).Error);

        var update = await p[2].C.WaitAsync<CharSelectUpdatePush>(u => u.Seat == 0);
        Assert.Equal(1, update.CharacterId);
        await p[2].C.WaitAsync<CharSelectUpdatePush>(u => u.Seat == 1 && u.CharacterId == 2);

        Assert.Equal(ErrorCode.Ok, (await PickAsync(p[2].C, matchId, 4)).Error);
        // 所有真人选完立即结束，不用等 10 秒
        foreach (var (c, _) in p)
        {
            var done = await c.WaitAsync<CharSelectDonePush>();
            Assert.Equal(new[] { 1, 2, 4 }, done.Assignments.Select(a => a.CharacterId));
            Assert.All(done.Assignments, a => Assert.False(a.Random));
            var started = await c.WaitAsync<GameStartedEvent>();
            Assert.Equal(new[] { 1, 2, 4 }, started.Players.Select(x => x.CharacterId));
        }
        // 结束后不能再选
        Assert.Equal(ErrorCode.CharSelectClosed, (await PickAsync(p[0].C, matchId, 3)).Error);
        foreach (var (c, _) in p) await c.DisposeAsync();
    }

    [Fact]
    public async Task Timeout_RandomlyAssignsUnpickedHumans()
    {
        await using var f = new TestServerFactory();
        var p = await MatchThreeAsync(f);
        var matchId = p[0].Found.MatchId;
        await PickAsync(p[0].C, matchId, 3);

        await f.AdvanceAsync(f.ServerSettings.CharSelectDuration - TimeSpan.FromMilliseconds(1));
        await p[0].C.AssertNoneAsync<CharSelectDonePush>();
        await f.AdvanceAsync(TimeSpan.FromMilliseconds(1));

        var done = await p[0].C.WaitAsync<CharSelectDonePush>();
        Assert.Equal(3, done.Assignments.First(a => a.Seat == 0).CharacterId);
        Assert.False(done.Assignments.First(a => a.Seat == 0).Random);
        Assert.All(done.Assignments.Where(a => a.Seat != 0), a => Assert.True(a.Random));
        Assert.Equal(3, done.Assignments.Select(a => a.CharacterId).Distinct().Count());
        Assert.All(done.Assignments, a => Assert.Contains(a.CharacterId, f.Get<CharSelectService>().AvailableCharacters()));
        await p[1].C.WaitAsync<GameStartedEvent>();
        foreach (var (c, _) in p) await c.DisposeAsync();
    }

    [Fact]
    public async Task Ai_PicksFromRemainingCharacters()
    {
        await using var f = new TestServerFactory();
        // 重复多局：AI 选的角色始终与真人和彼此不同
        for (var round = 0; round < 5; round++)
        {
            var game = await GameHelper.StartSoloAsync(f, $"solo{round}", characterId: 2);
            var c = game.Humans[0].Client;
            var started = c.Events.OfType<GameStartedEvent>().Single();
            Assert.Equal(2, started.Players[0].CharacterId);
            Assert.Equal(3, started.Players.Select(x => x.CharacterId).Distinct().Count());
            Assert.All(started.Players.Skip(1), x => Assert.True(x.IsAI));
            await c.DisposeAsync();
        }
    }
}
