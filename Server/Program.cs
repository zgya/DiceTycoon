using DiceTycoon.Shared.Rules;

// 权威服务器（Day 3 实现 /ws、登录、匹配、对局房间等）。目前只验证能启动并加载配表。
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var tables = ConfigLoader.LoadDefault();
app.MapGet("/", () => $"DiceTycoon Server - maps: {tables.TbMap.DataList.Count}");

app.Run();
