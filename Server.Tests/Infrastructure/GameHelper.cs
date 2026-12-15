using DiceTycoon.Server.Game;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Tests.Infrastructure;

public sealed record StartedGame(string GameId, List<(TestClient Client, int Seat, string PlayerId, string DeviceId)> Humans)
{
    public TestClient Client(int seat) => Humans.First(h => h.Seat == seat).Client;
}

/// <summary>集成测试的常用流程：匹配 → 选角 → 开局，以及按阶段的最简操作</summary>
public static class GameHelper
{
    public const int MapId = 1;

    /// <summary>1 个真人 + 2 个 AI（等待补位），真人选 characterId</summary>
    public static async Task<StartedGame> StartSoloAsync(TestServerFactory f, string deviceId = "solo", int characterId = 1)
    {
        var (c, login) = await f.LoginAsync(deviceId);
        var start = await c.RequestAsync<MatchStartReq, MatchStartResp>(new() { MapId = MapId });
        Assert.Equal(ErrorCode.Ok, start.Error);
        await f.AdvanceAsync(f.ServerSettings.MatchFillTimeout);
        var found = await c.WaitAsync<MatchFoundPush>();
        var pick = await c.RequestAsync<CharSelectReq, CharSelectResp>(new() { MatchId = found.MatchId, CharacterId = characterId });
        Assert.Equal(ErrorCode.Ok, pick.Error);
        await c.WaitAsync<CharSelectDonePush>();
        var started = await c.WaitAsync<GameStartedEvent>();
        await f.WaitIdleAsync();
        return new StartedGame(started.GameId, new() { (c, found.YourSeat, login.PlayerId, deviceId) });
    }

    /// <summary>3 个真人立即成局，座位 i 选角色 i+1</summary>
    public static async Task<StartedGame> StartThreeHumansAsync(TestServerFactory f, string prefix = "h")
    {
        var humans = new List<(TestClient, int, string, string)>();
        var clients = new List<(TestClient Client, string PlayerId, string DeviceId)>();
        for (var i = 0; i < 3; i++)
        {
            var device = $"{prefix}{i}";
            var (c, login) = await f.LoginAsync(device);
            Assert.Equal(ErrorCode.Ok, (await c.RequestAsync<MatchStartReq, MatchStartResp>(new() { MapId = MapId })).Error);
            clients.Add((c, login.PlayerId, device));
        }
        foreach (var (c, playerId, device) in clients)
        {
            var found = await c.WaitAsync<MatchFoundPush>();
            Assert.Equal(ErrorCode.Ok, (await c.RequestAsync<CharSelectReq, CharSelectResp>(new() { MatchId = found.MatchId, CharacterId = found.YourSeat + 1 })).Error);
            humans.Add((c, found.YourSeat, playerId, device));
        }
        string? gameId = null;
        foreach (var (c, _, _, _) in humans) gameId = (await c.WaitAsync<GameStartedEvent>()).GameId;
        await f.WaitIdleAsync();
        return new StartedGame(gameId!, humans);
    }

    public static GameRoom Room(this TestServerFactory f, string gameId) => f.Rooms.Find(gameId) ?? throw new InvalidOperationException("房间不存在");

    /// <summary>按阶段的最保守操作：掷骰 / 不买 / 结束回合</summary>
    public static Intent SimpleIntent(Phase phase) => phase switch
    {
        Phase.PreRoll => new RollDiceIntent(),
        Phase.AwaitBuy => new SkipBuyIntent(),
        _ => new EndTurnIntent(),
    };

    public static Task<IntentResp> SendIntentAsync(this TestClient c, string gameId, Intent intent)
        => c.RequestAsync<IntentReq, IntentResp>(new() { GameId = gameId, Intent = intent });

    /// <summary>不断推进虚拟时钟（每步 stepMs），直到条件成立</summary>
    public static async Task AdvanceUntilAsync(this TestServerFactory f, Func<bool> condition, string what, int stepMs = 1000, int maxSteps = 5000)
    {
        for (var i = 0; i < maxSteps; i++)
        {
            if (condition()) return;
            await f.AdvanceMsAsync(stepMs);
        }
        throw new TimeoutException("虚拟时钟推进到上限仍未满足：" + what);
    }
}
