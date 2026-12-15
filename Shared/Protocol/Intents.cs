using MessagePack;

// 客户端意图（Intent）。客户端只能提交意图和选择参数，结果全部由服务器计算。
// 见 docs/Architecture.md §3.3。UnionTag 编号只能追加，不能修改。
namespace DiceTycoon.Shared.Protocol
{
    [MessagePackObject]
    [UnionTag(typeof(RollDiceIntent), 0)]
    [UnionTag(typeof(BuyPropertyIntent), 1)]
    [UnionTag(typeof(SkipBuyIntent), 2)]
    [UnionTag(typeof(UpgradeIntent), 3)]
    [UnionTag(typeof(EndTurnIntent), 4)]
    [UnionTag(typeof(UseCardIntent), 5)]
    [UnionTag(typeof(UseSkillIntent), 6)]
    [UnionTag(typeof(CancelHostingIntent), 7)]
    public abstract class Intent
    {
    }

    /// <summary>选择目标的参数，按卡牌/技能的 TargetSpec 填写其中一项</summary>
    [MessagePackObject]
    public sealed class TargetArgs
    {
        [Key(0)] public int? PlayerSeat { get; set; }
        [Key(1)] public int? TileIndex { get; set; }
        [Key(2)] public int? Number { get; set; }
    }

    /// <summary>掷骰（PreRoll）</summary>
    [MessagePackObject]
    public sealed class RollDiceIntent : Intent
    {
    }

    /// <summary>购买当前停留的地产（AwaitBuy）；TileIndex 必须等于待购买格，防止误操作</summary>
    [MessagePackObject]
    public sealed class BuyPropertyIntent : Intent
    {
        [Key(0)] public int TileIndex { get; set; }
    }

    /// <summary>放弃购买（AwaitBuy）</summary>
    [MessagePackObject]
    public sealed class SkipBuyIntent : Intent
    {
    }

    /// <summary>升级自己的一块地产（Manage，可多次）</summary>
    [MessagePackObject]
    public sealed class UpgradeIntent : Intent
    {
        [Key(0)] public int TileIndex { get; set; }
    }

    /// <summary>结束回合（Manage）</summary>
    [MessagePackObject]
    public sealed class EndTurnIntent : Intent
    {
    }

    /// <summary>使用手牌·主动卡（PreRoll）</summary>
    [MessagePackObject]
    public sealed class UseCardIntent : Intent
    {
        [Key(0)] public int CardInstanceId { get; set; }
        [Key(1)] public TargetArgs Args { get; set; }
    }

    /// <summary>使用主动技能（PreRoll）</summary>
    [MessagePackObject]
    public sealed class UseSkillIntent : Intent
    {
        [Key(0)] public string SkillId { get; set; }
        [Key(1)] public TargetArgs Args { get; set; }
    }

    /// <summary>取消托管（任何时候）</summary>
    [MessagePackObject]
    public sealed class CancelHostingIntent : Intent
    {
    }
}
