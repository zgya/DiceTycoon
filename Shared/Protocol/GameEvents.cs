using System.Collections.Generic;
using DiceTycoon.Config;
using MessagePack;

// 游戏事件（GameEvent）：服务器执行规则后产出，带同一局内连续递增的 seq，按接收者脱敏后广播。
// 见 docs/Architecture.md §3.4、§4。座位用 Seat（0–2）表示。
// UnionTag 编号只能追加，不能修改；派生类的 Key 从 1 开始（Key 0 是基类的 Seq）。
namespace DiceTycoon.Shared.Protocol
{
    [MessagePackObject]
    [UnionTag(typeof(GameStartedEvent), 0)]
    [UnionTag(typeof(RoundStartedEvent), 1)]
    [UnionTag(typeof(TurnStartedEvent), 2)]
    [UnionTag(typeof(TurnSkippedEvent), 3)]
    [UnionTag(typeof(AwaitingInputEvent), 4)]
    [UnionTag(typeof(TurnEndedEvent), 5)]
    [UnionTag(typeof(GameOverEvent), 6)]
    [UnionTag(typeof(DiceRolledEvent), 7)]
    [UnionTag(typeof(PlayerMovedEvent), 8)]
    [UnionTag(typeof(PassedStartEvent), 9)]
    [UnionTag(typeof(SentToJailEvent), 10)]
    [UnionTag(typeof(ReleasedFromJailEvent), 11)]
    [UnionTag(typeof(MoneyChangedEvent), 12)]
    [UnionTag(typeof(RentPaidEvent), 13)]
    [UnionTag(typeof(RentWaivedEvent), 14)]
    [UnionTag(typeof(PropertyBoughtEvent), 15)]
    [UnionTag(typeof(PropertyUpgradedEvent), 16)]
    [UnionTag(typeof(PropertyDowngradedEvent), 17)]
    [UnionTag(typeof(PropertyOwnerChangedEvent), 18)]
    [UnionTag(typeof(MonopolyChangedEvent), 19)]
    [UnionTag(typeof(CardDrawnEvent), 20)]
    [UnionTag(typeof(CardAddedToHandEvent), 21)]
    [UnionTag(typeof(CardDiscardedEvent), 22)]
    [UnionTag(typeof(CardUsedEvent), 23)]
    [UnionTag(typeof(DeckReshuffledEvent), 24)]
    [UnionTag(typeof(SkillUsedEvent), 25)]
    [UnionTag(typeof(EffectAppliedEvent), 26)]
    [UnionTag(typeof(BuffAddedEvent), 27)]
    [UnionTag(typeof(BuffRemovedEvent), 28)]
    [UnionTag(typeof(AutoSellStartedEvent), 29)]
    [UnionTag(typeof(PlayerBankruptEvent), 30)]
    [UnionTag(typeof(HostingChangedEvent), 31)]
    [UnionTag(typeof(ConnectionChangedEvent), 32)]
    public abstract class GameEvent
    {
        /// <summary>同一局内从 1 开始连续递增；脱敏不改变 seq</summary>
        [Key(0)] public long Seq { get; set; }
    }

    // ==================== 对局流程 ====================

    [MessagePackObject]
    public sealed class GamePlayerInfo
    {
        [Key(0)] public int Seat { get; set; }
        [Key(1)] public string PlayerId { get; set; }
        [Key(2)] public string Nickname { get; set; }
        [Key(3)] public bool IsAI { get; set; }
        [Key(4)] public int CharacterId { get; set; }
    }

    [MessagePackObject]
    public sealed class GameStartedEvent : GameEvent
    {
        [Key(1)] public string GameId { get; set; }
        [Key(2)] public int MapId { get; set; }
        [Key(3)] public List<GamePlayerInfo> Players { get; set; }
        [Key(4)] public int InitialCash { get; set; }
        /// <summary>开局时机会牌堆的张数（牌堆顺序不下发）</summary>
        [Key(5)] public int ChanceDeckCount { get; set; }
        /// <summary>开局时命运牌堆的张数</summary>
        [Key(6)] public int FateDeckCount { get; set; }
    }

    [MessagePackObject]
    public sealed class RoundStartedEvent : GameEvent
    {
        [Key(1)] public int Round { get; set; }
    }

    [MessagePackObject]
    public sealed class TurnStartedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
    }

    [MessagePackObject]
    public sealed class TurnSkippedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public TurnSkipReason Reason { get; set; }
    }

    [MessagePackObject]
    public sealed class UpgradeOption
    {
        [Key(0)] public int TileIndex { get; set; }
        [Key(1)] public int Cost { get; set; }
    }

    /// <summary>等待输入时可选的操作（只发给本人，其他人收到 null）</summary>
    [MessagePackObject]
    public sealed class AwaitOptions
    {
        /// <summary>AwaitBuy：待购买格</summary>
        [Key(0)] public int? BuyTileIndex { get; set; }
        /// <summary>AwaitBuy：修正后的实际价格</summary>
        [Key(1)] public int? BuyPrice { get; set; }
        /// <summary>Manage：可升级的地产和费用</summary>
        [Key(2)] public List<UpgradeOption> Upgrades { get; set; }
        /// <summary>PreRoll：能否使用主动技能</summary>
        [Key(3)] public bool CanUseSkill { get; set; }
        /// <summary>PreRoll：可主动使用的手牌实例 ID</summary>
        [Key(4)] public List<int> UsableCardInstanceIds { get; set; }
        /// <summary>PreRoll：主动技能的合法目标（不需要选目标时是一个空的 TargetArgs）；客户端选择模式只高亮这些</summary>
        [Key(5)] public List<TargetArgs> SkillTargets { get; set; }
        /// <summary>PreRoll：每张可用手牌的合法目标，与 UsableCardInstanceIds 一一对应</summary>
        [Key(6)] public List<CardTargetOption> CardTargets { get; set; }
    }

    /// <summary>一张手牌的合法目标</summary>
    [MessagePackObject]
    public sealed class CardTargetOption
    {
        [Key(0)] public int InstanceId { get; set; }
        [Key(1)] public List<TargetArgs> Targets { get; set; }
    }

    [MessagePackObject]
    public sealed class AwaitingInputEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public Phase Phase { get; set; }
        /// <summary>截止时间（服务器时间，毫秒）；已包含动画预算，由服务器填写</summary>
        [Key(3)] public long DeadlineMs { get; set; }
        [Key(4)] public AwaitOptions Options { get; set; }
    }

    [MessagePackObject]
    public sealed class TurnEndedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
    }

    [MessagePackObject]
    public sealed class RankEntry
    {
        [Key(0)] public int Seat { get; set; }
        [Key(1)] public int Rank { get; set; }
        [Key(2)] public int TotalAssets { get; set; }
        [Key(3)] public int Cash { get; set; }
        /// <summary>破产所在轮数；未破产为 null</summary>
        [Key(4)] public int? BankruptRound { get; set; }
    }

    [MessagePackObject]
    public sealed class GameOverEvent : GameEvent
    {
        [Key(1)] public GameOverReason Reason { get; set; }
        [Key(2)] public List<RankEntry> Rankings { get; set; }
        [Key(3)] public int TotalRounds { get; set; }
    }

    // ==================== 移动 ====================

    [MessagePackObject]
    public sealed class DiceRolledEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public int[] Values { get; set; }
        [Key(3)] public int Total { get; set; }
        /// <summary>是否为指定点数（精准投递）</summary>
        [Key(4)] public bool Fixed { get; set; }
    }

    [MessagePackObject]
    public sealed class PlayerMovedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public int From { get; set; }
        /// <summary>经过的格子（不含起点 From，含终点 To）；传送时只有终点</summary>
        [Key(3)] public List<int> Path { get; set; }
        [Key(4)] public int To { get; set; }
        [Key(5)] public MoveKind Kind { get; set; }
    }

    [MessagePackObject]
    public sealed class PassedStartEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public int Reward { get; set; }
    }

    [MessagePackObject]
    public sealed class SentToJailEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        /// <summary>需要跳过的回合数</summary>
        [Key(2)] public int JailTurns { get; set; }
    }

    [MessagePackObject]
    public sealed class ReleasedFromJailEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
    }

    // ==================== 金钱 ====================

    [MessagePackObject]
    public sealed class MoneyChangedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public int Delta { get; set; }
        /// <summary>变化后的现金</summary>
        [Key(3)] public int Cash { get; set; }
        [Key(4)] public MoneyReason Reason { get; set; }
    }

    [MessagePackObject]
    public sealed class RentPaidEvent : GameEvent
    {
        [Key(1)] public int FromSeat { get; set; }
        [Key(2)] public int ToSeat { get; set; }
        [Key(3)] public int TileIndex { get; set; }
        /// <summary>修正前的租金</summary>
        [Key(4)] public int BaseAmount { get; set; }
        /// <summary>实际支付</summary>
        [Key(5)] public int Amount { get; set; }
    }

    [MessagePackObject]
    public sealed class RentWaivedEvent : GameEvent
    {
        [Key(1)] public int FromSeat { get; set; }
        [Key(2)] public int ToSeat { get; set; }
        [Key(3)] public int TileIndex { get; set; }
        [Key(4)] public EffectSourceKind SourceKind { get; set; }
        [Key(5)] public string SourceId { get; set; }
    }

    // ==================== 地产 ====================

    [MessagePackObject]
    public sealed class PropertyBoughtEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public int TileIndex { get; set; }
        [Key(3)] public int Price { get; set; }
    }

    [MessagePackObject]
    public sealed class PropertyUpgradedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public int TileIndex { get; set; }
        [Key(3)] public int Level { get; set; }
        /// <summary>花费；免费升级为 0</summary>
        [Key(4)] public int Cost { get; set; }
    }

    [MessagePackObject]
    public sealed class PropertyDowngradedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public int TileIndex { get; set; }
        [Key(3)] public int Level { get; set; }
        [Key(4)] public int Refund { get; set; }
    }

    [MessagePackObject]
    public sealed class PropertyOwnerChangedEvent : GameEvent
    {
        [Key(1)] public int TileIndex { get; set; }
        /// <summary>原主人；null 表示银行</summary>
        [Key(2)] public int? FromSeat { get; set; }
        /// <summary>新主人；null 表示归还银行</summary>
        [Key(3)] public int? ToSeat { get; set; }
        [Key(4)] public OwnerChangeReason Reason { get; set; }
        /// <summary>转让金额（强制收购价 / 卖地退款）</summary>
        [Key(5)] public int Amount { get; set; }
    }

    [MessagePackObject]
    public sealed class MonopolyChangedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public int ColorGroupId { get; set; }
        /// <summary>true = 凑齐；false = 失去</summary>
        [Key(3)] public bool Gained { get; set; }
    }

    // ==================== 卡牌 ====================

    [MessagePackObject]
    public sealed class CardDrawnEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public DeckType Deck { get; set; }
        /// <summary>手牌卡对其他人脱敏为 null</summary>
        [Key(3)] public string CardId { get; set; }
        /// <summary>是否进入手牌</summary>
        [Key(4)] public bool ToHand { get; set; }
    }

    [MessagePackObject]
    public sealed class CardAddedToHandEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        /// <summary>对其他人脱敏为 null</summary>
        [Key(2)] public int? InstanceId { get; set; }
        /// <summary>对其他人脱敏为 null</summary>
        [Key(3)] public string CardId { get; set; }
        [Key(4)] public int HandCount { get; set; }
    }

    [MessagePackObject]
    public sealed class CardDiscardedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public string CardId { get; set; }
        [Key(3)] public CardDiscardReason Reason { get; set; }
        [Key(4)] public int HandCount { get; set; }
    }

    [MessagePackObject]
    public sealed class CardUsedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public string CardId { get; set; }
        [Key(3)] public int InstanceId { get; set; }
        [Key(4)] public TargetArgs Args { get; set; }
        /// <summary>是否为自动触发（免租券、保释卡）</summary>
        [Key(5)] public bool Auto { get; set; }
    }

    [MessagePackObject]
    public sealed class DeckReshuffledEvent : GameEvent
    {
        [Key(1)] public DeckType Deck { get; set; }
        [Key(2)] public int Count { get; set; }
    }

    // ==================== 技能 / 效果 ====================

    [MessagePackObject]
    public sealed class SkillUsedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public string SkillId { get; set; }
        [Key(3)] public TargetArgs Args { get; set; }
    }

    /// <summary>通用效果事件：客户端据此飘字/显示图标</summary>
    [MessagePackObject]
    public sealed class EffectAppliedEvent : GameEvent
    {
        [Key(1)] public EffectSourceKind SourceKind { get; set; }
        [Key(2)] public string SourceId { get; set; }
        /// <summary>效果类型名，例如 ModifyAmountPercent</summary>
        [Key(3)] public string EffectType { get; set; }
        [Key(4)] public int? OwnerSeat { get; set; }
        [Key(5)] public List<int> TargetSeats { get; set; }
        [Key(6)] public int? TileIndex { get; set; }
        /// <summary>数值（修正量、金额等）</summary>
        [Key(7)] public int Value { get; set; }
        /// <summary>飘字文案 key</summary>
        [Key(8)] public string TextKey { get; set; }
    }

    [MessagePackObject]
    public sealed class BuffAddedEvent : GameEvent
    {
        [Key(1)] public int BuffInstanceId { get; set; }
        [Key(2)] public string BuffId { get; set; }
        [Key(3)] public int? TargetSeat { get; set; }
        [Key(4)] public int? TileIndex { get; set; }
        /// <summary>持续轮数；0 = 本回合</summary>
        [Key(5)] public int Rounds { get; set; }
    }

    [MessagePackObject]
    public sealed class BuffRemovedEvent : GameEvent
    {
        [Key(1)] public int BuffInstanceId { get; set; }
        [Key(2)] public string BuffId { get; set; }
        [Key(3)] public int? TargetSeat { get; set; }
        [Key(4)] public int? TileIndex { get; set; }
    }

    // ==================== 破产 ====================

    [MessagePackObject]
    public sealed class AutoSellStartedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        /// <summary>还差多少钱</summary>
        [Key(2)] public int Needed { get; set; }
    }

    [MessagePackObject]
    public sealed class PlayerBankruptEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        /// <summary>债主；null 表示银行</summary>
        [Key(2)] public int? CreditorSeat { get; set; }
        [Key(3)] public int Rank { get; set; }
    }

    // ==================== 状态 ====================

    [MessagePackObject]
    public sealed class HostingChangedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public bool Hosted { get; set; }
        [Key(3)] public HostingReason Reason { get; set; }
    }

    [MessagePackObject]
    public sealed class ConnectionChangedEvent : GameEvent
    {
        [Key(1)] public int Seat { get; set; }
        [Key(2)] public bool Online { get; set; }
    }
}
