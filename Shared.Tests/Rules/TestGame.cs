using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;

namespace DiceTycoon.Shared.Tests.Rules;

/// <summary>按队列返回指定值的随机数，用来精确控制骰子点数；队列空时返回下限</summary>
public sealed class ScriptedRandom : IRandom
{
    private readonly Queue<int> _queue = new();

    public void Enqueue(params int[] values)
    {
        foreach (var v in values) _queue.Enqueue(v);
    }

    public int Pending => _queue.Count;

    public int Next(int minInclusive, int maxExclusive)
    {
        if (_queue.Count == 0) return minInclusive;
        var v = _queue.Dequeue();
        if (v < minInclusive || v >= maxExclusive)
            throw new InvalidOperationException($"脚本随机数 {v} 不在 [{minInclusive},{maxExclusive}) 内");
        return v;
    }
}

/// <summary>规则测试的辅助：创建对局、直接摆放状态、发送意图</summary>
public sealed class TestGame
{
    // 规则测试使用固定的测试配表（Tables/TestDatas → Shared.Tests/TestData），
    // 数值平衡调整（Tables/Datas）不会影响规则测试。测试中的数字都以测试配表为准。
    private static readonly Lazy<Tables> SharedTables = new(() =>
        ConfigLoader.LoadFromDirectory(Path.Combine(AppContext.BaseDirectory, "TestData")));
    public static Tables Tables => SharedTables.Value;

    /// <summary>正式配表（Shared/Data），只用于检查正式数据本身</summary>
    public static Tables LiveTables => LiveTablesLazy.Value;
    private static readonly Lazy<Tables> LiveTablesLazy = new(ConfigLoader.LoadDefault);

    public GameEngine Engine { get; }
    public GameState State { get; }
    public ScriptedRandom Rng { get; }

    private TestGame(GameEngine engine, GameState state, ScriptedRandom rng)
    {
        Engine = engine;
        State = state;
        Rng = rng;
    }

    /// <summary>角色 ID：0 = 无角色（没有被动和主动技能，方便测试基础规则）</summary>
    public static TestGame Create(int c0 = 0, int c1 = 0, int c2 = 0)
    {
        var rng = new ScriptedRandom();
        var engine = new GameEngine(Tables, rng);
        var setup = new GameSetup
        {
            GameId = "test",
            MapId = 1,
            Seats = new List<SeatSetup>
            {
                new() { PlayerId = "p0", Nickname = "P0", CharacterId = c0 },
                new() { PlayerId = "p1", Nickname = "P1", CharacterId = c1 },
                new() { PlayerId = "p2", Nickname = "P2", CharacterId = c2 },
            },
        };
        var result = engine.Start(setup);
        Assert.Equal(ErrorCode.Ok, result.Error);
        return new TestGame(engine, result.State, rng);
    }

    public PlayerState P(int seat) => State.Players[seat];
    public PropertyState Prop(int tile) => State.PropertyAt(tile)!;

    public StepResult Do(int seat, Intent intent) => Engine.Apply(State, seat, intent);

    public StepResult Ok(int seat, Intent intent)
    {
        var r = Engine.Apply(State, seat, intent);
        Assert.Equal(ErrorCode.Ok, r.Error);
        return r;
    }

    /// <summary>指定骰子点数后掷骰</summary>
    public StepResult Roll(int seat, params int[] dice)
    {
        Rng.Enqueue(dice);
        return Ok(seat, new RollDiceIntent());
    }

    /// <summary>从 from 格掷出 a+b</summary>
    public StepResult RollFrom(int seat, int from, int a, int b)
    {
        P(seat).Position = from;
        return Roll(seat, a, b);
    }

    /// <summary>让当前玩家停到休息区（16）并结束回合；要求该玩家没有可升级的地产</summary>
    public StepResult PassTurn(int seat)
    {
        Assert.Equal(seat, State.CurrentSeat);
        var r = RollFrom(seat, 14, 1, 1);
        if (State.Phase == Phase.Manage && State.CurrentSeat == seat)
        {
            var r2 = Ok(seat, new EndTurnIntent());
            r.Events.AddRange(r2.Events);
        }
        return r;
    }

    public void Own(int tile, int seat, int level = 0)
    {
        var p = Prop(tile);
        p.OwnerSeat = seat;
        p.Level = level;
    }

    public int GiveCard(int seat, string cardId)
    {
        var inst = new CardInstance { InstanceId = State.NextCardInstanceId++, CardId = cardId };
        P(seat).Hand.Add(inst);
        return inst.InstanceId;
    }

    /// <summary>把牌堆里的这张牌移到最上面（牌的总数不变）</summary>
    public void TopDeck(DeckType deck, string cardId)
    {
        var d = State.Deck(deck);
        if (!d.DrawPile.Remove(cardId)) d.DiscardPile.Remove(cardId);
        d.DrawPile.Insert(0, cardId);
    }

    public int TotalAssets(int seat) => Engine.GetTotalAssets(State, seat);

    /// <summary>断言非法意图：返回指定错误码，不产生事件，状态不变</summary>
    public void Rejected(int seat, Intent intent, ErrorCode expected)
    {
        var before = Fingerprint();
        var r = Engine.Apply(State, seat, intent);
        Assert.Equal(expected, r.Error);
        Assert.Empty(r.Events);
        Assert.Equal(before, Fingerprint());
    }

    /// <summary>状态指纹：用于断言“非法意图不改变状态”</summary>
    public string Fingerprint()
    {
        var parts = new List<string>
        {
            $"seq={State.LastSeq} r={State.Round} cur={State.CurrentSeat} ph={State.Phase} buy={State.Turn.PendingBuyTile} up={string.Join(",", State.Turn.UpgradedTiles)}",
        };
        foreach (var p in State.Players)
            parts.Add($"{p.Seat}:{p.Cash}/{p.Position}/{p.JailTurns}/{p.ActiveSkillUses}/{p.Bankrupt}/[{string.Join(",", p.Hand.Select(h => h.CardId))}]");
        foreach (var pr in State.Properties)
            parts.Add($"t{pr.TileIndex}:{pr.OwnerSeat}/{pr.Level}");
        foreach (var b in State.Buffs)
            parts.Add($"b{b.InstanceId}:{b.BuffId}/{b.TargetSeat}/{b.TileIndex}/{b.RemainingRounds}");
        parts.Add($"chance={string.Join(",", State.ChanceDeck.DrawPile)}|{string.Join(",", State.ChanceDeck.DiscardPile)}");
        parts.Add($"fate={string.Join(",", State.FateDeck.DrawPile)}|{string.Join(",", State.FateDeck.DiscardPile)}");
        return string.Join(";", parts);
    }

    public static T Single<T>(StepResult r) where T : GameEvent => Assert.Single(r.Events.OfType<T>());
    public static List<T> All<T>(StepResult r) where T : GameEvent => r.Events.OfType<T>().ToList();
}
