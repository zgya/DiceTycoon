using System.Diagnostics;
using System.Globalization;
using System.Text;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;

// Simulator：3 个 AI 直接调用 Shared 规则对打 N 局，统计数值平衡指标并导出 CSV。
// 用法：dotnet run --project Simulator -- --games 1000 --seed 1 [--out sim_out] [--data <配表目录>]
var opts = Options.Parse(args);
var tables = opts.DataDir != null ? ConfigLoader.LoadFromDirectory(opts.DataDir) : ConfigLoader.LoadDefault();
var agent = new DefaultAgent(tables);
var characters = tables.TbCharacter.DataList.Where(c => c.Enabled).Select(c => c.Id).ToArray();
var playerCount = tables.TbConstant.PlayerCount;

var stats = new Stats(tables);
var watch = Stopwatch.StartNew();
for (var i = 0; i < opts.Games; i++)
{
    var seed = opts.Seed * 1_000_003UL + (ulong)i;
    stats.Add(PlayGame(seed));
}
watch.Stop();

Directory.CreateDirectory(opts.OutDir);
stats.WriteCsv(opts.OutDir);
var summary = stats.Summary(opts, watch.Elapsed);
File.WriteAllText(Path.Combine(opts.OutDir, "summary.txt"), summary, new UTF8Encoding(false));
Console.WriteLine(summary);
Console.WriteLine($"CSV 已导出到 {Path.GetFullPath(opts.OutDir)}");
return 0;

GameRecord PlayGame(ulong seed)
{
    var rng = new SeededRandom(seed);
    var aiRng = new SeededRandom(seed ^ 0x9E3779B97F4A7C15UL);
    var engine = new GameEngine(tables, rng);

    // 随机选 3 个不同的角色、随机座位
    var pool = characters.ToList();
    var picks = new List<int>();
    for (var k = 0; k < playerCount; k++)
    {
        var idx = rng.Next(0, pool.Count);
        picks.Add(pool[idx]);
        pool.RemoveAt(idx);
    }

    var start = engine.Start(new GameSetup
    {
        GameId = $"sim-{seed}",
        MapId = opts.MapId,
        Seats = picks.Select((c, s) => new SeatSetup { PlayerId = $"ai{s}", Nickname = $"AI{s}", IsAI = true, CharacterId = c }).ToList(),
    });
    var state = start.State;
    var record = new GameRecord(seed, picks.ToArray());
    record.Observe(start.Events);

    for (var step = 0; state.Phase != Phase.GameOver; step++)
    {
        if (step > 100_000) throw new InvalidOperationException($"seed {seed}：对局没有结束");
        var pending = state.Pending!;
        var intent = agent.Decide(GameView.Create(state, pending.Seat), pending, aiRng);
        var r = engine.Apply(state, pending.Seat, intent);
        if (!r.IsOk) throw new InvalidOperationException($"seed {seed}：AI 产出了非法意图 {intent.GetType().Name} → {r.Error}");
        record.Observe(r.Events);
    }
    record.Finish(state, tables);
    return record;
}

sealed class Options
{
    public int Games = 1000;
    public ulong Seed = 1;
    public int MapId = 1;
    public string OutDir = "sim_out";
    public string? DataDir;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} 缺少参数");
            switch (args[i])
            {
                case "--games": o.Games = int.Parse(Next()); break;
                case "--seed": o.Seed = ulong.Parse(Next()); break;
                case "--map": o.MapId = int.Parse(Next()); break;
                case "--out": o.OutDir = Next(); break;
                case "--data": o.DataDir = Next(); break;
                default: throw new ArgumentException($"未知参数 {args[i]}");
            }
        }
        return o;
    }
}

/// <summary>一局的记录（从事件流中统计）</summary>
sealed class GameRecord
{
    public ulong Seed { get; }
    public int[] Characters { get; }
    public int Rounds { get; private set; }
    public GameOverReason Reason { get; private set; }
    public int[] Ranks { get; private set; } = Array.Empty<int>();
    public int[] FinalAssets { get; private set; } = Array.Empty<int>();
    public bool[] HadMonopoly { get; }
    public int[] SkillUsedRound { get; }
    public int Bankruptcies { get; private set; }
    public Dictionary<string, int> CardsDrawn { get; } = new();
    public Dictionary<string, int> CardsToHand { get; } = new();
    public Dictionary<string, int> CardsUsed { get; } = new();
    public int Purchases { get; private set; }
    public int Upgrades { get; private set; }
    private int _round;

    public GameRecord(ulong seed, int[] characters)
    {
        Seed = seed;
        Characters = characters;
        HadMonopoly = new bool[characters.Length];
        SkillUsedRound = Enumerable.Repeat(0, characters.Length).ToArray();
    }

    public void Observe(List<GameEvent> events)
    {
        foreach (var e in events)
        {
            switch (e)
            {
                case RoundStartedEvent r: _round = r.Round; break;
                case MonopolyChangedEvent m when m.Gained: HadMonopoly[m.Seat] = true; break;
                case SkillUsedEvent s: SkillUsedRound[s.Seat] = _round; break;
                case CardDrawnEvent d:
                    Inc(CardsDrawn, d.CardId);
                    if (d.ToHand) Inc(CardsToHand, d.CardId);
                    break;
                case CardUsedEvent u: Inc(CardsUsed, u.CardId); break;
                case PlayerBankruptEvent: Bankruptcies++; break;
                case PropertyBoughtEvent: Purchases++; break;
                case PropertyUpgradedEvent: Upgrades++; break;
            }
        }
    }

    public void Finish(GameState state, Tables tables)
    {
        Rounds = state.Round;
        Reason = state.EndReason!.Value;
        Ranks = state.Players.Select(p => p.Rank ?? 0).ToArray();
        FinalAssets = state.Rankings!.OrderBy(r => r.Seat).Select(r => r.TotalAssets).ToArray();
    }

    public int WinnerSeat => Array.IndexOf(Ranks, 1);

    private static void Inc(Dictionary<string, int> d, string key) => d[key] = d.TryGetValue(key, out var v) ? v + 1 : 1;
}

/// <summary>汇总统计与 CSV 导出</summary>
sealed class Stats
{
    private readonly Tables _tables;
    private readonly List<GameRecord> _games = new();

    public Stats(Tables tables)
    {
        _tables = tables;
    }

    public void Add(GameRecord g) => _games.Add(g);

    private static string F(double v) => v.ToString("0.000", CultureInfo.InvariantCulture);
    private static string P(double v) => (v * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private IEnumerable<(int character, int seat, GameRecord game)> Seats()
        => _games.SelectMany(g => g.Characters.Select((c, s) => (c, s, g)));

    public void WriteCsv(string dir)
    {
        var games = new StringBuilder("seed,rounds,reason,bankruptcies,winner_seat,winner_character,characters,ranks,final_assets,had_monopoly,purchases,upgrades\n");
        foreach (var g in _games)
        {
            games.Append(string.Join(",",
                g.Seed, g.Rounds, g.Reason, g.Bankruptcies, g.WinnerSeat, g.Characters[g.WinnerSeat],
                string.Join("|", g.Characters), string.Join("|", g.Ranks), string.Join("|", g.FinalAssets),
                string.Join("|", g.HadMonopoly.Select(b => b ? 1 : 0)), g.Purchases, g.Upgrades)).Append('\n');
        }
        File.WriteAllText(Path.Combine(dir, "games.csv"), games.ToString(), new UTF8Encoding(true));

        var chars = new StringBuilder("character_id,name,games,wins,win_rate,avg_rank,avg_final_assets,skill_use_rate,avg_skill_round\n");
        foreach (var row in CharacterRows())
            chars.Append(string.Join(",", row.Id, row.Name, row.Games, row.Wins, F(row.WinRate), F(row.AvgRank), F(row.AvgAssets), F(row.SkillUseRate), F(row.AvgSkillRound))).Append('\n');
        File.WriteAllText(Path.Combine(dir, "characters.csv"), chars.ToString(), new UTF8Encoding(true));

        var cards = new StringBuilder("card_id,name,use_mode,drawn,to_hand,used,use_rate\n");
        foreach (var row in CardRows())
            cards.Append(string.Join(",", row.Id, row.Name, row.Mode, row.Drawn, row.ToHand, row.Used, F(row.UseRate))).Append('\n');
        File.WriteAllText(Path.Combine(dir, "cards.csv"), cards.ToString(), new UTF8Encoding(true));

        // 垄断：统计“一局中凑齐过色组 / 没有凑齐过”的玩家胜率
        File.WriteAllText(Path.Combine(dir, "monopoly.csv"), MonopolyCsv(), new UTF8Encoding(true));
    }

    private string MonopolyCsv()
    {
        var all = Seats().ToList();
        var with = all.Where(x => x.game.HadMonopoly[x.seat]).ToList();
        var without = all.Where(x => !x.game.HadMonopoly[x.seat]).ToList();
        var sb = new StringBuilder("group,player_games,share,win_rate\n");
        sb.Append($"had_monopoly,{with.Count},{F(with.Count / (double)all.Count)},{F(WinRate(with))}\n");
        sb.Append($"no_monopoly,{without.Count},{F(without.Count / (double)all.Count)},{F(WinRate(without))}\n");
        return sb.ToString();
    }

    private static double WinRate(List<(int character, int seat, GameRecord game)> rows)
        => rows.Count == 0 ? 0 : rows.Count(x => x.game.Ranks[x.seat] == 1) / (double)rows.Count;

    private sealed record CharacterRow(int Id, string Name, int Games, int Wins, double WinRate, double AvgRank, double AvgAssets, double SkillUseRate, double AvgSkillRound);

    private List<CharacterRow> CharacterRows()
    {
        return _tables.TbCharacter.DataList.Where(c => c.Enabled).Select(c =>
        {
            var rows = Seats().Where(x => x.character == c.Id).ToList();
            var used = rows.Where(x => x.game.SkillUsedRound[x.seat] > 0).ToList();
            return new CharacterRow(
                c.Id, c.Name, rows.Count, rows.Count(x => x.game.Ranks[x.seat] == 1),
                rows.Count == 0 ? 0 : rows.Count(x => x.game.Ranks[x.seat] == 1) / (double)rows.Count,
                rows.Count == 0 ? 0 : rows.Average(x => x.game.Ranks[x.seat]),
                rows.Count == 0 ? 0 : rows.Average(x => x.game.FinalAssets[x.seat]),
                rows.Count == 0 ? 0 : used.Count / (double)rows.Count,
                used.Count == 0 ? 0 : used.Average(x => x.game.SkillUsedRound[x.seat]));
        }).ToList();
    }

    private sealed record CardRow(string Id, string Name, CardUseMode Mode, int Drawn, int ToHand, int Used, double UseRate);

    private List<CardRow> CardRows()
    {
        return _tables.TbCard.DataList.Select(c =>
        {
            var drawn = _games.Sum(g => g.CardsDrawn.GetValueOrDefault(c.Id));
            var toHand = _games.Sum(g => g.CardsToHand.GetValueOrDefault(c.Id));
            var used = _games.Sum(g => g.CardsUsed.GetValueOrDefault(c.Id));
            // 即时卡抽到即生效，使用率按 100% 计；手牌卡 = 使用次数 / 进入手牌次数
            var rate = c.UseMode == CardUseMode.Instant ? (drawn > 0 ? 1 : 0) : (toHand == 0 ? 0 : used / (double)toHand);
            return new CardRow(c.Id, c.Name, c.UseMode, drawn, toHand, used, rate);
        }).ToList();
    }

    public string Summary(Options opts, TimeSpan elapsed)
    {
        var sb = new StringBuilder();
        var n = _games.Count;
        sb.AppendLine($"===== 掷骰大亨 Simulator：{n} 局，种子 {opts.Seed}，耗时 {elapsed.TotalSeconds:F1} 秒 =====");
        var rounds = _games.Select(g => g.Rounds).OrderBy(x => x).ToList();
        sb.AppendLine($"平均轮数 {rounds.Average():F1}（中位数 {rounds[n / 2]}，最短 {rounds[0]}，最长 {rounds[^1]}）");
        var byBankrupt = _games.Count(g => g.Reason == GameOverReason.LastSurvivor);
        sb.AppendLine($"结束方式：只剩 1 人 {P(byBankrupt / (double)n)}，打满 {_tables.TbConstant.MaxRounds} 轮 {P(1 - byBankrupt / (double)n)}；平均每局破产 {_games.Average(g => g.Bankruptcies):F2} 人");
        sb.AppendLine($"平均每局购买 {_games.Average(g => g.Purchases):F1} 次、升级 {_games.Average(g => g.Upgrades):F1} 次");

        sb.AppendLine();
        sb.AppendLine("角色            对局   胜率    平均名次  平均总资产  主动技能使用率  平均使用轮");
        var chars = CharacterRows();
        foreach (var c in chars)
            sb.AppendLine($"{c.Id} {c.Name,-8}  {c.Games,6}  {P(c.WinRate),6}  {c.AvgRank,8:F2}  {c.AvgAssets,10:F0}  {P(c.SkillUseRate),12}  {c.AvgSkillRound,8:F1}");
        var spread = chars.Max(c => c.WinRate) - chars.Min(c => c.WinRate);
        sb.AppendLine($"角色胜率差 {P(spread)}（目标 < 8%）");

        sb.AppendLine();
        var all = Seats().ToList();
        var with = all.Where(x => x.game.HadMonopoly[x.seat]).ToList();
        var without = all.Where(x => !x.game.HadMonopoly[x.seat]).ToList();
        sb.AppendLine($"垄断率（一局中凑齐过至少一个色组的玩家）{P(with.Count / (double)all.Count)}；有垄断胜率 {P(WinRate(with))}，无垄断胜率 {P(WinRate(without))}");

        sb.AppendLine();
        sb.AppendLine("手牌卡   抽到  进手牌  使用  使用率");
        foreach (var c in CardRows().Where(c => c.Mode != CardUseMode.Instant))
            sb.AppendLine($"{c.Id} {c.Name,-6} {c.Drawn,6} {c.ToHand,6} {c.Used,6}  {P(c.UseRate)}");

        var avgRounds = rounds.Average();
        sb.AppendLine();
        sb.AppendLine($"目标检查：平均轮数 20–30 → {(avgRounds >= 20 && avgRounds <= 30 ? "✔" : "✘")}；角色胜率差 < 8% → {(spread < 0.08 ? "✔" : "✘")}");
        return sb.ToString();
    }
}
