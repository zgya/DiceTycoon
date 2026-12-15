using System;
using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;

// 首版全部效果（EffectSystem.md §4）。每种效果一个类，在 EffectRegistry 中注册。
namespace DiceTycoon.Shared.Rules.Effects
{
    // ==================== 金钱 ====================

    /// <summary>目标从银行获得</summary>
    public sealed class GainMoneyEffect : Effect<GainMoney>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, GainMoney def, ResolvedTarget target)
        {
            foreach (var seat in target.Seats) gc.Gain(seat, def.Amount, ctx.MoneyReason);
        }
    }

    /// <summary>目标付给银行（钱不够走破产流程）</summary>
    public sealed class PayBankEffect : Effect<PayBank>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, PayBank def, ResolvedTarget target)
        {
            foreach (var seat in target.Seats) gc.Pay(seat, null, def.Amount, ctx.MoneyReason);
        }
    }

    /// <summary>付总资产的百分比给银行，最少 min（奢侈税）</summary>
    public sealed class PayPercentOfAssetsEffect : Effect<PayPercentOfAssets>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, PayPercentOfAssets def, ResolvedTarget target)
        {
            foreach (var seat in target.Seats)
            {
                var amount = Math.Max(def.Min, gc.RoundMoney(Economy.TotalAssets(gc, seat) * def.Percent / 100.0));
                gc.Pay(seat, null, amount, ctx.MoneyReason);
            }
        }
    }

    /// <summary>每位其他存活玩家付给规则拥有者</summary>
    public sealed class CollectFromEachEffect : Effect<CollectFromEach>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, CollectFromEach def, ResolvedTarget target)
        {
            foreach (var p in gc.State.Players)
            {
                if (gc.IsOver || gc.Player(ctx.Owner).Bankrupt) return;
                if (p.Bankrupt || p.Seat == ctx.Owner) continue;
                gc.Pay(p.Seat, ctx.Owner, def.Amount, ctx.MoneyReason);
            }
        }
    }

    /// <summary>规则拥有者付给每位其他存活玩家</summary>
    public sealed class PayToEachEffect : Effect<PayToEach>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, PayToEach def, ResolvedTarget target)
        {
            foreach (var p in gc.State.Players)
            {
                if (gc.IsOver || gc.Player(ctx.Owner).Bankrupt) return;
                if (p.Bankrupt || p.Seat == ctx.Owner) continue;
                gc.Pay(ctx.Owner, p.Seat, def.Amount, ctx.MoneyReason);
            }
        }
    }

    /// <summary>按目标的建筑总级数付给银行</summary>
    public sealed class PayPerBuildingLevelEffect : Effect<PayPerBuildingLevel>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, PayPerBuildingLevel def, ResolvedTarget target)
        {
            foreach (var seat in target.Seats)
                gc.Pay(seat, null, Economy.CountBuildingLevels(gc, seat) * def.PerLevel, ctx.MoneyReason);
        }
    }

    /// <summary>按目标拥有的地产数（含车站）获得</summary>
    public sealed class GainPerPropertyEffect : Effect<GainPerProperty>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, GainPerProperty def, ResolvedTarget target)
        {
            foreach (var seat in target.Seats)
                gc.Gain(seat, Economy.CountProperties(gc, seat) * def.PerProperty, ctx.MoneyReason);
        }
    }

    /// <summary>现金最多者付给现金最少者（相同时按座位号靠前者）</summary>
    public sealed class TransferRichestToPoorestEffect : Effect<TransferRichestToPoorest>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, TransferRichestToPoorest def, ResolvedTarget target)
        {
            PlayerState rich = null, poor = null;
            foreach (var p in gc.State.Players)
            {
                if (p.Bankrupt) continue;
                if (rich == null || p.Cash > rich.Cash) rich = p;
                if (poor == null || p.Cash < poor.Cash) poor = p;
            }
            if (rich == null || poor == null || rich == poor) return;
            gc.Pay(rich.Seat, poor.Seat, def.Amount, ctx.MoneyReason);
        }
    }

    // ==================== 移动 ====================

    /// <summary>逐格移动（可为负）；然后落地结算</summary>
    public sealed class MoveStepsEffect : Effect<MoveSteps>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, MoveSteps def, ResolvedTarget target)
        {
            foreach (var seat in target.Seats) gc.MoveSteps(seat, def.Steps);
        }
    }

    /// <summary>向前移动到最近的指定类型格子</summary>
    public sealed class MoveToNearestEffect : Effect<MoveToNearest>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, MoveToNearest def, ResolvedTarget target)
        {
            foreach (var seat in target.Seats)
            {
                var n = gc.Map.TileCount;
                var pos = gc.Player(seat).Position;
                for (var i = 1; i <= n; i++)
                {
                    var idx = (pos + i) % n;
                    if (gc.Map.Tiles[idx].Type != def.TileType) continue;
                    gc.MoveSteps(seat, i);
                    break;
                }
            }
        }
    }

    /// <summary>向前移动到指定格子：index ≥ 0 时按编号，否则取第一个指定类型的格子</summary>
    public sealed class MoveToTileEffect : Effect<MoveToTile>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, MoveToTile def, ResolvedTarget target)
        {
            var dest = def.Index;
            if (dest < 0)
            {
                dest = def.TileType == TileType.Start ? gc.Map.StartIndex : Array.FindIndex(gc.Map.Tiles, t => t.Type == def.TileType);
            }
            if (dest < 0 || dest >= gc.Map.TileCount) return;
            foreach (var seat in target.Seats) gc.MoveForwardTo(seat, dest);
        }
    }

    /// <summary>送往拘留所（可被 OnBeforeSentToJail 取消）</summary>
    public sealed class SendToJailEffect : Effect<SendToJail>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, SendToJail def, ResolvedTarget target)
        {
            foreach (var seat in target.Seats) gc.SendToJail(seat);
        }
    }

    // ==================== 骰子 ====================

    /// <summary>本回合掷骰的骰子数量</summary>
    public sealed class SetDiceCountEffect : Effect<SetDiceCount>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, SetDiceCount def, ResolvedTarget target)
        {
            gc.State.Turn.DiceCount = Math.Max(1, def.Count);
        }
    }

    /// <summary>本回合只掷 1 颗骰子，点数取玩家选择的数字</summary>
    public sealed class SetFixedDiceEffect : Effect<SetFixedDice>
    {
        protected override ErrorCode Check(GameContext gc, TriggerContext ctx, SetFixedDice def, ResolvedTarget target)
        {
            var n = target.Number;
            return n.HasValue && n.Value >= 1 && n.Value <= gc.Const.DiceFaces ? ErrorCode.Ok : ErrorCode.InvalidTarget;
        }

        protected override void Run(GameContext gc, TriggerContext ctx, SetFixedDice def, ResolvedTarget target)
        {
            if (target.Number.HasValue) gc.State.Turn.FixedDie = target.Number.Value;
        }
    }

    // ==================== 地产 ====================

    /// <summary>目标地产升级；free 时不花钱，也不占“每回合升 1 级”的次数</summary>
    public sealed class UpgradePropertyEffect : Effect<UpgradeProperty>
    {
        protected override ErrorCode Check(GameContext gc, TriggerContext ctx, UpgradeProperty def, ResolvedTarget target)
        {
            if (!target.TileIndex.HasValue) return ErrorCode.InvalidTarget;
            var prop = gc.State.PropertyAt(target.TileIndex.Value);
            if (prop == null || !prop.OwnerSeat.HasValue) return ErrorCode.InvalidTarget;
            var pdef = gc.PropertyDef(prop.TileIndex);
            if (pdef.Kind != PropertyKind.Land || prop.Level >= Economy.MaxLevel(gc, pdef)) return ErrorCode.CannotUpgrade;
            if (!def.Free && gc.Player(prop.OwnerSeat.Value).Cash < pdef.UpgradeCost * def.Levels) return ErrorCode.NotEnoughCash;
            return ErrorCode.Ok;
        }

        protected override void Run(GameContext gc, TriggerContext ctx, UpgradeProperty def, ResolvedTarget target)
        {
            if (!target.TileIndex.HasValue) return;
            var prop = gc.State.PropertyAt(target.TileIndex.Value);
            if (prop == null || !prop.OwnerSeat.HasValue) return;
            var pdef = gc.PropertyDef(prop.TileIndex);
            if (pdef.Kind != PropertyKind.Land) return;
            var newLevel = Math.Min(Economy.MaxLevel(gc, pdef), prop.Level + def.Levels);
            var gained = newLevel - prop.Level;
            if (gained <= 0) return;

            var owner = prop.OwnerSeat.Value;
            var cost = def.Free ? 0 : pdef.UpgradeCost * gained;
            if (cost > 0)
            {
                gc.Pay(owner, null, cost, MoneyReason.Upgrade);
                if (gc.IsOver || gc.Player(owner).Bankrupt) return;
                gc.State.Turn.UpgradedTiles.Add(prop.TileIndex);
            }
            prop.Level = newLevel;
            gc.Emit(new PropertyUpgradedEvent { Seat = owner, TileIndex = prop.TileIndex, Level = newLevel, Cost = cost });
        }
    }

    /// <summary>以“地产价值 × priceRate”付给原主人，所有权转给规则拥有者（等级保留）</summary>
    public sealed class ForceBuyEffect : Effect<ForceBuy>
    {
        private static int Price(GameContext gc, PropertyState prop, ForceBuy def)
            => gc.RoundMoney(Economy.PropertyValue(gc, prop) * (double)def.PriceRate);

        protected override ErrorCode Check(GameContext gc, TriggerContext ctx, ForceBuy def, ResolvedTarget target)
        {
            if (!target.TileIndex.HasValue) return ErrorCode.InvalidTarget;
            var prop = gc.State.PropertyAt(target.TileIndex.Value);
            if (prop == null || !prop.OwnerSeat.HasValue || prop.OwnerSeat == ctx.Owner) return ErrorCode.InvalidTarget;
            return gc.Player(ctx.Owner).Cash >= Price(gc, prop, def) ? ErrorCode.Ok : ErrorCode.NotEnoughCash;
        }

        protected override void Run(GameContext gc, TriggerContext ctx, ForceBuy def, ResolvedTarget target)
        {
            if (!target.TileIndex.HasValue) return;
            var prop = gc.State.PropertyAt(target.TileIndex.Value);
            if (prop == null || !prop.OwnerSeat.HasValue || prop.OwnerSeat == ctx.Owner) return;
            var from = prop.OwnerSeat.Value;
            var price = Price(gc, prop, def);
            var paid = gc.Pay(ctx.Owner, from, price, MoneyReason.ForceBuy);
            if (paid < price || gc.IsOver) return;
            gc.SetOwner(prop.TileIndex, ctx.Owner, OwnerChangeReason.ForceBuy, price);
        }
    }

    // ==================== 修正（只在 Before 类触发器中有意义） ====================

    /// <summary>Amount = Amount × (100 + percent) / 100</summary>
    public sealed class ModifyAmountPercentEffect : Effect<ModifyAmountPercent>
    {
        public override bool IsModifier => true;

        protected override void Run(GameContext gc, TriggerContext ctx, ModifyAmountPercent def, ResolvedTarget target)
        {
            ctx.Amount = ctx.Amount * (100 + def.Percent) / 100.0;
            gc.EmitEffect(ctx, nameof(ModifyAmountPercent), def.Percent);
        }
    }

    /// <summary>Amount += delta</summary>
    public sealed class ModifyAmountFlatEffect : Effect<ModifyAmountFlat>
    {
        public override bool IsModifier => true;

        protected override void Run(GameContext gc, TriggerContext ctx, ModifyAmountFlat def, ResolvedTarget target)
        {
            ctx.Amount += def.Delta;
            gc.EmitEffect(ctx, nameof(ModifyAmountFlat), def.Delta);
        }
    }

    /// <summary>Amount = value（例如骰子数设为 3）</summary>
    public sealed class SetAmountEffect : Effect<SetAmount>
    {
        public override bool IsModifier => true;

        protected override void Run(GameContext gc, TriggerContext ctx, SetAmount def, ResolvedTarget target)
        {
            ctx.Amount = def.Value;
            gc.EmitEffect(ctx, nameof(SetAmount), def.Value);
        }
    }

    /// <summary>取消动作（免租、免拘留……）</summary>
    public sealed class CancelActionEffect : Effect<CancelAction>
    {
        public override bool IsModifier => true;

        protected override void Run(GameContext gc, TriggerContext ctx, CancelAction def, ResolvedTarget target)
        {
            if (ctx.Cancelled) return;
            ctx.Cancelled = true;
            ctx.CancelSourceKind = ctx.SourceKind;
            ctx.CancelSourceId = ctx.SourceId;
            gc.EmitEffect(ctx, nameof(CancelAction), 0);
        }
    }

    // ==================== Buff 与牌堆 ====================

    /// <summary>给目标（玩家或地产，由 Buff 配置的 attach 决定）挂 Buff，持续 N 轮；0 = 本回合</summary>
    public sealed class AddBuffEffect : Effect<AddBuff>
    {
        protected override ErrorCode Check(GameContext gc, TriggerContext ctx, AddBuff def, ResolvedTarget target)
        {
            var buff = gc.Tables.TbBuff.GetOrDefault(def.BuffId);
            if (buff == null) return ErrorCode.Unknown;
            if (buff.Attach == BuffAttach.Property) return target.TileIndex.HasValue ? ErrorCode.Ok : ErrorCode.InvalidTarget;
            return target.Seats.Count > 0 ? ErrorCode.Ok : ErrorCode.InvalidTarget;
        }

        protected override void Run(GameContext gc, TriggerContext ctx, AddBuff def, ResolvedTarget target)
        {
            var buff = gc.Tables.TbBuff.Get(def.BuffId);
            if (buff.Attach == BuffAttach.Property)
            {
                if (target.TileIndex.HasValue) gc.AddBuff(def.BuffId, def.Rounds, null, target.TileIndex, ctx.Owner);
                return;
            }
            foreach (var seat in target.Seats)
                if (!gc.Player(seat).Bankrupt) gc.AddBuff(def.BuffId, def.Rounds, seat, null, ctx.Owner);
        }
    }

    /// <summary>从指定牌堆抽 1 张</summary>
    public sealed class DrawCardEffect : Effect<DrawCard>
    {
        protected override void Run(GameContext gc, TriggerContext ctx, DrawCard def, ResolvedTarget target)
        {
            foreach (var seat in target.Seats) gc.DrawCard(seat, def.Deck);
        }
    }
}
