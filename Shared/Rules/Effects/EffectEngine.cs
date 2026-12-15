using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Rules.Effects
{
    /// <summary>
    /// 效果引擎：收集有效规则 → 检查条件 → 解析目标 → 依次执行效果（EffectSystem.md §1、§7）。
    /// </summary>
    public static class EffectEngine
    {
        private sealed class RuleSource
        {
            public EffectSourceKind Kind;
            public string Id;
            public int Owner;
            public List<EffectRule> Rules;
        }

        /// <summary>
        /// 触发一个时机，按顺序收集并执行规则：
        /// 地块规则（仅 OnLand）→ 地产上的 Buff → 主体身上的 Buff → 主体的被动技能 → 主体的手牌·自动卡（只用最早获得的一张）。
        /// 可取消的触发器一旦被取消，就不再执行后续规则。
        /// </summary>
        public static void Raise(GameContext gc, TriggerContext ctx)
        {
            var s = gc.State;
            var sources = new List<RuleSource>();

            if (ctx.Trigger == TriggerType.OnLand && ctx.TileIndex.HasValue)
            {
                var tile = gc.Map.Tiles[ctx.TileIndex.Value];
                if (tile.LandRules.Count > 0)
                    sources.Add(new RuleSource { Kind = EffectSourceKind.Tile, Id = tile.Id.ToString(), Owner = ctx.Subject, Rules = tile.LandRules });
            }

            if (ctx.TileIndex.HasValue)
            {
                var prop = s.PropertyAt(ctx.TileIndex.Value);
                foreach (var b in s.Buffs)
                {
                    if (b.TileIndex != ctx.TileIndex) continue;
                    var owner = prop?.OwnerSeat ?? b.SourceSeat;
                    sources.Add(new RuleSource { Kind = EffectSourceKind.Buff, Id = b.BuffId, Owner = owner, Rules = gc.Tables.TbBuff.Get(b.BuffId).Rules });
                }
            }

            var subject = gc.Player(ctx.Subject);
            if (!subject.Bankrupt)
            {
                foreach (var b in s.Buffs)
                {
                    if (b.TargetSeat != ctx.Subject) continue;
                    sources.Add(new RuleSource { Kind = EffectSourceKind.Buff, Id = b.BuffId, Owner = ctx.Subject, Rules = gc.Tables.TbBuff.Get(b.BuffId).Rules });
                }

                var passive = PassiveSkill(gc, subject.CharacterId);
                if (passive != null)
                    sources.Add(new RuleSource { Kind = EffectSourceKind.Skill, Id = passive.Id, Owner = ctx.Subject, Rules = passive.Rules });
            }

            foreach (var src in sources)
            {
                if (ShouldStop(gc, ctx)) return;
                RunRules(gc, ctx, src.Kind, src.Id, src.Owner, src.Rules);
            }

            if (ctx.DryRun || subject.Bankrupt) return;
            foreach (var card in subject.Hand.ToArray())
            {
                if (ShouldStop(gc, ctx)) return;
                var def = gc.Tables.TbCard.Get(card.CardId);
                if (def.UseMode != CardUseMode.HandAuto) continue;
                if (!AnyRuleMatches(gc, ctx, ctx.Subject, def.Rules)) continue;

                // 自动使用：公开展示，然后执行，最后进入弃牌堆
                gc.Emit(new CardUsedEvent { Seat = ctx.Subject, CardId = card.CardId, InstanceId = card.InstanceId, Auto = true });
                RunRules(gc, ctx, EffectSourceKind.Card, card.CardId, ctx.Subject, def.Rules);
                gc.DiscardFromHand(ctx.Subject, card, CardDiscardReason.Used);
                return;
            }
        }

        /// <summary>直接执行一组规则（OnUse 主动使用、OnDraw 即时卡）</summary>
        public static void ExecuteRules(GameContext gc, TriggerContext ctx, EffectSourceKind kind, string id, int owner, List<EffectRule> rules)
        {
            RunRules(gc, ctx, kind, id, owner, rules);
        }

        public static SkillDef PassiveSkill(GameContext gc, int characterId)
        {
            var c = gc.Tables.TbCharacter.GetOrDefault(characterId);
            return c == null ? null : gc.Tables.TbSkill.GetOrDefault(c.PassiveSkillId);
        }

        private static bool ShouldStop(GameContext gc, TriggerContext ctx)
            => gc.IsOver || (ctx.Cancellable && ctx.Cancelled);

        private static bool AnyRuleMatches(GameContext gc, TriggerContext ctx, int owner, List<EffectRule> rules)
        {
            var saved = ctx.Owner;
            ctx.Owner = owner;
            try
            {
                foreach (var rule in rules)
                    if (rule.Trigger == ctx.Trigger && ConditionsPass(gc, ctx, rule)) return true;
                return false;
            }
            finally
            {
                ctx.Owner = saved;
            }
        }

        private static void RunRules(GameContext gc, TriggerContext ctx, EffectSourceKind kind, string id, int owner, List<EffectRule> rules)
        {
            foreach (var rule in rules)
            {
                if (ShouldStop(gc, ctx)) return;
                if (rule.Trigger != ctx.Trigger) continue;
                ctx.Owner = owner;
                ctx.SourceKind = kind;
                ctx.SourceId = id;
                if (!ConditionsPass(gc, ctx, rule)) continue;

                var target = EffectRegistry.Target(rule.Target).Resolve(gc, ctx, rule.Target);
                foreach (var def in rule.Effects)
                {
                    if (ShouldStop(gc, ctx)) return;
                    var effect = EffectRegistry.Effect(def);
                    if (ctx.DryRun && !effect.IsModifier) continue;
                    effect.Execute(gc, ctx, def, target);
                }
            }
        }

        private static bool ConditionsPass(GameContext gc, TriggerContext ctx, EffectRule rule)
        {
            foreach (var c in rule.Conditions)
                if (!EffectRegistry.Condition(c).Check(gc, ctx, c)) return false;
            return true;
        }

        /// <summary>
        /// 主动使用（卡牌/技能）前的完整校验：目标参数合法，并且每个 OnUse 效果的额外校验都通过。不修改状态。
        /// </summary>
        public static ErrorCode ValidateUse(GameContext gc, int owner, TargetSpec itemTarget, List<EffectRule> rules, TargetArgs args)
        {
            args = args ?? new TargetArgs();
            var err = EffectRegistry.Target(itemTarget).Validate(gc, owner, itemTarget, args);
            if (err != ErrorCode.Ok) return err;

            var ctx = new TriggerContext { Trigger = TriggerType.OnUse, Owner = owner, Subject = owner, Args = args, DryRun = true };
            foreach (var rule in rules)
            {
                if (rule.Trigger != TriggerType.OnUse) continue;
                err = EffectRegistry.Target(rule.Target).Validate(gc, owner, rule.Target, args);
                if (err != ErrorCode.Ok) return err;
                var target = EffectRegistry.Target(rule.Target).Resolve(gc, ctx, rule.Target);
                foreach (var def in rule.Effects)
                {
                    err = EffectRegistry.Effect(def).Validate(gc, ctx, def, target);
                    if (err != ErrorCode.Ok) return err;
                }
            }
            return ErrorCode.Ok;
        }

        /// <summary>所有能通过 ValidateUse 的目标参数</summary>
        public static List<TargetArgs> ValidTargets(GameContext gc, int owner, TargetSpec itemTarget, List<EffectRule> rules)
        {
            var list = new List<TargetArgs>();
            foreach (var args in EffectRegistry.Target(itemTarget).Candidates(gc, owner, itemTarget))
                if (ValidateUse(gc, owner, itemTarget, rules, args) == ErrorCode.Ok) list.Add(args);
            return list;
        }
    }

    /// <summary>手牌·主动卡的使用校验与候选目标</summary>
    public static class CardUse
    {
        public static CardDef Usable(GameContext gc, int seat, int instanceId, out CardInstance inst)
        {
            inst = gc.Player(seat).Hand.Find(c => c.InstanceId == instanceId);
            if (inst == null) return null;
            var def = gc.Tables.TbCard.GetOrDefault(inst.CardId);
            return def != null && def.UseMode == CardUseMode.HandActive ? def : null;
        }

        public static List<TargetArgs> Targets(GameContext gc, int seat, int instanceId)
        {
            var def = Usable(gc, seat, instanceId, out _);
            return def == null ? new List<TargetArgs>() : EffectEngine.ValidTargets(gc, seat, def.Target, def.Rules);
        }
    }

    /// <summary>主动技能的使用校验与候选目标</summary>
    public static class SkillUse
    {
        /// <summary>该座位角色的主动技能；没有角色时返回 null</summary>
        public static SkillDef ActiveSkill(GameContext gc, int seat)
        {
            var c = gc.Tables.TbCharacter.GetOrDefault(gc.Player(seat).CharacterId);
            if (c == null) return null;
            var skill = gc.Tables.TbSkill.GetOrDefault(c.ActiveSkillId);
            return skill != null && skill.Kind == SkillKind.Active ? skill : null;
        }

        public static bool HasUsesLeft(GameContext gc, int seat, SkillDef skill)
            => gc.Player(seat).ActiveSkillUses < skill.UsesPerGame;

        public static List<TargetArgs> Targets(GameContext gc, int seat)
        {
            var skill = ActiveSkill(gc, seat);
            if (skill == null || !HasUsesLeft(gc, seat, skill)) return new List<TargetArgs>();
            return EffectEngine.ValidTargets(gc, seat, skill.Target, skill.Rules);
        }
    }
}
