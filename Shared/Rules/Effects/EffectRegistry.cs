using System;
using System.Collections.Generic;
using System.Text;
using DiceTycoon.Config;

namespace DiceTycoon.Shared.Rules.Effects
{
    /// <summary>
    /// Luban 多态 bean 类型 → 效果 / 条件 / 目标的实现。新增一种“积木”时在这里注册（EffectSystem.md §8）。
    /// </summary>
    public static class EffectRegistry
    {
        private static readonly Dictionary<Type, IEffect> Effects = new Dictionary<Type, IEffect>
        {
            { typeof(GainMoney), new GainMoneyEffect() },
            { typeof(PayBank), new PayBankEffect() },
            { typeof(PayPercentOfAssets), new PayPercentOfAssetsEffect() },
            { typeof(CollectFromEach), new CollectFromEachEffect() },
            { typeof(PayToEach), new PayToEachEffect() },
            { typeof(PayPerBuildingLevel), new PayPerBuildingLevelEffect() },
            { typeof(GainPerProperty), new GainPerPropertyEffect() },
            { typeof(TransferRichestToPoorest), new TransferRichestToPoorestEffect() },
            { typeof(MoveSteps), new MoveStepsEffect() },
            { typeof(MoveToNearest), new MoveToNearestEffect() },
            { typeof(MoveToTile), new MoveToTileEffect() },
            { typeof(SendToJail), new SendToJailEffect() },
            { typeof(SetDiceCount), new SetDiceCountEffect() },
            { typeof(SetFixedDice), new SetFixedDiceEffect() },
            { typeof(UpgradeProperty), new UpgradePropertyEffect() },
            { typeof(ForceBuy), new ForceBuyEffect() },
            { typeof(ModifyAmountPercent), new ModifyAmountPercentEffect() },
            { typeof(ModifyAmountFlat), new ModifyAmountFlatEffect() },
            { typeof(SetAmount), new SetAmountEffect() },
            { typeof(CancelAction), new CancelActionEffect() },
            { typeof(AddBuff), new AddBuffEffect() },
            { typeof(DrawCard), new DrawCardEffect() },
        };

        private static readonly Dictionary<Type, ICondition> Conditions = new Dictionary<Type, ICondition>
        {
            { typeof(TileTypeIs), new TileTypeIsCondition() },
            { typeof(TileOwnerIs), new TileOwnerIsCondition() },
            { typeof(CashAtLeast), new CashAtLeastCondition() },
            { typeof(HasMonopolyOnTile), new HasMonopolyOnTileCondition() },
            { typeof(IsSubjectSelf), new IsSubjectSelfCondition() },
            { typeof(RandomChance), new RandomChanceCondition() },
        };

        private static readonly Dictionary<Type, ITargetResolver> Targets = new Dictionary<Type, ITargetResolver>
        {
            { typeof(Self), new SelfTarget() },
            { typeof(Subject), new SubjectTarget() },
            { typeof(AllOpponents), new AllOpponentsTarget() },
            { typeof(ChosenOpponent), new ChosenOpponentTarget() },
            { typeof(ChosenOwnProperty), new ChosenPropertyTarget(own: true) },
            { typeof(ChosenOpponentProperty), new ChosenPropertyTarget(own: false) },
            { typeof(ContextTile), new ContextTileTarget() },
            { typeof(ChosenNumber), new ChosenNumberTarget() },
        };

        public static IEffect Effect(EffectDef def)
        {
            if (Effects.TryGetValue(def.GetType(), out var e)) return e;
            throw new InvalidOperationException($"效果类型 {def.GetType().Name} 没有注册");
        }

        public static ICondition Condition(ConditionDef def)
        {
            if (Conditions.TryGetValue(def.GetType(), out var c)) return c;
            throw new InvalidOperationException($"条件类型 {def.GetType().Name} 没有注册");
        }

        public static ITargetResolver Target(TargetSpec spec)
        {
            if (Targets.TryGetValue(spec.GetType(), out var t)) return t;
            throw new InvalidOperationException($"目标类型 {spec.GetType().Name} 没有注册");
        }

        /// <summary>扫描全部配表，发现未注册的效果、条件、目标类型时抛出异常（服务器启动时调用，也是单元测试）</summary>
        public static void Validate(Tables tables)
        {
            var errors = new StringBuilder();

            void CheckTarget(string where, TargetSpec spec)
            {
                if (spec == null) errors.AppendLine($"{where}：缺少目标");
                else if (!Targets.ContainsKey(spec.GetType())) errors.AppendLine($"{where}：目标 {spec.GetType().Name} 未注册");
            }

            void CheckRules(string where, List<EffectRule> rules)
            {
                foreach (var r in rules)
                {
                    CheckTarget(where, r.Target);
                    foreach (var e in r.Effects)
                        if (!Effects.ContainsKey(e.GetType())) errors.AppendLine($"{where}：效果 {e.GetType().Name} 未注册");
                    foreach (var c in r.Conditions)
                        if (!Conditions.ContainsKey(c.GetType())) errors.AppendLine($"{where}：条件 {c.GetType().Name} 未注册");
                }
            }

            foreach (var s in tables.TbSkill.DataList)
            {
                CheckTarget("技能 " + s.Id, s.Target);
                CheckRules("技能 " + s.Id, s.Rules);
            }
            foreach (var c in tables.TbCard.DataList)
            {
                CheckTarget("卡牌 " + c.Id, c.Target);
                CheckRules("卡牌 " + c.Id, c.Rules);
            }
            foreach (var b in tables.TbBuff.DataList) CheckRules("Buff " + b.Id, b.Rules);
            foreach (var t in tables.TbTile.DataList) CheckRules("格子 " + t.Id, t.LandRules);

            if (errors.Length > 0) throw new InvalidOperationException("配表校验失败：\n" + errors);
        }
    }
}
