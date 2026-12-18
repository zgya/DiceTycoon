using DiceTycoon.Config;
using DiceTycoon.Server;
using DiceTycoon.Server.Auth;
using DiceTycoon.Server.Data;
using DiceTycoon.Server.Game;
using DiceTycoon.Server.Gateway;
using DiceTycoon.Server.Matching;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;
using Microsoft.EntityFrameworkCore;
using Serilog;

// 权威服务器入口（Architecture.md §5）：/ws WebSocket + MessagePack Envelope
var builder = WebApplication.CreateBuilder(args);

// 配置在服务创建时才读取，集成测试的覆盖（WebApplicationFactory.UseSetting）才能生效
builder.Services.AddSerilog((sp, lc) =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    lc.ReadFrom.Configuration(config).Enrich.FromLogContext().WriteTo.Console();
    var logFile = config["Server:LogFile"];
    if (!string.IsNullOrEmpty(logFile)) lc.WriteTo.File(logFile, rollingInterval: RollingInterval.Day, retainedFileCountLimit: 14);
});

builder.Services.AddDbContextFactory<ServerDb>((sp, o) =>
    o.UseSqlite(sp.GetRequiredService<IConfiguration>().GetConnectionString("Db") ?? "Data Source=dicetycoon.db"));

builder.Services.AddSingleton(_ => ConfigLoader.LoadDefault());
// 参数默认来自配表；配置节 Server:Settings 可以覆盖（例如回归测试缩短补位等待：--Server:Settings:MatchFillTimeout=00:00:03）
builder.Services.AddSingleton(sp =>
{
    var settings = ServerSettings.FromTables(sp.GetRequiredService<Tables>());
    sp.GetRequiredService<IConfiguration>().GetSection("Server:Settings").Bind(settings);
    return settings;
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IAuthProvider, GuestAuthProvider>();
builder.Services.AddSingleton<IPlayerAgent>(sp => new DefaultAgent(sp.GetRequiredService<Tables>()));
builder.Services.AddSingleton<IGameRecordStore, EfGameRecordStore>();
builder.Services.AddSingleton<SessionManager>();
builder.Services.AddSingleton<GameRoomManager>();
builder.Services.AddSingleton<CharSelectService>();
builder.Services.AddSingleton<Matchmaker>();
builder.Services.AddSingleton<ConnectionHandler>();

var app = builder.Build();

// 建库（还没有迁移，表结构变化时删除数据库文件重建）
using (var db = app.Services.GetRequiredService<IDbContextFactory<ServerDb>>().CreateDbContext())
    db.Database.EnsureCreated();

// 热更新文件（docs/HotUpdate.md）：tools/publish-hotupdate.ps1 把 YooAsset 的产物传到这个目录，
// 客户端从 http://<服务器>/hotupdate/<平台>/DefaultPackage/ 下载。目录不存在时只是 404，不影响游戏服务。
var hotUpdateRoot = Path.GetFullPath(app.Configuration["Server:HotUpdateRoot"] ?? "hotupdate", app.Environment.ContentRootPath);
Directory.CreateDirectory(hotUpdateRoot);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(hotUpdateRoot),
    RequestPath = "/hotupdate",
    ServeUnknownFileTypes = true, // .bundle / .version / .hash / .bytes
    DefaultContentType = "application/octet-stream",
    OnPrepareResponse = c =>
    {
        // 版本文件每次都要拿最新的；其他文件名带哈希，可以长期缓存
        c.Context.Response.Headers.CacheControl = c.File.Name.EndsWith(".version", StringComparison.OrdinalIgnoreCase)
            ? "no-cache, no-store"
            : "public, max-age=31536000, immutable";
    },
});

app.UseWebSockets();

app.Map("/ws", async (HttpContext ctx, ConnectionHandler handler) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest)
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    await handler.HandleAsync(socket, ctx.RequestAborted);
});

// 调试接口（只在开发 / 测试环境打开）：对局结束后下载回放，BotClient 用它核对结果。
// 回放含随机种子，所以只提供已经结束并写入战绩的对局。
if (app.Configuration.GetValue<bool>("Server:EnableDebugApi"))
{
    app.MapGet("/debug/ping", () => "ok");
    app.MapGet("/debug/replay/{gameId}", async (string gameId, IDbContextFactory<ServerDb> dbFactory) =>
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var record = await db.GameRecords.AsNoTracking().FirstOrDefaultAsync(r => r.GameId == gameId);
        return record?.Replay == null ? Results.NotFound() : Results.Bytes(record.Replay, "application/x-msgpack");
    });
}

app.MapGet("/", (Tables tables, SessionManager sessions, GameRoomManager rooms) =>
    $"DiceTycoon Server - maps: {tables.TbMap.DataList.Count}, online: {sessions.OnlineCount}, rooms: {rooms.Rooms.Count}");

app.Run();

/// <summary>供 WebApplicationFactory 引用</summary>
public partial class Program;
