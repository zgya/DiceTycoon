using DiceTycoon.Server.Auth;
using DiceTycoon.Server.Tests.Infrastructure;
using DiceTycoon.Shared.Protocol;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DiceTycoon.Server.Tests;

/// <summary>② 游客登录、SQLite、顶号、IAuthProvider</summary>
public class LoginTests
{
    [Fact]
    public async Task SameDevice_GetsSamePlayerId_AndNewToken_StoredInSqlite()
    {
        await using var f = new TestServerFactory();

        var (c1, first) = await f.LoginAsync("device-a", "小明");
        await c1.DisposeAsync();
        var (c2, second) = await f.LoginAsync("device-a");
        await using var _ = c2;
        var (c3, other) = await f.LoginAsync("device-b");
        await using var __ = c3;

        Assert.StartsWith("p-", first.PlayerId);
        Assert.Equal(first.PlayerId, second.PlayerId);
        Assert.NotEqual(first.Token, second.Token);
        Assert.NotEqual(first.PlayerId, other.PlayerId);
        Assert.Equal("小明", first.Nickname);
        Assert.Null(first.ActiveGameId);
        Assert.Equal(f.NowMs, first.ServerTimeMs);

        await using var db = f.CreateDb();
        var account = await db.Players.SingleAsync(p => p.DeviceId == "device-a");
        Assert.Equal(first.PlayerId, account.PlayerId);
        Assert.Equal(second.Token, account.Token);
        Assert.Equal(2, await db.Players.CountAsync());
    }

    [Fact]
    public async Task DuplicateLogin_KicksOldConnection()
    {
        await using var f = new TestServerFactory();
        var (oldClient, _) = await f.LoginAsync("device-a");
        await using var o = oldClient;

        var (newClient, _) = await f.LoginAsync("device-a");
        await using var n = newClient;

        var kicked = await oldClient.WaitAsync<KickedPush>();
        Assert.Equal(KickReason.DuplicateLogin, kicked.Reason);
        Assert.True(await oldClient.WaitClosedAsync());
        // 新连接正常
        await newClient.RequestAsync<HeartbeatReq, HeartbeatResp>(new());
        Assert.False(newClient.IsClosed);
    }

    [Fact]
    public async Task EmptyDeviceId_IsRejected()
    {
        await using var f = new TestServerFactory();
        await using var c = await f.ConnectAsync();

        var resp = await c.RequestAsync<LoginReq, LoginResp>(new() { DeviceId = " ", ClientVersion = "test", ProtocolVersion = ProtocolInfo.Version });

        Assert.Equal(ErrorCode.TokenInvalid, resp.Error);
        var err = await c.RequestAsync<MatchStartReq, ErrorPush>(new() { MapId = 1 });
        Assert.Equal(ErrorCode.NotLoggedIn, err.Error);
    }

    [Theory]
    [InlineData(0)] // 旧客户端没有这个字段
    [InlineData(ProtocolInfo.Version + 1)]
    public async Task ProtocolVersionMismatch_IsRejected(int version)
    {
        await using var f = new TestServerFactory();
        await using var c = await f.ConnectAsync();

        var resp = await c.RequestAsync<LoginReq, LoginResp>(new() { DeviceId = "device-a", ClientVersion = "test", ProtocolVersion = version });

        Assert.Equal(ErrorCode.VersionMismatch, resp.Error);
        var err = await c.RequestAsync<MatchStartReq, ErrorPush>(new() { MapId = 1 });
        Assert.Equal(ErrorCode.NotLoggedIn, err.Error);
    }

    [Fact]
    public async Task AuthProvider_CanBeReplaced()
    {
        await using var f = new TestServerFactory
        {
            ExtraServices = s => s.AddSingleton<IAuthProvider>(new FixedAuthProvider()),
        };

        var (c, login) = await f.LoginAsync("anything");
        await using var _ = c;

        Assert.Equal("channel-42", login.PlayerId);
        Assert.Equal("渠道玩家", login.Nickname);
    }

    private sealed class FixedAuthProvider : IAuthProvider
    {
        public Task<AuthResult> AuthenticateAsync(LoginReq req, CancellationToken ct)
            => Task.FromResult(new AuthResult(ErrorCode.Ok, "channel-42", "token", "渠道玩家"));
    }
}
