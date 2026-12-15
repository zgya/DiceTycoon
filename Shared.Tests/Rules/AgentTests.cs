using System.Diagnostics;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;
using static DiceTycoon.Shared.Tests.Rules.TestGame;

namespace DiceTycoon.Shared.Tests.Rules;

/// <summary>DefaultAgent：模糊测试（只产出合法意图）、确定性、典型决策</summary>
public class AgentTests
{
    private static readonly DefaultAgent Agent = new(TestGame.Tables);

    private static Intent Decide(TestGame g, int seat, IRandom? rng = null)
        => Agent.Decide(GameView.Create(g.State, seat), g.State.Pending!, rng ?? new SeededRandom(1));

    /// <summary>在掷骰前阶段随机打乱状态：地产主人/等级、现金、位置、轮数、手牌（保持状态合法）</summary>
    private static void Perturb(GameState s, IRandom r)
    {
        var alive = s.Players.Where(p => !p.Bankrupt).Select(p => p.Seat).ToList();
        foreach (var prop in s.Properties)
        {
            if (r.Next(0, 100) >= 40) continue;
            var def = TestGame.Tables.TbProperty.Get(prop.PropertyId);
            if (r.Next(0, 3) == 0)
            {
                prop.OwnerSeat = null;
                prop.Level = 0;
            }
            else
            {
                prop.OwnerSeat = alive[r.Next(0, alive.Count)];
                prop.Level = def.Kind == PropertyKind.Station ? 0 : r.Next(0, 5);
            }
        }
        foreach (var seat in alive)
            if (r.Next(0, 2) == 0) s.Players[seat].Cash = r.Next(0, 4001) * 10;
        var cur = s.Players[s.CurrentSeat];
        cur.Position = r.Next(0, 32);
        if (r.Next(0, 5) == 0) s.Round = r.Next(1, TestGame.Tables.TbConstant.MaxRounds + 1);
        if (r.Next(0, 3) == 0 && cur.Hand.Count < TestGame.Tables.TbConstant.HandLimit)
        {
            var deck = s.Deck(r.Next(0, 2) == 0 ? DeckType.Chance : DeckType.Fate);
            var hand = deck.DrawPile.Where(id => TestGame.Tables.TbCard.Get(id).UseMode != CardUseMode.Instant).ToList();
            if (hand.Count > 0)
            {
                var id = hand[r.Next(0, hand.Count)];
                deck.DrawPile.Remove(id);
                cur.Hand.Add(new CardInstance { InstanceId = s.NextCardInstanceId++, CardId = id });
            }
        }
    }

    [Fact]
    public void 模糊测试_1万个随机状态下AI只产出合法意图()
    {
        var decisions = 0;
        var watch = Stopwatch.StartNew();
        for (ulong seed = 1; decisions < 10000; seed++)
        {
            var rng = new SeededRandom(seed);
            var engine = new GameEngine(TestGame.Tables, new SeededRandom(seed * 7919));
            var chars = new[] { 1, 2, 3, 4 }.OrderBy(_ => rng.Next(0, 1000)).Take(3).ToArray();
            var state = engine.Start(new GameSetup
            {
                GameId = "fuzz", MapId = 1,
                Seats = chars.Select((c, i) => new SeatSetup { PlayerId = $"p{i}", Nickname = $"P{i}", CharacterId = c, IsAI = true }).ToList(),
            }).State;

            for (var step = 0; step < 3000 && state.Phase != Phase.GameOver; step++)
            {
                var pending = state.Pending!;
                if (pending.Phase == Phase.PreRoll && rng.Next(0, 3) == 0) Perturb(state, rng);
                var intent = Agent.Decide(GameView.Create(state, pending.Seat), pending, rng);
                var r = engine.Apply(state, pending.Seat, intent);
                Assert.True(r.IsOk, $"seed={seed} step={step} phase={pending.Phase} {Describe(intent)} → {r.Error}");
                decisions++;
            }
        }
        watch.Stop();
        // 毫秒级：平均每次决策（含引擎执行和视图生成）远低于 1 ms
        Assert.True(watch.Elapsed.TotalMilliseconds / decisions < 1.0, $"平均 {watch.Elapsed.TotalMilliseconds / decisions:F3} ms");
    }

    private static string Describe(Intent i) => i switch
    {
        BuyPropertyIntent b => $"Buy({b.TileIndex})",
        UpgradeIntent u => $"Upgrade({u.TileIndex})",
        UseCardIntent c => $"UseCard({c.CardInstanceId}, seat={c.Args?.PlayerSeat} tile={c.Args?.TileIndex} n={c.Args?.Number})",
        UseSkillIntent s => $"UseSkill({s.SkillId}, seat={s.Args?.PlayerSeat} tile={s.Args?.TileIndex} n={s.Args?.Number})",
        _ => i.GetType().Name,
    };

    [Fact]
    public void 同样的输入得到同样的决策_且不修改状态()
    {
        var g = Create(1, 2, 3);
        g.Own(9, 0);
        g.GiveCard(0, "C06");
        var before = g.Fingerprint();
        var a = Decide(g, 0, new SeededRandom(5));
        var b = Decide(g, 0, new SeededRandom(5));
        Assert.Equal(Describe(a), Describe(b));
        Assert.Equal(before, g.Fingerprint());
    }

    [Fact]
    public void 购买_钱充足时买下无主地产()
    {
        var g = Create();
        g.Roll(0, 3, 4);
        Assert.IsType<BuyPropertyIntent>(Decide(g, 0));
    }

    [Fact]
    public void 购买_买完低于安全现金线时不买()
    {
        var g = Create();
        g.P(0).Cash = 2500; // 买 1600 后剩 900 < 2000
        g.Roll(0, 3, 4);
        Assert.IsType<SkipBuyIntent>(Decide(g, 0));
    }

    [Fact]
    public void 购买_能凑齐色组时放宽现金线()
    {
        var g = Create();
        g.Own(5, 0);
        g.P(0).Cash = 2700; // 买 1600 后剩 1100 ≥ 1000
        g.Roll(0, 3, 4);
        Assert.IsType<BuyPropertyIntent>(Decide(g, 0));
    }

    [Fact]
    public void 整理阶段_优先升级垄断色组()
    {
        var g = Create();
        g.Own(1, 0);
        g.Own(3, 0); // G1 垄断
        g.Own(31, 0); // 单块 G8，租金增量更大但不垄断
        g.RollFrom(0, 14, 1, 1);
        var up = Assert.IsType<UpgradeIntent>(Decide(g, 0));
        Assert.True(up.TileIndex is 1 or 3);
    }

    [Fact]
    public void 整理阶段_钱只够安全线时结束回合()
    {
        var g = Create();
        g.Own(1, 0);
        g.RollFrom(0, 14, 1, 1);
        g.P(0).Cash = 2400;
        Assert.IsType<EndTurnIntent>(Decide(g, 0));
    }

    [Fact]
    public void 掷骰前_装修队总是用在最好的地产上()
    {
        var g = Create();
        g.Own(1, 0);
        g.Own(3, 0);
        g.Own(31, 0, 4);
        var id = g.GiveCard(0, "C09");
        var use = Assert.IsType<UseCardIntent>(Decide(g, 0));
        Assert.Equal(id, use.CardInstanceId);
        Assert.True(use.Args.TileIndex is 1 or 3);
    }

    [Fact]
    public void 掷骰前_没有可用的卡和技能时掷骰()
    {
        var g = Create(4);
        Assert.IsType<RollDiceIntent>(Decide(g, 0)); // 第 1 轮不用主动技能
    }

    [Fact]
    public void 掷骰前_对手有高租金地产时墨墨封锁他()
    {
        var g = Create(4);
        g.State.Round = 6;
        g.Own(31, 2, 3); // 租金 4200
        g.Own(9, 1);
        var use = Assert.IsType<UseSkillIntent>(Decide(g, 0));
        Assert.Equal("momo_active", use.SkillId);
        Assert.Equal(2, use.Args.PlayerSeat);
    }

    [Fact]
    public void 掷骰前_栗子用强制收购凑齐色组()
    {
        var g = Create(2);
        g.State.Round = 6;
        g.Own(9, 0);
        g.Own(11, 1);
        var use = Assert.IsType<UseSkillIntent>(Decide(g, 0));
        Assert.Equal(11, use.Args.TileIndex);
    }

    [Fact]
    public void 掷骰前_豆豆在能直接买到凑齐色组的地产时指定点数()
    {
        var g = Create(3);
        g.State.Round = 6;
        g.Own(9, 0);
        g.P(0).Position = 6; // 6 + 5 = 11 跳跳糖街
        var use = Assert.IsType<UseSkillIntent>(Decide(g, 0));
        Assert.Equal(5, use.Args.Number);
    }
}
