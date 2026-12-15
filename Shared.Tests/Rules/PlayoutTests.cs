using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.Effects;
using MessagePack;

namespace DiceTycoon.Shared.Tests.Rules;

/// <summary>整局对打：固定种子可复现、不变量、配表校验、脱敏</summary>
public class PlayoutTests
{
    /// <summary>简单的随机策略：只使用引擎公开的选项，用来驱动整局（正式 AI 在提示词④实现）</summary>
    private static List<GameEvent> PlayOut(ulong seed, int[] characters, out GameState state)
    {
        var engine = new GameEngine(TestGame.Tables, new SeededRandom(seed));
        var policy = new SeededRandom(seed ^ 0xABCDEFUL);
        var setup = new GameSetup
        {
            GameId = $"g{seed}",
            MapId = 1,
            Seats = characters.Select((c, i) => new SeatSetup { PlayerId = $"p{i}", Nickname = $"P{i}", CharacterId = c }).ToList(),
        };
        var start = engine.Start(setup);
        state = start.State;
        var log = new List<GameEvent>(start.Events);

        for (var step = 0; step < 20000 && state.Phase != Phase.GameOver; step++)
        {
            var pending = state.Pending!;
            var seat = pending.Seat;
            var opts = pending.Options;
            Intent intent;
            switch (pending.Phase)
            {
                case Phase.PreRoll:
                    intent = new RollDiceIntent();
                    if (opts.CanUseSkill && policy.Next(0, 4) == 0)
                    {
                        var t = engine.GetSkillTargets(state, seat);
                        var character = TestGame.Tables.TbCharacter.Get(state.Players[seat].CharacterId);
                        intent = new UseSkillIntent { SkillId = character.ActiveSkillId, Args = t[policy.Next(0, t.Count)] };
                    }
                    else if (opts.UsableCardInstanceIds.Count > 0 && policy.Next(0, 2) == 0)
                    {
                        var id = opts.UsableCardInstanceIds[0];
                        var t = engine.GetCardTargets(state, seat, id);
                        intent = new UseCardIntent { CardInstanceId = id, Args = t[policy.Next(0, t.Count)] };
                    }
                    break;
                case Phase.AwaitBuy:
                    intent = policy.Next(0, 10) < 8 ? new BuyPropertyIntent { TileIndex = opts.BuyTileIndex!.Value } : new SkipBuyIntent();
                    break;
                case Phase.Manage:
                    intent = policy.Next(0, 3) > 0 && opts.Upgrades.Count > 0
                        ? new UpgradeIntent { TileIndex = opts.Upgrades[policy.Next(0, opts.Upgrades.Count)].TileIndex }
                        : new EndTurnIntent();
                    break;
                default:
                    throw new InvalidOperationException($"不应等待阶段 {pending.Phase}");
            }

            var r = engine.Apply(state, seat, intent);
            Assert.True(r.Error == ErrorCode.Ok, $"seed={seed} step={step} {intent.GetType().Name} → {r.Error}");
            log.AddRange(r.Events);
            Assert.All(state.Players, p => Assert.True(p.Cash >= 0, $"seat {p.Seat} 现金为负：{p.Cash}"));
        }
        return log;
    }

    [Fact]
    public void 固定种子可复现_事件序列逐字节相同()
    {
        var a = PlayOut(42, new[] { 1, 2, 3 }, out _);
        var b = PlayOut(42, new[] { 1, 2, 3 }, out _);
        var bytesA = MessagePackSerializer.Serialize(a, ProtocolSerializer.Options);
        var bytesB = MessagePackSerializer.Serialize(b, ProtocolSerializer.Options);
        Assert.Equal(bytesA, bytesB);

        var c = PlayOut(43, new[] { 1, 2, 3 }, out _);
        Assert.NotEqual(bytesA, MessagePackSerializer.Serialize(c, ProtocolSerializer.Options));
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3 })]
    [InlineData(new[] { 2, 3, 4 })]
    [InlineData(new[] { 4, 1, 2 })]
    [InlineData(new[] { 3, 4, 1 })]
    public void 随机整局_都能正常结束且不变量成立(int[] characters)
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var log = PlayOut(seed, characters, out var state);
            Assert.Equal(Phase.GameOver, state.Phase);
            Assert.IsType<GameOverEvent>(log[^1]);
            for (var i = 0; i < log.Count; i++) Assert.Equal(i + 1, log[i].Seq);
            Assert.True(state.Round <= TestGame.Tables.TbConstant.MaxRounds);

            // 每块地产的主人都是存活玩家，等级在范围内
            foreach (var p in state.Properties)
            {
                if (p.OwnerSeat is int o) Assert.False(state.Players[o].Bankrupt);
                else Assert.Equal(0, p.Level);
                Assert.InRange(p.Level, 0, 4);
            }
            // 牌没有凭空出现或消失
            foreach (var deck in new[] { DeckType.Chance, DeckType.Fate })
            {
                var d = state.Deck(deck);
                var hands = state.Players.SelectMany(x => x.Hand).Count(h => TestGame.Tables.TbCard.Get(h.CardId).Deck == deck);
                Assert.Equal(10, d.DrawPile.Count + d.DiscardPile.Count + hands);
            }
            // 名次 1..3 各一个
            var over = (GameOverEvent)log[^1];
            Assert.Equal(new[] { 1, 2, 3 }, over.Rankings.Select(x => x.Rank).OrderBy(x => x));
        }
    }

    [Fact]
    public void 配表中的效果条件目标全部已注册()
    {
        EffectRegistry.Validate(TestGame.Tables);
        EffectRegistry.Validate(TestGame.LiveTables);
    }

    [Fact]
    public void 正式配表_AI对打整局都能正常结束()
    {
        var agent = new DiceTycoon.Shared.Rules.AI.DefaultAgent(TestGame.LiveTables);
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var engine = new GameEngine(TestGame.LiveTables, new SeededRandom(seed));
            var ai = new SeededRandom(seed + 100);
            var state = engine.Start(new GameSetup
            {
                GameId = "live", MapId = 1,
                Seats = new[] { 1, 2, 3 }.Select((c, i) => new SeatSetup { PlayerId = $"p{i}", Nickname = $"P{i}", CharacterId = (c + (int)seed) % 4 + 1 }).ToList(),
            }).State;
            for (var step = 0; step < 20000 && state.Phase != Phase.GameOver; step++)
            {
                var pending = state.Pending!;
                var intent = agent.Decide(DiceTycoon.Shared.Rules.AI.GameView.Create(state, pending.Seat), pending, ai);
                Assert.True(engine.Apply(state, pending.Seat, intent).IsOk);
            }
            Assert.Equal(Phase.GameOver, state.Phase);
        }
    }

    [Fact]
    public void 脱敏_手牌卡只对本人可见()
    {
        var g = TestGame.Create();
        g.TopDeck(DeckType.Chance, "C09");
        var r = g.RollFrom(0, 0, 1, 1);
        var drawn = r.Events.OfType<CardDrawnEvent>().Single();
        var added = r.Events.OfType<CardAddedToHandEvent>().Single();

        var forSelf = (CardDrawnEvent)Visibility.Redact(drawn, 0);
        var forOther = (CardDrawnEvent)Visibility.Redact(drawn, 1);
        Assert.Equal("C09", forSelf.CardId);
        Assert.Null(forOther.CardId);
        Assert.Equal(drawn.Seq, forOther.Seq);
        Assert.Equal("C09", drawn.CardId); // 原事件不被修改

        var addedOther = (CardAddedToHandEvent)Visibility.Redact(added, 2);
        Assert.Null(addedOther.CardId);
        Assert.Null(addedOther.InstanceId);
        Assert.Equal(1, addedOther.HandCount);
    }

    [Fact]
    public void 脱敏_等待输入的选项只对本人可见()
    {
        var g = TestGame.Create();
        var r = g.Roll(0, 3, 4);
        var wait = (AwaitingInputEvent)r.Events[^1];
        Assert.NotNull(((AwaitingInputEvent)Visibility.Redact(wait, 0)).Options);
        Assert.Null(((AwaitingInputEvent)Visibility.Redact(wait, 1)).Options);
    }

    [Fact]
    public void 快照_按观看者脱敏()
    {
        var g = TestGame.Create();
        g.GiveCard(0, "C07");
        g.Own(9, 1, 2);
        var self = Visibility.Snapshot(g.State, 0);
        var other = Visibility.Snapshot(g.State, 1);
        Assert.Equal("C07", Assert.Single(self.Players[0].Hand).CardId);
        Assert.Null(other.Players[0].Hand);
        Assert.Equal(1, other.Players[0].HandCount);
        Assert.NotNull(self.Pending.Options);
        Assert.Null(other.Pending.Options);
        Assert.Equal(g.State.LastSeq, other.Seq);
        var p9 = other.Properties.Single(p => p.TileIndex == 9);
        Assert.Equal(1, p9.OwnerSeat);
        Assert.Equal(2, p9.Level);
        // 快照可以序列化
        var bytes = MessagePackSerializer.Serialize(other, ProtocolSerializer.Options);
        Assert.NotEmpty(bytes);
    }
}
