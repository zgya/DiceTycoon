using DiceTycoon.Server.Tests.Infrastructure;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Tests;

/// <summary>① /ws、Envelope、心跳、限流</summary>
public class GatewayTests
{
    [Fact]
    public async Task Heartbeat_EchoesClientTime_AndReturnsServerTime()
    {
        await using var f = new TestServerFactory { RealHeartbeatAndRateLimit = true };
        await using var c = await f.ConnectAsync();

        var resp = await c.RequestAsync<HeartbeatReq, HeartbeatResp>(new() { ClientTimeMs = 123 });

        Assert.Equal(123, resp.ClientTimeMs);
        Assert.Equal(f.NowMs, resp.ServerTimeMs);
    }

    [Fact]
    public async Task NoMessageForHeartbeatTimeout_Disconnects()
    {
        await using var f = new TestServerFactory { RealHeartbeatAndRateLimit = true };
        await using var c = await f.ConnectAsync();
        var timeout = f.ServerSettings.HeartbeatTimeout;
        await c.RequestAsync<HeartbeatReq, HeartbeatResp>(new());

        // 每次收到消息都重新计时
        await f.AdvanceAsync(timeout - TimeSpan.FromSeconds(1));
        await c.RequestAsync<HeartbeatReq, HeartbeatResp>(new());
        await f.AdvanceAsync(timeout - TimeSpan.FromSeconds(1));
        await c.RequestAsync<HeartbeatReq, HeartbeatResp>(new());
        Assert.False(c.IsClosed);

        await f.AdvanceAsync(timeout);
        Assert.True(await c.WaitClosedAsync());
    }

    [Fact]
    public async Task HeartbeatTimeout_ForLoggedInPlayer_RemovesSession()
    {
        await using var f = new TestServerFactory { RealHeartbeatAndRateLimit = true };
        var (c, login) = await f.LoginAsync("dev");
        await using var _ = c;
        var sessions = f.Get<DiceTycoon.Server.Gateway.SessionManager>();
        Assert.NotNull(sessions.Get(login.PlayerId));

        await f.AdvanceAsync(f.ServerSettings.HeartbeatTimeout);

        Assert.True(await c.WaitClosedAsync());
        await TestServerFactory.WaitUntilAsync(() => sessions.Get(login.PlayerId) == null, "会话移除");
    }

    [Fact]
    public async Task RequestsBeforeLogin_AreRejected()
    {
        await using var f = new TestServerFactory { RealHeartbeatAndRateLimit = true };
        await using var c = await f.ConnectAsync();

        var reqId = await c.SendAsync(new MatchStartReq { MapId = 1 });
        var err = await c.WaitAsync<ErrorPush>();

        Assert.Equal(ErrorCode.NotLoggedIn, err.Error);
        // 心跳不需要登录
        await c.RequestAsync<HeartbeatReq, HeartbeatResp>(new());
        Assert.True(reqId > 0);
    }

    [Fact]
    public async Task MoreThanMaxMessagesPerSecond_AreRateLimited()
    {
        await using var f = new TestServerFactory { RealHeartbeatAndRateLimit = true };
        await using var c = await f.ConnectAsync();
        Assert.Equal(5, f.ServerSettings.MaxMsgPerSec);
        Assert.Equal(TimeSpan.FromSeconds(30), f.ServerSettings.HeartbeatTimeout);

        // 虚拟时钟不走：6 条消息都在同一秒内
        for (var i = 0; i < 6; i++) await c.SendAsync(new HeartbeatReq { ClientTimeMs = i });
        for (var i = 0; i < 5; i++) await c.WaitAsync<HeartbeatResp>(r => r.ClientTimeMs == i);
        var err = await c.WaitAsync<ErrorPush>();
        Assert.Equal(ErrorCode.RateLimited, err.Error);
        await c.AssertNoneAsync<HeartbeatResp>();

        // 1 秒后恢复
        await f.AdvanceAsync(TimeSpan.FromSeconds(1));
        var resp = await c.RequestAsync<HeartbeatReq, HeartbeatResp>(new() { ClientTimeMs = 99 });
        Assert.Equal(99, resp.ClientTimeMs);
    }

    [Fact]
    public async Task MalformedFrame_ReturnsError_AndKeepsConnection()
    {
        await using var f = new TestServerFactory { RealHeartbeatAndRateLimit = true };
        await using var c = await f.ConnectAsync();

        await c.SendRawAsync(new byte[] { 0xC1, 0x00, 0x13 });
        var err = await c.WaitAsync<ErrorPush>();

        Assert.Equal(ErrorCode.Unknown, err.Error);
        await c.RequestAsync<HeartbeatReq, HeartbeatResp>(new());
    }
}
