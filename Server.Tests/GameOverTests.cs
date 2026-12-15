using DiceTycoon.Server.Tests.Infrastructure;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Config;
using DiceTycoon.Shared.Rules;
using MessagePack;
using Microsoft.EntityFrameworkCore;

namespace DiceTycoon.Server.Tests;

/// <summary>⑧ 对局结束：写战绩、玩家可以重新匹配、房间保留 60 秒后销毁</summary>
public class GameOverTests
{
    [Fact]
    public async Task FullGame_PlayedToEnd_WritesRecord_ThenRoomDestroyed()
    {
        await using var f = new TestServerFactory();
        var game = await GameHelper.StartSoloAsync(f);
        var (c, _, playerId, _) = game.Humans[0];
        var room = f.Room(game.GameId);

        // 真人一直不操作：连续超时后托管，整局由服务器 AI 打完
        await f.AdvanceUntilAsync(() => room.IsOver, "对局结束", stepMs: 3000, maxSteps: 20000);

        var over = await c.WaitAsync<GameOverEvent>(timeout: TimeSpan.FromSeconds(10));
        var events = c.Events;
        Assert.Equal(Enumerable.Range(1, events.Count).Select(i => (long)i), events.Select(e => e.Seq));
        Assert.Contains(events, e => e is HostingChangedEvent { Seat: 0, Hosted: true, Reason: HostingReason.Timeout });
        Assert.Equal(3, over.Rankings.Count);

        // 战绩
        await using (var db = f.CreateDb())
        {
            var record = await db.GameRecords.Include(r => r.Players).SingleAsync();
            Assert.Equal(game.GameId, record.GameId);
            Assert.Equal(GameHelper.MapId, record.MapId);
            Assert.Equal(over.TotalRounds, record.TotalRounds);
            Assert.Equal(over.Reason.ToString(), record.Reason);
            Assert.True(record.EndedAt > record.StartedAt);
            Assert.Equal(3, record.Players.Count);
            var human = record.Players.Single(p => p.Seat == 0);
            Assert.Equal(playerId, human.PlayerId);
            Assert.False(human.IsAI);
            Assert.All(record.Players.Where(p => p.Seat != 0), p => Assert.True(p.IsAI));
            foreach (var r in over.Rankings)
            {
                var p = record.Players.Single(x => x.Seat == r.Seat);
                Assert.Equal(r.Rank, p.Rank);
                Assert.Equal(r.TotalAssets, p.TotalAssets);
            }
        }

        // 回放：用 Shared 重放，按座位 0 脱敏后与客户端实际收到的事件逐条一致（截止时间由服务器填写，不参与比较）
        var http = f.CreateClient();
        var replayBytes = await http.GetByteArrayAsync($"/debug/replay/{game.GameId}");
        var replay = MessagePackSerializer.Deserialize<GameReplay>(replayBytes, ProtocolSerializer.Options);
        Assert.Equal(game.GameId, replay.GameId);
        var replayed = ReplayRunner.Run(f.Get<Tables>(), replay);
        foreach (var e in events.OfType<AwaitingInputEvent>()) e.DeadlineMs = 0;
        Assert.Equal(
            MessagePackSerializer.Serialize(events, ProtocolSerializer.Options),
            MessagePackSerializer.Serialize(Visibility.RedactAll(replayed.Events, 0), ProtocolSerializer.Options));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await http.GetAsync("/debug/replay/g-unknown")).StatusCode);

        // 玩家立即可以重新匹配，登录不再返回这局
        Assert.Null(f.Rooms.FindByPlayer(playerId));
        Assert.Equal(ErrorCode.Ok, (await c.RequestAsync<MatchStartReq, MatchStartResp>(new() { MapId = GameHelper.MapId })).Error);
        Assert.Equal(ErrorCode.Ok, (await c.RequestAsync<MatchCancelReq, MatchCancelResp>(new())).Error);

        // 保留期内仍可重连查看结算
        var snap = await c.RequestAsync<ReconnectReq, ReconnectResp>(new() { GameId = game.GameId, LastSeq = 0 });
        Assert.Equal(ErrorCode.Ok, snap.Error);
        Assert.Equal(Phase.GameOver, snap.Snapshot.Phase);

        await f.AdvanceAsync(f.ServerSettings.RoomKeepAfterGameOver - TimeSpan.FromSeconds(1));
        Assert.NotNull(f.Rooms.Find(game.GameId));
        await f.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Null(f.Rooms.Find(game.GameId));
        await room.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var gone = await c.RequestAsync<ReconnectReq, ReconnectResp>(new() { GameId = game.GameId, LastSeq = 0 });
        Assert.Equal(ErrorCode.GameNotFound, gone.Error);
        await c.DisposeAsync();
    }
}
