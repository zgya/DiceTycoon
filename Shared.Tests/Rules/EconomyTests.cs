using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using static DiceTycoon.Shared.Tests.Rules.TestGame;

namespace DiceTycoon.Shared.Tests.Rules;

/// <summary>租金（等级、垄断、车站）、税务、总资产、自动变卖、破产、胜负</summary>
public class EconomyTests
{
    // G3 糖果：9 棉花糖街、11 跳跳糖街，地价 2000，租金 [200,600,1200,2000,3000]，升级费 1000

    [Theory]
    [InlineData(0, 200)]
    [InlineData(1, 600)]
    [InlineData(2, 1200)]
    [InlineData(4, 3000)]
    public void 租金_按等级(int level, int rent)
    {
        var g = Create();
        g.Own(9, 1, level);
        var r = g.RollFrom(0, 7, 1, 1);
        var paid = Single<RentPaidEvent>(r);
        Assert.Equal(rent, paid.Amount);
        Assert.Equal(rent, paid.BaseAmount);
        Assert.Equal(20000 - rent, g.P(0).Cash);
        Assert.Equal(20000 + rent, g.P(1).Cash);
    }

    [Theory]
    [InlineData(0, 300)]
    [InlineData(3, 3000)]
    public void 租金_垄断色组乘1点5(int level, int rent)
    {
        var g = Create();
        g.Own(9, 1, level);
        g.Own(11, 1);
        g.RollFrom(0, 7, 1, 1);
        Assert.Equal(20000 - rent, g.P(0).Cash);
    }

    [Theory]
    [InlineData(1, 250)]
    [InlineData(2, 500)]
    [InlineData(3, 1000)]
    [InlineData(4, 2000)]
    public void 租金_车站按拥有数量(int count, int rent)
    {
        var g = Create();
        var stations = new[] { 4, 12, 20, 28 };
        for (var i = 0; i < count; i++) g.Own(stations[i], 1);
        g.RollFrom(0, 2, 1, 1);
        Assert.Equal(20000 - rent, g.P(0).Cash);
    }

    [Fact]
    public void 主人被拘留时仍然收租()
    {
        var g = Create();
        g.Own(9, 1);
        g.P(1).JailTurns = 1;
        g.RollFrom(0, 7, 1, 1);
        Assert.Equal(20200, g.P(1).Cash);
    }

    [Fact]
    public void 停在自己的地产不交租_进入整理阶段()
    {
        var g = Create();
        g.Own(9, 0);
        var r = g.RollFrom(0, 7, 1, 1);
        Assert.Empty(All<RentPaidEvent>(r));
        Assert.Equal(Phase.Manage, g.State.Phase);
    }

    [Fact]
    public void 所得税_支付1000()
    {
        var g = Create();
        var r = g.RollFrom(0, 4, 1, 1);
        Assert.Equal(19000, g.P(0).Cash);
        Assert.Contains(r.Events, e => e is MoneyChangedEvent { Seat: 0, Delta: -1000, Reason: MoneyReason.Tax });
    }

    [Theory]
    [InlineData(20000, false, 1000)]
    [InlineData(5000, false, 500)] // 5% = 250，按最少 500
    [InlineData(20000, true, 1200)] // 现金 20000 + 地产 2000 + 2 级建筑 2000
    public void 奢侈税_总资产的5percent且最少500(int cash, bool withProperty, int tax)
    {
        var g = Create();
        g.P(0).Cash = cash;
        if (withProperty) g.Own(9, 0, 2);
        g.RollFrom(0, 27, 1, 1);
        Assert.Equal(cash - tax, g.P(0).Cash);
    }

    [Fact]
    public void 总资产_现金加地价加建筑升级费()
    {
        var g = Create();
        g.Own(9, 0, 2); // 2000 + 2×1000
        g.Own(4, 0); // 车站 2000
        Assert.Equal(20000 + 4000 + 2000, g.TotalAssets(0));
    }

    [Fact]
    public void 自动变卖_先拆非垄断地产的建筑_退一半升级费()
    {
        var g = Create();
        g.P(0).Cash = 100;
        g.Own(5, 0, 1); // G2 非垄断，升级费 800 → 退 400
        g.Own(1, 0, 1); // G1 垄断，升级费 600 → 退 300
        g.Own(3, 0, 1);
        g.Own(9, 1, 1); // 租金 600
        var r = g.RollFrom(0, 7, 1, 1);

        Assert.Equal(500, Single<AutoSellStartedEvent>(r).Needed);
        Assert.Equal(new[] { 5, 1 }, All<PropertyDowngradedEvent>(r).Select(e => e.TileIndex));
        Assert.Equal(0, g.Prop(5).Level);
        Assert.Equal(0, g.Prop(1).Level);
        Assert.Equal(1, g.Prop(3).Level);
        Assert.Equal(0, g.Prop(5).OwnerSeat);
        Assert.Equal(100 + 400 + 300 - 600, g.P(0).Cash);
        Assert.False(g.P(0).Bankrupt);
    }

    [Fact]
    public void 自动变卖_卖地顺序_非垄断普通地产_车站_垄断地产()
    {
        var g = Create();
        g.P(0).Cash = 0;
        g.Own(9, 0); // G3 非垄断 → 退 1000
        g.Own(12, 0); // 车站 → 退 1000
        g.Own(1, 0); // G1 垄断 → 退 600
        g.Own(3, 0);
        var r = g.RollFrom(0, 4, 1, 1); // 所得税 1000
        Assert.Equal(new[] { 9 }, All<PropertyOwnerChangedEvent>(r).Select(e => e.TileIndex));
        Assert.Contains(r.Events, e => e is PropertyOwnerChangedEvent { TileIndex: 9, FromSeat: 0, ToSeat: null, Reason: OwnerChangeReason.Sold, Amount: 1000 });
        Assert.Null(g.Prop(9).OwnerSeat);
        Assert.Equal(0, g.Prop(12).OwnerSeat);
        Assert.Equal(0, g.P(0).Cash);
    }

    [Fact]
    public void 破产_变卖全部资产仍不够_现金交给债主_地产归还银行()
    {
        var g = Create();
        g.P(0).Cash = 0;
        g.Own(9, 0);
        g.Own(12, 0);
        g.Own(1, 0);
        g.Own(3, 0);
        g.Own(31, 1, 4); // 租金 6300
        g.Own(30, 2); // 让 1 号座位没有垄断，租金不 ×1.5
        g.GiveCard(0, "C06");
        var r = g.RollFrom(0, 29, 1, 1);

        Assert.Equal(new[] { 9, 12, 1, 3 }, All<PropertyOwnerChangedEvent>(r).Select(e => e.TileIndex));
        var bankrupt = Single<PlayerBankruptEvent>(r);
        Assert.Equal(0, bankrupt.Seat);
        Assert.Equal(1, bankrupt.CreditorSeat);
        Assert.Equal(3, bankrupt.Rank);
        Assert.True(g.P(0).Bankrupt);
        Assert.Equal(0, g.P(0).Cash);
        Assert.Equal(20000 + 3200, g.P(1).Cash);
        Assert.Empty(g.P(0).Hand);
        Assert.Contains("C06", g.State.ChanceDeck.DiscardPile);
        Assert.All(g.State.Properties.Where(p => p.TileIndex is 9 or 12 or 1 or 3), p => Assert.Null(p.OwnerSeat));
        Assert.Equal(1, g.State.CurrentSeat);
        Assert.Equal(Phase.PreRoll, g.State.Phase);
    }

    [Fact]
    public void 破产_欠银行时现金交给银行()
    {
        var g = Create();
        g.P(0).Cash = 300;
        var r = g.RollFrom(0, 4, 1, 1);
        var bankrupt = Single<PlayerBankruptEvent>(r);
        Assert.Null(bankrupt.CreditorSeat);
        Assert.Equal(20000, g.P(1).Cash);
        Assert.Equal(20000, g.P(2).Cash);
    }

    [Fact]
    public void 只剩一人时游戏结束_唯一存活者获胜()
    {
        var g = Create();
        g.P(2).Bankrupt = true;
        g.P(2).Rank = 3;
        g.P(2).BankruptRound = 1;
        g.P(0).Cash = 100;
        g.Own(9, 1, 2);
        var r = g.RollFrom(0, 7, 1, 1);

        var over = Single<GameOverEvent>(r);
        Assert.Equal(GameOverReason.LastSurvivor, over.Reason);
        Assert.Equal(new[] { 1, 0, 2 }, over.Rankings.Select(x => x.Seat));
        Assert.Equal(new[] { 1, 2, 3 }, over.Rankings.Select(x => x.Rank));
        Assert.Equal(Phase.GameOver, g.State.Phase);
        Assert.IsType<GameOverEvent>(r.Events[^1]);
        g.Rejected(1, new RollDiceIntent(), ErrorCode.InvalidPhase);
    }

    [Fact]
    public void 第30轮结束_按总资产排名_相同时比较现金()
    {
        var g = Create();
        g.State.Round = 30;
        g.P(0).Cash = 10000;
        g.P(1).Cash = 15000;
        g.Own(9, 0, 4); // 0 号：10000 + 2000 + 4000 = 16000
        g.P(2).Cash = 14000;
        g.Own(12, 2); // 2 号：14000 + 2000 = 16000，现金更多
        g.PassTurn(0);
        g.PassTurn(1);
        var r = g.PassTurn(2);

        var over = Single<GameOverEvent>(r);
        Assert.Equal(GameOverReason.MaxRounds, over.Reason);
        Assert.Equal(30, over.TotalRounds);
        Assert.Equal(new[] { 2, 0, 1 }, over.Rankings.Select(x => x.Seat));
        Assert.Equal(16000, over.Rankings[0].TotalAssets);
        Assert.Equal(Phase.GameOver, g.State.Phase);
    }
}
