using DiceTycoon.Config;

namespace DiceTycoon.Shared.Rules.Effects
{
    /// <summary>上下文格子的类型</summary>
    public sealed class TileTypeIsCondition : Condition<TileTypeIs>
    {
        protected override bool Test(GameContext gc, TriggerContext ctx, TileTypeIs def)
            => ctx.TileIndex.HasValue && gc.Map.Tiles[ctx.TileIndex.Value].Type == def.TileType;
    }

    /// <summary>上下文格子的主人：Self / Opponent / None</summary>
    public sealed class TileOwnerIsCondition : Condition<TileOwnerIs>
    {
        protected override bool Test(GameContext gc, TriggerContext ctx, TileOwnerIs def)
        {
            if (!ctx.TileIndex.HasValue) return false;
            var prop = gc.State.PropertyAt(ctx.TileIndex.Value);
            if (prop == null) return false;
            switch (def.Owner)
            {
                case OwnerFilter.Self: return prop.OwnerSeat == ctx.Owner;
                case OwnerFilter.Opponent: return prop.OwnerSeat.HasValue && prop.OwnerSeat != ctx.Owner;
                default: return !prop.OwnerSeat.HasValue;
            }
        }
    }

    /// <summary>规则拥有者的现金 ≥ amount</summary>
    public sealed class CashAtLeastCondition : Condition<CashAtLeast>
    {
        protected override bool Test(GameContext gc, TriggerContext ctx, CashAtLeast def)
            => gc.Player(ctx.Owner).Cash >= def.Amount;
    }

    /// <summary>上下文格子所在色组被其主人垄断</summary>
    public sealed class HasMonopolyOnTileCondition : Condition<HasMonopolyOnTile>
    {
        protected override bool Test(GameContext gc, TriggerContext ctx, HasMonopolyOnTile def)
        {
            if (!ctx.TileIndex.HasValue) return false;
            var prop = gc.State.PropertyAt(ctx.TileIndex.Value);
            return prop != null && Economy.IsInMonopoly(gc, prop);
        }
    }

    /// <summary>主体就是规则拥有者（被动只对自己的事件生效）</summary>
    public sealed class IsSubjectSelfCondition : Condition<IsSubjectSelf>
    {
        protected override bool Test(GameContext gc, TriggerContext ctx, IsSubjectSelf def) => ctx.Subject == ctx.Owner;
    }

    /// <summary>按百分比概率触发（随机数来自 IRandom）</summary>
    public sealed class RandomChanceCondition : Condition<RandomChance>
    {
        protected override bool Test(GameContext gc, TriggerContext ctx, RandomChance def) => gc.Random.Next(0, 100) < def.Percent;
    }
}
