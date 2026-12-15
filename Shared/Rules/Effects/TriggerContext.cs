using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Rules.Effects
{
    /// <summary>触发上下文（EffectSystem.md §2）：所有触发器共用，效果可以读取或修改它</summary>
    public sealed class TriggerContext
    {
        public TriggerType Trigger { get; set; }
        /// <summary>当前执行的规则的拥有者（由 EffectEngine 在执行每条规则前设置）</summary>
        public int Owner { get; set; }
        /// <summary>触发事件的主体（交租的人、移动的人……）</summary>
        public int Subject { get; set; }
        /// <summary>事件的另一方（例如收租人）</summary>
        public int? Other { get; set; }
        /// <summary>相关格子（落地格、交租的地产）</summary>
        public int? TileIndex { get; set; }
        /// <summary>可修改的数值（租金、价格、奖励、骰子数……），最后一步才取整</summary>
        public double Amount { get; set; }
        public bool Cancelled { get; set; }
        /// <summary>玩家在 UseCard / UseSkill 中提交的目标参数</summary>
        public TargetArgs Args { get; set; }
        /// <summary>当前执行的规则的来源</summary>
        public EffectSourceKind SourceKind { get; set; }
        public string SourceId { get; set; }
        /// <summary>取消动作的来源（用于 RentWaived 等事件）</summary>
        public EffectSourceKind CancelSourceKind { get; set; }
        public string CancelSourceId { get; set; }
        /// <summary>试算（例如显示购买价格）：只执行修正类效果，不产出事件，不消耗手牌</summary>
        public bool DryRun { get; set; }

        /// <summary>该触发器的动作能否被取消；已取消时不再执行后续规则</summary>
        public bool Cancellable =>
            Trigger == TriggerType.OnPassStart ||
            Trigger == TriggerType.OnBeforeCollectRent ||
            Trigger == TriggerType.OnBeforePayRent ||
            Trigger == TriggerType.OnBeforeSentToJail;

        /// <summary>效果来源对应的金钱变化原因</summary>
        public MoneyReason MoneyReason
        {
            get
            {
                switch (SourceKind)
                {
                    case EffectSourceKind.Card: return MoneyReason.Card;
                    case EffectSourceKind.Skill: return MoneyReason.Skill;
                    case EffectSourceKind.Tile: return MoneyReason.Tax;
                    default: return MoneyReason.Effect;
                }
            }
        }
    }

    /// <summary>目标解析结果</summary>
    public sealed class ResolvedTarget
    {
        public List<int> Seats { get; } = new List<int>();
        public int? TileIndex { get; set; }
        public int? Number { get; set; }
    }
}
