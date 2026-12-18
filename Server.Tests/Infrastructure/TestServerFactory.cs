using System.Diagnostics;
using DiceTycoon.Config;
using DiceTycoon.Server;
using DiceTycoon.Server.Data;
using DiceTycoon.Server.Game;
using DiceTycoon.Shared.Protocol;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace DiceTycoon.Server.Tests.Infrastructure;

/// <summary>
/// 集成测试服务器：真实的 Program + 虚拟时钟（FakeTimeProvider）+ 独立的临时 SQLite 文件。
/// 虚拟时钟只在测试调用 AdvanceAsync 时前进，定时器回调在 Advance 内同步触发。
/// </summary>
public sealed class TestServerFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"dicetycoon-test-{Guid.NewGuid():N}.db");

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    /// <summary>
    /// 使用配表中真实的心跳超时和限流。默认关闭：对局测试会把虚拟时钟推进很久、在同一虚拟秒内发很多消息，
    /// 真实值会让测试客户端被心跳断开或限流。网关测试打开它。
    /// </summary>
    public bool RealHeartbeatAndRateLimit { get; init; }

    /// <summary>调整服务器参数</summary>
    public Action<ServerSettings>? Settings { get; init; }

    /// <summary>额外替换服务</summary>
    public Action<IServiceCollection>? ExtraServices { get; init; }

    /// <summary>热更新文件目录（Server:HotUpdateRoot）；不设置时用服务器默认值</summary>
    public string? HotUpdateRoot { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Server:EnableDebugApi", "true");
        builder.UseSetting("ConnectionStrings:Db", $"Data Source={_dbPath}");
        if (HotUpdateRoot != null) builder.UseSetting("Server:HotUpdateRoot", HotUpdateRoot);
        // 排查问题时设置环境变量 DT_TEST_LOG=日志文件路径，输出 Debug 级别的服务器日志
        var logFile = Environment.GetEnvironmentVariable("DT_TEST_LOG");
        builder.UseSetting("Server:LogFile", logFile ?? "");
        builder.UseSetting("Serilog:MinimumLevel:Default", string.IsNullOrEmpty(logFile) ? "Warning" : "Debug");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton(sp =>
            {
                var s = ServerSettings.FromTables(sp.GetRequiredService<Tables>());
                if (!RealHeartbeatAndRateLimit)
                {
                    s.MaxMsgPerSec = 100_000;
                    s.HeartbeatTimeout = TimeSpan.FromDays(1); // 定时器上限约 49.7 天
                }
                Settings?.Invoke(s);
                return s;
            });
            ExtraServices?.Invoke(services);
        });
    }

    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();

    public ServerSettings ServerSettings => Get<ServerSettings>();

    public GameRoomManager Rooms => Get<GameRoomManager>();

    public long NowMs => Time.GetUtcNow().ToUnixTimeMilliseconds();

    public Task<TestClient> ConnectAsync() => TestClient.ConnectAsync(this);

    /// <summary>连接并登录</summary>
    public async Task<(TestClient Client, LoginResp Login)> LoginAsync(string deviceId, string? nickname = null)
    {
        var client = await ConnectAsync();
        var resp = await client.RequestAsync<LoginReq, LoginResp>(new() { DeviceId = deviceId, ClientVersion = "test", ProtocolVersion = ProtocolInfo.Version, Nickname = nickname ?? deviceId });
        Assert.Equal(ErrorCode.Ok, resp.Error);
        return (client, resp);
    }

    /// <summary>推进虚拟时钟，并等待所有房间处理完由此触发的命令</summary>
    public async Task AdvanceAsync(TimeSpan by)
    {
        Time.Advance(by);
        await WaitIdleAsync();
    }

    public Task AdvanceMsAsync(long ms) => AdvanceAsync(TimeSpan.FromMilliseconds(Math.Max(0, ms)));

    public async Task WaitIdleAsync()
    {
        var sw = Stopwatch.StartNew();
        while (!Rooms.AllIdle)
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("房间没有在 10 秒内处理完命令");
            await Task.Delay(1);
        }
    }

    /// <summary>等待条件成立（真实时间，用于等待异步的断线处理等）</summary>
    public static async Task WaitUntilAsync(Func<bool> condition, string what, int timeoutMs = 5000)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("等待超时：" + what);
            await Task.Delay(5);
        }
    }

    public ServerDb CreateDb() => Get<IDbContextFactory<ServerDb>>().CreateDbContext();

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }
}
