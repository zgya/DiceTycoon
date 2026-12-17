using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using static DiceTycoon.Shared.Tests.Rules.TestGame;

namespace DiceTycoon.Shared.Tests.Rules;

/// <summary>机会/命运卡（GDD §8）、牌堆、手牌</summary>
public class CardTests
{
    /// <summary>0 号从 0 格掷 1+1 停在 2 号机会格</summary>
    private static StepResult DrawChance(TestGame g, string cardId, int seat = 0)
    {
        g.TopDeck(DeckType.Chance, cardId);
        return g.RollFrom(seat, 0, 1, 1);
    }

    /// <summary>0 号从 8 格掷 1+1 停在 10 号命运格</summary>
    private static StepResult DrawFate(TestGame g, string cardId, int seat = 0)
    {
        g.TopDeck(DeckType.Fate, cardId);
        return g.RollFrom(seat, 8, 1, 1);
    }

    [Fact]
    public void 抽到即时卡_展示并进入弃牌堆()
    {
        var g = Create();
        var r = DrawChance(g, "C03");
        var drawn = Single<CardDrawnEvent>(r);
        Assert.Equal("C03", drawn.CardId);
        Assert.False(drawn.ToHand);
        Assert.Equal(20800, g.P(0).Cash);
        Assert.Contains("C03", g.State.ChanceDeck.DiscardPile);
        Assert.DoesNotContain("C03", g.State.ChanceDeck.DrawPile);
    }

    [Theory]
    [InlineData("C04", 21500)]
    public void 刮刮乐_获得1500(string id, int cash)
    {
        var g = Create();
        DrawChance(g, id);
        Assert.Equal(cash, g.P(0).Cash);
    }

    [Fact]
    public void C01顺风车_前进3格并落地结算()
    {
        var g = Create();
        var r = DrawChance(g, "C01");
        Assert.Equal(5, g.P(0).Position);
        Assert.Equal(Phase.AwaitBuy, g.State.Phase);
        Assert.Equal(5, g.State.Turn.PendingBuyTile);
        Assert.Equal(2, All<PlayerMovedEvent>(r).Count);
    }

    [Fact]
    public void C02走错路口_后退3格_后退经过起点不领奖励()
    {
        var g = Create();
        var r = DrawChance(g, "C02");
        Assert.Equal(31, g.P(0).Position);
        Assert.Contains(r.Events, e => e is PlayerMovedEvent { Kind: MoveKind.Backward, To: 31 });
        Assert.Empty(All<PassedStartEvent>(r));
        Assert.Equal(20000, g.P(0).Cash);
        Assert.Equal(31, g.State.Turn.PendingBuyTile);
    }

    [Fact]
    public void C05共享单车_前进到最近的车站()
    {
        var g = Create();
        DrawChance(g, "C05");
        Assert.Equal(4, g.P(0).Position);
        Assert.Equal(4, g.State.Turn.PendingBuyTile);
    }

    [Fact]
    public void C10早鸟打卡_移动到起点并领奖励()
    {
        var g = Create();
        g.TopDeck(DeckType.Chance, "C10");
        var r = g.RollFrom(0, 16, 1, 1); // 18 号机会格
        Assert.Equal(0, g.P(0).Position);
        Assert.Single(All<PassedStartEvent>(r));
        Assert.Equal(22000, g.P(0).Cash);
    }

    [Fact]
    public void C06弹簧鞋_本回合掷3颗骰子_回合结束移除()
    {
        var g = Create();
        var id = g.GiveCard(0, "C06");
        var r = g.Ok(0, new UseCardIntent { CardInstanceId = id });
        Assert.Contains(r.Events, e => e is CardUsedEvent { CardId: "C06", Auto: false });
        var buff = Single<BuffAddedEvent>(r);
        Assert.Equal("dice_three", buff.BuffId);
        Assert.Equal(0, buff.TargetSeat);
        Assert.Equal(Phase.PreRoll, g.State.Phase);
        Assert.Empty(g.P(0).Hand);

        var r2 = g.Roll(0, 1, 1, 1);
        Assert.Equal(3, Single<DiceRolledEvent>(r2).Values.Length);
        Assert.Equal(3, g.P(0).Position);
        var r3 = g.Ok(0, new SkipBuyIntent());
        Assert.Contains(r3.Events, e => e is BuffRemovedEvent { BuffId: "dice_three" });
        Assert.Empty(g.State.Buffs);
    }

    [Fact]
    public void C07免租券_交租时自动使用()
    {
        var g = Create();
        g.GiveCard(0, "C07");
        g.Own(9, 1, 2);
        var r = g.RollFrom(0, 7, 1, 1);
        var waived = Single<RentWaivedEvent>(r);
        Assert.Equal(EffectSourceKind.Card, waived.SourceKind);
        Assert.Equal("C07", waived.SourceId);
        Assert.Contains(r.Events, e => e is CardUsedEvent { CardId: "C07", Auto: true });
        Assert.Empty(All<RentPaidEvent>(r));
        Assert.Equal(20000, g.P(0).Cash);
        Assert.Empty(g.P(0).Hand);
        Assert.Contains("C07", g.State.ChanceDeck.DiscardPile);
    }

    [Fact]
    public void C07免租券_租金已被别的效果免除时不消耗()
    {
        var g = Create();
        g.GiveCard(0, "C07");
        g.Own(9, 1);
        g.State.Buffs.Add(new DiceTycoon.Shared.Rules.BuffInstance { InstanceId = 99, BuffId = "rent_block_tile", TileIndex = 9, RemainingRounds = 2, SourceSeat = 2 });
        var r = g.RollFrom(0, 7, 1, 1);
        Assert.Equal("rent_block_tile", Single<RentWaivedEvent>(r).SourceId);
        Assert.Single(g.P(0).Hand);
    }

    [Fact]
    public void C08保释卡_被送往拘留所时自动使用()
    {
        var g = Create();
        g.GiveCard(0, "C08");
        var r = g.RollFrom(0, 20, 2, 2);
        Assert.Empty(All<SentToJailEvent>(r));
        Assert.Equal(24, g.P(0).Position);
        Assert.Equal(0, g.P(0).JailTurns);
        Assert.Empty(g.P(0).Hand);
    }

    [Fact]
    public void 手牌自动卡_不能主动使用()
    {
        var g = Create();
        var id = g.GiveCard(0, "C07");
        g.Rejected(0, new UseCardIntent { CardInstanceId = id }, ErrorCode.CardNotUsable);
        g.Rejected(0, new UseCardIntent { CardInstanceId = 12345 }, ErrorCode.CardNotUsable);
    }

    [Fact]
    public void C09装修队_免费升1级且不占本回合升级次数()
    {
        var g = Create();
        g.Own(9, 0);
        var id = g.GiveCard(0, "C09");
        var r = g.Ok(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 9 } });
        Assert.Equal(1, g.Prop(9).Level);
        Assert.Equal(0, Single<PropertyUpgradedEvent>(r).Cost);
        Assert.Equal(20000, g.P(0).Cash);

        g.RollFrom(0, 14, 1, 1);
        Assert.Equal(Phase.Manage, g.State.Phase);
        g.Ok(0, new UpgradeIntent { TileIndex = 9 });
        Assert.Equal(2, g.Prop(9).Level);
    }

    [Fact]
    public void C09装修队_目标校验()
    {
        var g = Create();
        g.Own(9, 0, 4);
        g.Own(4, 0);
        g.Own(11, 1);
        var id = g.GiveCard(0, "C09");
        g.Rejected(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 9 } }, ErrorCode.InvalidTarget); // 满级
        g.Rejected(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 4 } }, ErrorCode.InvalidTarget); // 车站
        g.Rejected(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 11 } }, ErrorCode.InvalidTarget); // 别人的
        g.Rejected(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 13 } }, ErrorCode.InvalidTarget); // 无主
        g.Rejected(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 2 } }, ErrorCode.InvalidTarget); // 不是地产
        g.Rejected(0, new UseCardIntent { CardInstanceId = id }, ErrorCode.InvalidTarget); // 没给目标
        Assert.Empty(g.Engine.GetCardTargets(g.State, 0, id));
    }

    [Fact]
    public void 可用手牌和目标候选_写在等待输入的选项里()
    {
        var g = Create();
        g.Own(9, 0);
        g.Own(11, 0, 4);
        var c09 = g.GiveCard(0, "C09");
        var c07 = g.GiveCard(0, "C07");
        var targets = g.Engine.GetCardTargets(g.State, 0, c09);
        Assert.Equal(9, Assert.Single(targets).TileIndex);

        var r = g.Ok(0, new UseCardIntent { CardInstanceId = c09, Args = targets[0] });
        var opts = Assert.IsType<AwaitingInputEvent>(r.Events[^1]).Options;
        Assert.Equal(Phase.PreRoll, g.State.Phase);
        Assert.DoesNotContain(c07, opts.UsableCardInstanceIds);
    }

    [Fact]
    public void 等待掷骰的选项_带上每张可用手牌和主动技能的合法目标()
    {
        // 测试配表的 3 号角色：精准投递，目标为点数 1–6
        var g = Create(3);
        g.Own(9, 0);
        g.Own(11, 0, 4);
        var c09 = g.GiveCard(0, "C09");
        var c07 = g.GiveCard(0, "C07");

        var opts = TurnFlow.BuildOptions(g.Engine.CreateContext(g.State), 0, Phase.PreRoll);

        // 装修队只能选没满级的自己的地产；免租券是自动卡，不在可用列表中
        var card = Assert.Single(opts.CardTargets);
        Assert.Equal(c09, card.InstanceId);
        Assert.Equal(9, Assert.Single(card.Targets).TileIndex);
        Assert.Equal(opts.UsableCardInstanceIds, opts.CardTargets.Select(c => c.InstanceId).ToList());
        Assert.DoesNotContain(c07, opts.UsableCardInstanceIds);

        Assert.True(opts.CanUseSkill);
        Assert.Equal(Enumerable.Range(1, 6), opts.SkillTargets.Select(t => t.Number!.Value));
        Assert.Equal(g.Engine.GetSkillTargets(g.State, 0).Count, opts.SkillTargets.Count);

        // 别的阶段没有目标
        var manage = TurnFlow.BuildOptions(g.Engine.CreateContext(g.State), 0, Phase.Manage);
        Assert.Empty(manage.CardTargets);
        Assert.Empty(manage.SkillTargets);
    }

    [Fact]
    public void 手牌上限3张_满了时新的手牌卡直接丢弃()
    {
        var g = Create();
        g.GiveCard(0, "C07");
        g.GiveCard(0, "C08");
        g.GiveCard(0, "F07");
        var r = DrawChance(g, "C06");
        Assert.False(Single<CardDrawnEvent>(r).ToHand);
        Assert.Contains(r.Events, e => e is CardDiscardedEvent { CardId: "C06", Reason: CardDiscardReason.HandFull });
        Assert.Equal(3, g.P(0).Hand.Count);
    }

    [Fact]
    public void 抽到手牌卡_进入手牌()
    {
        var g = Create();
        var r = DrawChance(g, "C09");
        Assert.True(Single<CardDrawnEvent>(r).ToHand);
        var added = Single<CardAddedToHandEvent>(r);
        Assert.Equal("C09", added.CardId);
        Assert.Equal(1, added.HandCount);
        Assert.Equal("C09", Assert.Single(g.P(0).Hand).CardId);
    }

    [Fact]
    public void 牌堆抽完_弃牌堆洗牌后继续抽()
    {
        var g = Create();
        var deck = g.State.ChanceDeck;
        deck.DrawPile.Clear();
        deck.DiscardPile.Add("C04");
        var r = g.RollFrom(0, 0, 1, 1);
        Assert.Equal(1, Single<DeckReshuffledEvent>(r).Count);
        Assert.Equal("C04", Single<CardDrawnEvent>(r).CardId);
        Assert.Equal(21500, g.P(0).Cash);
    }

    [Fact]
    public void F01生日惊喜_每位其他玩家给你300()
    {
        var g = Create();
        DrawFate(g, "F01");
        Assert.Equal(20600, g.P(0).Cash);
        Assert.Equal(19700, g.P(1).Cash);
        Assert.Equal(19700, g.P(2).Cash);
    }

    [Fact]
    public void F02请客吃火锅_你给每位其他玩家300()
    {
        var g = Create();
        DrawFate(g, "F02");
        Assert.Equal(19400, g.P(0).Cash);
        Assert.Equal(20300, g.P(1).Cash);
    }

    [Theory]
    [InlineData("F03", 19500)]
    [InlineData("F06", 21000)]
    public void F03牙医账单_F06旧外套里的钱(string id, int cash)
    {
        var g = Create();
        DrawFate(g, id);
        Assert.Equal(cash, g.P(0).Cash);
    }

    [Fact]
    public void F04屋顶漏水_每级建筑支付100()
    {
        var g = Create();
        g.Own(13, 0, 2);
        g.Own(21, 0, 1);
        DrawFate(g, "F04");
        Assert.Equal(19700, g.P(0).Cash);
    }

    [Fact]
    public void F05闯了红灯_前往拘留所()
    {
        var g = Create();
        DrawFate(g, "F05");
        Assert.Equal(8, g.P(0).Position);
        Assert.Equal(1, g.P(0).JailTurns);
    }

    [Fact]
    public void F07修路围挡_对手地产2轮内不收租()
    {
        var g = Create();
        g.Own(13, 1, 2);
        var id = g.GiveCard(0, "F07");
        g.Ok(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 13 } });
        var r = g.RollFrom(0, 11, 1, 1);
        Assert.Equal(13, g.P(0).Position);
        Assert.Equal("rent_block_tile", Single<RentWaivedEvent>(r).SourceId);
        Assert.Equal(20000, g.P(0).Cash);
    }

    [Fact]
    public void F07修路围挡_第2次轮开始时移除()
    {
        var g = Create();
        g.Own(13, 1);
        var id = g.GiveCard(0, "F07");
        g.Ok(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 13 } });
        g.PassTurn(0);
        g.PassTurn(1);
        g.PassTurn(2); // 第 2 轮开始：剩余 1
        Assert.Single(g.State.Buffs);
        g.PassTurn(0);
        g.PassTurn(1);
        var r = g.PassTurn(2); // 第 3 轮开始：移除
        Assert.Contains(r.Events, e => e is BuffRemovedEvent { BuffId: "rent_block_tile", TileIndex: 13 });
        Assert.Empty(g.State.Buffs);
    }

    [Fact]
    public void F07修路围挡_不能选自己的地产()
    {
        var g = Create();
        g.Own(13, 0);
        var id = g.GiveCard(0, "F07");
        g.Rejected(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 13 } }, ErrorCode.InvalidTarget);
    }

    [Fact]
    public void F08慈善义卖_现金最多的给最少的1000()
    {
        var g = Create();
        g.P(1).Cash = 30000;
        g.P(2).Cash = 5000;
        DrawFate(g, "F08");
        Assert.Equal(29000, g.P(1).Cash);
        Assert.Equal(6000, g.P(2).Cash);
        Assert.Equal(20000, g.P(0).Cash);
    }

    [Fact]
    public void F09涨租告示_自己的地产2轮内租金乘1点5()
    {
        var g = Create();
        g.Own(9, 0);
        var id = g.GiveCard(0, "F09");
        g.Ok(0, new UseCardIntent { CardInstanceId = id, Args = new TargetArgs { TileIndex = 9 } });
        g.PassTurn(0);
        var r = g.RollFrom(1, 7, 1, 1);
        Assert.Equal(300, Single<RentPaidEvent>(r).Amount);
        Assert.Equal(200, Single<RentPaidEvent>(r).BaseAmount);
    }

    [Fact]
    public void F10物业补贴_每块地产含车站获得100()
    {
        var g = Create();
        g.Own(13, 0);
        g.Own(21, 0);
        g.Own(4, 0);
        DrawFate(g, "F10");
        Assert.Equal(20300, g.P(0).Cash);
    }
}
