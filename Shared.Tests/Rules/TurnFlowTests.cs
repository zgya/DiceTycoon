using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using static DiceTycoon.Shared.Tests.Rules.TestGame;

namespace DiceTycoon.Shared.Tests.Rules;

/// <summary>开局、回合状态机、移动、起点奖励、购买、升级、拘留、轮数</summary>
public class TurnFlowTests
{
    [Fact]
    public void Start_初始化状态并等待1号座位掷骰()
    {
        var g = Create();
        Assert.Equal(1, g.State.Round);
        Assert.Equal(0, g.State.CurrentSeat);
        Assert.Equal(Phase.PreRoll, g.State.Phase);
        Assert.All(g.State.Players, p =>
        {
            Assert.Equal(20000, p.Cash);
            Assert.Equal(0, p.Position);
        });
        Assert.Equal(22, g.State.Properties.Count);
        Assert.Equal(10, g.State.ChanceDeck.DrawPile.Count);
        Assert.Equal(10, g.State.FateDeck.DrawPile.Count);
        Assert.Equal(0, g.State.Pending!.Seat);
        Assert.Equal(Phase.PreRoll, g.State.Pending.Phase);
    }

    [Fact]
    public void Start_事件序列和seq连续()
    {
        var rng = new ScriptedRandom();
        var engine = new DiceTycoon.Shared.Rules.GameEngine(Tables, rng);
        var r = engine.Start(new DiceTycoon.Shared.Rules.GameSetup
        {
            GameId = "g", MapId = 1,
            Seats = Enumerable.Range(0, 3).Select(i => new DiceTycoon.Shared.Rules.SeatSetup { PlayerId = $"p{i}", Nickname = $"P{i}" }).ToList(),
        });
        Assert.Equal(ErrorCode.Ok, r.Error);
        Assert.IsType<GameStartedEvent>(r.Events[0]);
        Assert.Contains(r.Events, e => e is RoundStartedEvent { Round: 1 });
        Assert.Contains(r.Events, e => e is TurnStartedEvent { Seat: 0 });
        Assert.IsType<AwaitingInputEvent>(r.Events[^1]);
        for (var i = 0; i < r.Events.Count; i++) Assert.Equal(i + 1, r.Events[i].Seq);
        Assert.Equal(r.Events.Count, r.State.LastSeq);
    }

    [Fact]
    public void 掷骰_逐格移动后停在无主地产进入购买阶段()
    {
        var g = Create();
        var r = g.Roll(0, 3, 4);
        var dice = Single<DiceRolledEvent>(r);
        Assert.Equal(new[] { 3, 4 }, dice.Values);
        Assert.Equal(7, dice.Total);
        var move = Single<PlayerMovedEvent>(r);
        Assert.Equal(new List<int> { 1, 2, 3, 4, 5, 6, 7 }, move.Path);
        Assert.Equal(MoveKind.Walk, move.Kind);
        Assert.Equal(7, g.P(0).Position);
        Assert.Equal(Phase.AwaitBuy, g.State.Phase);
        var wait = Assert.IsType<AwaitingInputEvent>(r.Events[^1]);
        Assert.Equal(7, wait.Options.BuyTileIndex);
        Assert.Equal(1600, wait.Options.BuyPrice);
    }

    [Fact]
    public void 购买后可以升级刚买的地产_没有可升级项时自动结束回合()
    {
        var g = Create();
        g.Roll(0, 3, 4);
        var r = g.Ok(0, new BuyPropertyIntent { TileIndex = 7 });
        Assert.Equal(0, g.Prop(7).OwnerSeat);
        Assert.Equal(18400, g.P(0).Cash);
        Assert.Equal(1600, Single<PropertyBoughtEvent>(r).Price);
        Assert.Equal(Phase.Manage, g.State.Phase);
        var opts = Assert.IsType<AwaitingInputEvent>(r.Events[^1]).Options.Upgrades;
        Assert.Equal(800, Assert.Single(opts).Cost);

        var r2 = g.Ok(0, new UpgradeIntent { TileIndex = 7 });
        Assert.Equal(1, g.Prop(7).Level);
        Assert.Equal(17600, g.P(0).Cash);
        Assert.Equal(800, Single<PropertyUpgradedEvent>(r2).Cost);
        Assert.Contains(r2.Events, e => e is TurnEndedEvent { Seat: 0 });
        Assert.Contains(r2.Events, e => e is TurnStartedEvent { Seat: 1 });
        Assert.Equal(1, g.State.CurrentSeat);
        Assert.Equal(Phase.PreRoll, g.State.Phase);
    }

    [Fact]
    public void 放弃购买_没有可升级地产时直接轮到下一位()
    {
        var g = Create();
        g.Roll(0, 3, 4);
        var r = g.Ok(0, new SkipBuyIntent());
        Assert.Null(g.Prop(7).OwnerSeat);
        Assert.Equal(20000, g.P(0).Cash);
        Assert.Equal(1, g.State.CurrentSeat);
        Assert.Equal(Phase.PreRoll, g.State.Phase);
    }

    [Fact]
    public void 买不起时不进入购买阶段()
    {
        var g = Create();
        g.P(0).Cash = 1000;
        g.Roll(0, 3, 4);
        Assert.Equal(1, g.State.CurrentSeat);
        Assert.Null(g.Prop(7).OwnerSeat);
    }

    [Fact]
    public void 非法意图_返回错误码且状态不变()
    {
        var g = Create();
        g.Rejected(1, new RollDiceIntent(), ErrorCode.NotYourTurn);
        g.Rejected(0, new BuyPropertyIntent { TileIndex = 7 }, ErrorCode.InvalidPhase);
        g.Rejected(0, new SkipBuyIntent(), ErrorCode.InvalidPhase);
        g.Rejected(0, new EndTurnIntent(), ErrorCode.InvalidPhase);
        g.Rejected(0, new UpgradeIntent { TileIndex = 1 }, ErrorCode.InvalidPhase);
        g.Rejected(0, null!, ErrorCode.InvalidIntent);
        g.Rejected(5, new RollDiceIntent(), ErrorCode.NotInGame);

        g.Roll(0, 3, 4);
        g.Rejected(0, new BuyPropertyIntent { TileIndex = 5 }, ErrorCode.WrongTile);
        g.Rejected(0, new RollDiceIntent(), ErrorCode.InvalidPhase);
        g.Rejected(0, new UseSkillIntent { SkillId = "momo_active" }, ErrorCode.InvalidPhase);
        g.Rejected(2, new SkipBuyIntent(), ErrorCode.NotYourTurn);
    }

    [Fact]
    public void 整理阶段_升级的各种校验()
    {
        var g = Create();
        g.Own(1, 0);
        g.Own(3, 0);
        g.Own(4, 0); // 车站
        g.Own(9, 0, 4); // 满级
        g.Own(5, 1);
        g.RollFrom(0, 14, 1, 1); // 停在休息区
        Assert.Equal(Phase.Manage, g.State.Phase);

        g.Ok(0, new UpgradeIntent { TileIndex = 1 });
        Assert.Equal(Phase.Manage, g.State.Phase);
        g.Rejected(0, new UpgradeIntent { TileIndex = 1 }, ErrorCode.AlreadyUpgradedThisTurn);
        g.Rejected(0, new UpgradeIntent { TileIndex = 5 }, ErrorCode.NotOwner);
        g.Rejected(0, new UpgradeIntent { TileIndex = 16 }, ErrorCode.NotOwner);
        g.Rejected(0, new UpgradeIntent { TileIndex = 4 }, ErrorCode.CannotUpgrade);
        g.Rejected(0, new UpgradeIntent { TileIndex = 9 }, ErrorCode.CannotUpgrade);
        g.P(0).Cash = 100;
        g.Rejected(0, new UpgradeIntent { TileIndex = 3 }, ErrorCode.NotEnoughCash);
        g.P(0).Cash = 20000;

        g.Ok(0, new EndTurnIntent());
        Assert.Equal(1, g.State.CurrentSeat);
    }

    [Fact]
    public void 经过起点获得奖励()
    {
        var g = Create();
        var r = g.RollFrom(0, 30, 1, 2);
        Assert.Equal(1, g.P(0).Position);
        Assert.Equal(2000, Single<PassedStartEvent>(r).Reward);
        Assert.Equal(22000, g.P(0).Cash);
    }

    [Fact]
    public void 正好停在起点也获得奖励()
    {
        var g = Create();
        var r = g.RollFrom(0, 28, 2, 2);
        Assert.Equal(0, g.P(0).Position);
        Assert.Single(All<PassedStartEvent>(r));
        Assert.Equal(22000, g.P(0).Cash);
    }

    [Fact]
    public void 一轮结束后轮数加一()
    {
        var g = Create();
        g.PassTurn(0);
        g.PassTurn(1);
        var r = g.PassTurn(2);
        Assert.Contains(r.Events, e => e is RoundStartedEvent { Round: 2 });
        Assert.Equal(2, g.State.Round);
        Assert.Equal(0, g.State.CurrentSeat);
    }

    [Fact]
    public void 警务亭_送往拘留所并跳过下一个回合()
    {
        var g = Create();
        var r = g.RollFrom(0, 20, 2, 2);
        Assert.Single(All<SentToJailEvent>(r));
        Assert.Equal(8, g.P(0).Position);
        Assert.Equal(1, g.P(0).JailTurns);
        Assert.Contains(r.Events, e => e is PlayerMovedEvent { Kind: MoveKind.Teleport, To: 8 });
        Assert.Equal(20000, g.P(0).Cash); // 不经过起点

        g.PassTurn(1);
        var r2 = g.PassTurn(2);
        Assert.Contains(r2.Events, e => e is TurnSkippedEvent { Seat: 0, Reason: TurnSkipReason.Jailed });
        Assert.Contains(r2.Events, e => e is ReleasedFromJailEvent { Seat: 0 });
        Assert.Equal(1, g.State.CurrentSeat);
        Assert.Equal(0, g.P(0).JailTurns);

        g.PassTurn(1);
        g.PassTurn(2);
        Assert.Equal(0, g.State.CurrentSeat);
        Assert.Equal(Phase.PreRoll, g.State.Phase);
    }

    [Fact]
    public void 拘留所格只是路过()
    {
        var g = Create();
        g.RollFrom(0, 5, 1, 2);
        Assert.Equal(8, g.P(0).Position);
        Assert.Equal(0, g.P(0).JailTurns);
        Assert.Equal(1, g.State.CurrentSeat);
    }

    [Fact]
    public void 破产玩家被跳过()
    {
        var g = Create();
        g.P(1).Bankrupt = true;
        g.P(1).Rank = 3;
        var r = g.PassTurn(0);
        Assert.Equal(2, g.State.CurrentSeat);
        g.PassTurn(2);
        Assert.Equal(0, g.State.CurrentSeat);
        Assert.Equal(2, g.State.Round);
    }

    [Fact]
    public void 取消托管_任何时候都可以发送()
    {
        var g = Create();
        g.P(2).Hosted = true;
        var r = g.Ok(2, new CancelHostingIntent());
        Assert.False(g.P(2).Hosted);
        Assert.Contains(r.Events, e => e is HostingChangedEvent { Seat: 2, Hosted: false, Reason: HostingReason.Manual });
        // 没有托管时发送：成功但不产生事件
        Assert.Empty(g.Ok(2, new CancelHostingIntent()).Events);
    }

    [Fact]
    public void 系统输入_托管和连接状态()
    {
        var g = Create();
        var r = g.Engine.ApplySystem(g.State, new DiceTycoon.Shared.Rules.SetHostingInput { Seat = 1, Hosted = true, Reason = HostingReason.Timeout });
        Assert.True(g.P(1).Hosted);
        Assert.Single(All<HostingChangedEvent>(r));
        var r2 = g.Engine.ApplySystem(g.State, new DiceTycoon.Shared.Rules.SetOnlineInput { Seat = 1, Online = false });
        Assert.False(g.P(1).Online);
        Assert.Single(All<ConnectionChangedEvent>(r2));
        Assert.Empty(g.Engine.ApplySystem(g.State, new DiceTycoon.Shared.Rules.SetOnlineInput { Seat = 1, Online = false }).Events);
    }
}
