using System.Diagnostics;
using DiceTycoon.BotClient;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;

// BotClient：真实走 WebSocket 协议的机器人，用于联网回归测试和压测。见 BotOptions.PrintUsage
BotOptions options;
try
{
    options = BotOptions.Parse(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    BotOptions.PrintUsage();
    return 2;
}

var tables = ConfigLoader.LoadDefault();
var agent = new DefaultAgent(tables);
var stats = new BotStats();
using var http = new HttpClient { BaseAddress = options.HttpBase, Timeout = TimeSpan.FromSeconds(10) };
var verifier = options.Verify ? new ReplayVerifier(tables, http) : null;

Console.WriteLine($"BotClient → {options.Server}：{options.Count} 个机器人 × {options.Games} 局，断线率 {options.DisconnectRate:P0}，思考 {options.ThinkMs} ms，前缀 {options.Prefix}");
var sw = Stopwatch.StartNew();
var bots = Enumerable.Range(0, options.Count).Select(i => new Bot(i, options, tables, agent, stats, verifier)).ToList();
await Task.WhenAll(bots.Select(b => Task.Run(b.RunAsync)));
await Task.WhenAll(bots.SelectMany(b => b.Verifications));
sw.Stop();

// ==================== 检查 ====================
var failures = new List<string>();
var expectedGames = options.Count * options.Games;
var completed = stats.Results.Count + stats.EndedWhileOffline;
if (completed != expectedGames) failures.Add($"完成 {completed} 局（机器人视角），应为 {expectedGames}");

// 匹配分组：每个 matchId 的玩家不重复；真人数符合预期；每个机器人恰好参加 games 次匹配
foreach (var (matchId, players) in stats.Matches)
{
    if (players.Select(p => p.PlayerId).Distinct().Count() != players.Count) failures.Add($"{matchId} 有重复玩家");
    if (players.Count != 3) failures.Add($"{matchId} 人数 {players.Count}");
    var humans = players.Count(p => !p.IsAI);
    if (options.ExpectHumans > 0 && humans != options.ExpectHumans) failures.Add($"{matchId} 真人 {humans} 个，应为 {options.ExpectHumans}");
    if (players.Select(p => p.Seat).OrderBy(s => s).SequenceEqual(new[] { 0, 1, 2 }) == false) failures.Add($"{matchId} 座位不是 0..2");
}
var appearances = stats.Matches.Values.SelectMany(p => p).Where(p => !p.IsAI).GroupBy(p => p.PlayerId).ToList();
if (appearances.Count != options.Count) failures.Add($"参加匹配的机器人 {appearances.Count} 个，应为 {options.Count}");
foreach (var g in appearances.Where(g => g.Count() != options.Games)) failures.Add($"{g.Key} 参加了 {g.Count()} 次匹配，应为 {options.Games}");

if (options.Verify && stats.VerifySkipped == 0 && stats.Verified != completed) failures.Add($"核对通过 {stats.Verified} 局，应为 {completed}");

// ==================== 汇总 ====================
var games = stats.Results.GroupBy(r => r.GameId).Select(g => g.First()).ToList();
Console.WriteLine();
Console.WriteLine($"耗时 {sw.Elapsed.TotalSeconds:0.0}s；对局 {stats.Matches.Count} 局（{completed} 机器人局）；Intent {stats.Intents} 条");
if (games.Count > 0)
{
    Console.WriteLine($"平均 {games.Average(g => g.TotalRounds):0.0} 轮；结束原因：{string.Join("，", games.GroupBy(g => g.Reason).Select(g => $"{g.Key} {g.Count()}"))}");
    var byChar = stats.Results.GroupBy(r => r.CharacterId).OrderBy(g => g.Key)
        .Select(g => $"角色{g.Key} {g.Count(r => r.Rank == 1)}/{g.Count()}");
    Console.WriteLine($"机器人第一名（按角色）：{string.Join("，", byChar)}");
}
Console.WriteLine($"断线重连：补发 {stats.ReconnectDelta} 次，快照 {stats.ReconnectSnapshot} 次，离线期间结束 {stats.EndedWhileOffline} 局");
Console.WriteLine(options.Verify
    ? stats.VerifySkipped > 0 ? $"核对：跳过 {stats.VerifySkipped} 局（服务器未打开调试接口）" : $"核对：{stats.Verified}/{completed} 局与 Shared 重放逐条一致"
    : "核对：未开启");
Console.WriteLine($"异常 {stats.Anomalies.Count} 条，卡死 {stats.Stalls} 次");
foreach (var f in failures) Console.WriteLine("  × " + f);

var ok = failures.Count == 0 && stats.Anomalies.Count == 0;
Console.WriteLine(ok ? "结果：通过" : "结果：失败");
return ok ? 0 : 1;
