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
builder.Services.AddSingleton(sp => ServerSettings.FromTables(sp.GetRequiredService<Tables>()));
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

app.MapGet("/", (Tables tables, SessionManager sessions, GameRoomManager rooms) =>
    $"DiceTycoon Server - maps: {tables.TbMap.DataList.Count}, online: {sessions.OnlineCount}, rooms: {rooms.Rooms.Count}");

app.Run();

/// <summary>供 WebApplicationFactory 引用</summary>
public partial class Program;
