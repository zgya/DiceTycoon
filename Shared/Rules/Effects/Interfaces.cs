using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Rules.Effects
{
    /// <summary>效果：每种 EffectDef（配表多态 bean）对应一个实现，在 EffectRegistry 中注册</summary>
    public interface IEffect
    {
        /// <summary>修正类效果（只改 TriggerContext 的数值/取消标记）；试算时只执行这一类</summary>
        bool IsModifier { get; }

        /// <summary>主动使用前的额外校验（例如现金是否够），不能修改状态</summary>
        ErrorCode Validate(GameContext gc, TriggerContext ctx, EffectDef def, ResolvedTarget target);

        void Execute(GameContext gc, TriggerContext ctx, EffectDef def, ResolvedTarget target);
    }

    /// <summary>效果基类：把 EffectDef 转成具体类型</summary>
    public abstract class Effect<T> : IEffect where T : EffectDef
    {
        public virtual bool IsModifier => false;

        public ErrorCode Validate(GameContext gc, TriggerContext ctx, EffectDef def, ResolvedTarget target)
            => Check(gc, ctx, (T)def, target);

        public void Execute(GameContext gc, TriggerContext ctx, EffectDef def, ResolvedTarget target)
            => Run(gc, ctx, (T)def, target);

        protected virtual ErrorCode Check(GameContext gc, TriggerContext ctx, T def, ResolvedTarget target) => ErrorCode.Ok;

        protected abstract void Run(GameContext gc, TriggerContext ctx, T def, ResolvedTarget target);
    }

    /// <summary>条件</summary>
    public interface ICondition
    {
        bool Check(GameContext gc, TriggerContext ctx, ConditionDef def);
    }

    public abstract class Condition<T> : ICondition where T : ConditionDef
    {
        public bool Check(GameContext gc, TriggerContext ctx, ConditionDef def) => Test(gc, ctx, (T)def);

        protected abstract bool Test(GameContext gc, TriggerContext ctx, T def);
    }

    /// <summary>目标：解析、校验玩家提交的 TargetArgs、枚举候选（供 UI 和 AI 使用）</summary>
    public interface ITargetResolver
    {
        /// <summary>校验玩家提交的参数；不需要选择的目标总是返回 Ok</summary>
        ErrorCode Validate(GameContext gc, int owner, TargetSpec spec, TargetArgs args);

        ResolvedTarget Resolve(GameContext gc, TriggerContext ctx, TargetSpec spec);

        /// <summary>所有合法的参数；不需要选择时返回一个空的 TargetArgs</summary>
        IEnumerable<TargetArgs> Candidates(GameContext gc, int owner, TargetSpec spec);
    }
}
