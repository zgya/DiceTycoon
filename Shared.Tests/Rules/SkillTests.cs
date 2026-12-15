using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using static DiceTycoon.Shared.Tests.Rules.TestGame;

namespace DiceTycoon.Shared.Tests.Rules;

/// <summary>4 个角色的被动和主动技能（GDD §7）。角色 ID：1 麦麦、2 栗子、3 豆豆、4 墨墨</summary>
public class SkillTests
{
    private const int Maimai = 1, Lizi = 2, Doudou = 3, Momo = 4;

    // ---------- 麦麦 ----------

    [Fact]
    public void 麦麦被动_经过起点额外获得500()
    {
        var g = Create(Maimai);
        var r = g.RollFrom(0, 30, 1, 2);
        Assert.Equal(2500, Single<PassedStartEvent>(r).Reward);
        Assert.Equal(22500, g.P(0).Cash);
        Assert.Contains(r.Events, e => e is EffectAppliedEvent { SourceKind: EffectSourceKind.Skill, SourceId: "maimai_passive", Value: 500 });
    }

    [Fact]
    public void 麦麦主动_自己地产3轮内租金翻倍_只能用一次()
    {
        var g = Create(Maimai);
        g.Own(9, 0);
        var r = g.Ok(0, new UseSkillIntent { SkillId = "maimai_active", Args = new TargetArgs { TileIndex = 9 } });
        Assert.Contains(r.Events, e => e is SkillUsedEvent { Seat: 0, SkillId: "maimai_active" });
        Assert.Contains(r.Events, e => e is BuffAddedEvent { BuffId: "rent_double_tile", TileIndex: 9, Rounds: 3 });
        g.Rejected(0, new UseSkillIntent { SkillId = "maimai_active", Args = new TargetArgs { TileIndex = 9 } }, ErrorCode.SkillAlreadyUsed);

        g.PassTurn(0);
        var r2 = g.RollFrom(1, 7, 1, 1);
        Assert.Equal(400, Single<RentPaidEvent>(r2).Amount);
    }

    [Fact]
    public void 麦麦主动_不能选车站或别人的地产()
    {
        var g = Create(Maimai);
        g.Own(4, 0);
        g.Own(9, 1);
        g.Rejected(0, new UseSkillIntent { SkillId = "maimai_active", Args = new TargetArgs { TileIndex = 4 } }, ErrorCode.InvalidTarget);
        g.Rejected(0, new UseSkillIntent { SkillId = "maimai_active", Args = new TargetArgs { TileIndex = 9 } }, ErrorCode.InvalidTarget);
        Assert.Empty(g.Engine.GetSkillTargets(g.State, 0));
    }

    // ---------- 栗子 ----------

    [Fact]
    public void 栗子被动_购买无主地产价格减15percent()
    {
        var g = Create(Lizi);
        var r = g.Roll(0, 3, 4);
        Assert.Equal(1360, Assert.IsType<AwaitingInputEvent>(r.Events[^1]).Options.BuyPrice);
        var r2 = g.Ok(0, new BuyPropertyIntent { TileIndex = 7 });
        Assert.Equal(1360, Single<PropertyBoughtEvent>(r2).Price);
        Assert.Equal(18640, g.P(0).Cash);
        Assert.Contains(r2.Events, e => e is EffectAppliedEvent { SourceId: "lizi_passive", Value: -15 });
    }

    [Fact]
    public void 栗子主动_按总价值1点3倍强制收购对手地产()
    {
        var g = Create(Lizi);
        g.Own(9, 1, 1); // 总价值 2000 + 1000 = 3000 → 3900
        var r = g.Ok(0, new UseSkillIntent { SkillId = "lizi_active", Args = new TargetArgs { TileIndex = 9 } });
        Assert.Equal(0, g.Prop(9).OwnerSeat);
        Assert.Equal(1, g.Prop(9).Level);
        Assert.Equal(16100, g.P(0).Cash);
        Assert.Equal(23900, g.P(1).Cash);
        Assert.Contains(r.Events, e => e is PropertyOwnerChangedEvent { TileIndex: 9, FromSeat: 1, ToSeat: 0, Reason: OwnerChangeReason.ForceBuy, Amount: 3900 });
        Assert.Equal(Phase.PreRoll, g.State.Phase);
    }

    [Fact]
    public void 栗子主动_强制收购后凑齐色组()
    {
        var g = Create(Lizi);
        g.Own(9, 1);
        g.Own(11, 0);
        var r = g.Ok(0, new UseSkillIntent { SkillId = "lizi_active", Args = new TargetArgs { TileIndex = 9 } });
        Assert.Contains(r.Events, e => e is MonopolyChangedEvent { Seat: 0, ColorGroupId: 103, Gained: true });
    }

    [Fact]
    public void 栗子主动_目标和现金校验()
    {
        var g = Create(Lizi);
        g.Own(9, 1, 2); // 等级 > 1
        g.Own(4, 1); // 车站
        g.Own(11, 0); // 自己的
        g.Own(13, 2);
        g.Rejected(0, new UseSkillIntent { SkillId = "lizi_active", Args = new TargetArgs { TileIndex = 9 } }, ErrorCode.InvalidTarget);
        g.Rejected(0, new UseSkillIntent { SkillId = "lizi_active", Args = new TargetArgs { TileIndex = 4 } }, ErrorCode.InvalidTarget);
        g.Rejected(0, new UseSkillIntent { SkillId = "lizi_active", Args = new TargetArgs { TileIndex = 11 } }, ErrorCode.InvalidTarget);
        g.Rejected(0, new UseSkillIntent { SkillId = "lizi_active", Args = new TargetArgs { TileIndex = 15 } }, ErrorCode.InvalidTarget);
        g.P(0).Cash = 3000; // 13 号价值 2400 × 1.3 = 3120
        g.Rejected(0, new UseSkillIntent { SkillId = "lizi_active", Args = new TargetArgs { TileIndex = 13 } }, ErrorCode.NotEnoughCash);
        Assert.Empty(g.Engine.GetSkillTargets(g.State, 0));
    }

    // ---------- 豆豆 ----------

    [Fact]
    public void 豆豆被动_不会被拘留_保释卡不消耗()
    {
        var g = Create(Doudou);
        g.GiveCard(0, "C08");
        var r = g.RollFrom(0, 20, 2, 2);
        Assert.Empty(All<SentToJailEvent>(r));
        Assert.Equal(24, g.P(0).Position);
        Assert.Equal(0, g.P(0).JailTurns);
        Assert.Single(g.P(0).Hand);
        Assert.Contains(r.Events, e => e is EffectAppliedEvent { SourceId: "doudou_passive", EffectType: "CancelAction" });
    }

    [Fact]
    public void 豆豆被动_停在机会或命运格额外获得300()
    {
        var g = Create(Doudou);
        g.TopDeck(DiceTycoon.Config.DeckType.Chance, "C03");
        g.RollFrom(0, 0, 1, 1);
        Assert.Equal(20000 + 800 + 300, g.P(0).Cash);
    }

    [Fact]
    public void 豆豆主动_只掷1颗骰子且点数由自己指定()
    {
        var g = Create(Doudou);
        g.Ok(0, new UseSkillIntent { SkillId = "doudou_active", Args = new TargetArgs { Number = 5 } });
        var r = g.Ok(0, new RollDiceIntent());
        var dice = Single<DiceRolledEvent>(r);
        Assert.Equal(new[] { 5 }, dice.Values);
        Assert.True(dice.Fixed);
        Assert.Equal(5, g.P(0).Position);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void 豆豆主动_点数必须在1到6(int n)
    {
        var g = Create(Doudou);
        g.Rejected(0, new UseSkillIntent { SkillId = "doudou_active", Args = new TargetArgs { Number = n } }, ErrorCode.InvalidTarget);
        g.Rejected(0, new UseSkillIntent { SkillId = "doudou_active" }, ErrorCode.InvalidTarget);
    }

    // ---------- 墨墨 ----------

    [Fact]
    public void 墨墨被动_支付租金减20percent()
    {
        var g = Create(Momo);
        g.Own(9, 1);
        var r = g.RollFrom(0, 7, 1, 1);
        var rent = Single<RentPaidEvent>(r);
        Assert.Equal(200, rent.BaseAmount);
        Assert.Equal(160, rent.Amount);
    }

    [Fact]
    public void 墨墨主动_对手2轮内所有地产不能收租()
    {
        var g = Create(Momo);
        g.Own(9, 1);
        var r = g.Ok(0, new UseSkillIntent { SkillId = "momo_active", Args = new TargetArgs { PlayerSeat = 1 } });
        Assert.Contains(r.Events, e => e is BuffAddedEvent { BuffId: "rent_block_player", TargetSeat: 1, Rounds: 2 });
        var r2 = g.RollFrom(0, 7, 1, 1);
        Assert.Equal("rent_block_player", Single<RentWaivedEvent>(r2).SourceId);
        Assert.Equal(20000, g.P(0).Cash);
    }

    [Fact]
    public void 墨墨主动_不能选自己或已破产的玩家()
    {
        var g = Create(Momo);
        g.P(2).Bankrupt = true;
        g.Rejected(0, new UseSkillIntent { SkillId = "momo_active", Args = new TargetArgs { PlayerSeat = 0 } }, ErrorCode.InvalidTarget);
        g.Rejected(0, new UseSkillIntent { SkillId = "momo_active", Args = new TargetArgs { PlayerSeat = 2 } }, ErrorCode.InvalidTarget);
        g.Rejected(0, new UseSkillIntent { SkillId = "momo_active", Args = new TargetArgs { PlayerSeat = 9 } }, ErrorCode.InvalidTarget);
        Assert.Equal(1, Assert.Single(g.Engine.GetSkillTargets(g.State, 0)).PlayerSeat);
    }

    // ---------- 通用 ----------

    [Fact]
    public void 只能使用自己角色的主动技能()
    {
        var g = Create(Momo);
        g.Rejected(0, new UseSkillIntent { SkillId = "doudou_active", Args = new TargetArgs { Number = 3 } }, ErrorCode.InvalidIntent);
        g.Rejected(0, new UseSkillIntent { SkillId = "momo_passive" }, ErrorCode.InvalidIntent);
        var none = Create();
        none.Rejected(0, new UseSkillIntent { SkillId = "momo_active", Args = new TargetArgs { PlayerSeat = 1 } }, ErrorCode.InvalidIntent);
    }

    [Fact]
    public void 租金修正按顺序依次相乘_最后取整到10()
    {
        // 1 号麦麦给自己的 9 号地产租金 ×2；0 号墨墨付租 -20%：200 × 2 × 0.8 = 320
        var g = Create(Momo, Maimai);
        g.Own(9, 1);
        g.PassTurn(0);
        g.Ok(1, new UseSkillIntent { SkillId = "maimai_active", Args = new TargetArgs { TileIndex = 9 } });
        g.PassTurn(1);
        g.PassTurn(2);
        var r = g.RollFrom(0, 7, 1, 1);
        Assert.Equal(320, Single<RentPaidEvent>(r).Amount);

        // 栗子 2800 × 0.85 = 2380；3200 × 0.85 = 2720；1200 × 0.85 = 1020
        var l = Create(Lizi);
        var r2 = l.RollFrom(0, 15, 1, 1); // 17 木马街 2800
        Assert.Equal(2380, Assert.IsType<AwaitingInputEvent>(r2.Events[^1]).Options.BuyPrice);
    }
}
