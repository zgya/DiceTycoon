using System;
using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules.Effects;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>经济规则：价格、租金、总资产、垄断、自动变卖、破产（GDD §4、§6）</summary>
    public static class Economy
    {
        /// <summary>该地产能升到的最高等级；车站为 0</summary>
        public static int MaxLevel(GameContext gc, PropertyDef def)
        {
            if (def.Kind == PropertyKind.Station) return 0;
            return Math.Min(gc.Const.MaxLevel, def.Rents.Count - 1);
        }

        /// <summary>地产价值 = 地价 + 已建等级 × 每级升级费（按原价）</summary>
        public static int PropertyValue(GameContext gc, PropertyState p)
        {
            var def = gc.PropertyDef(p.TileIndex);
            return def.Price + p.Level * def.UpgradeCost;
        }

        /// <summary>总资产 = 现金 + 所有地产价值</summary>
        public static int TotalAssets(GameContext gc, int seat)
        {
            var total = gc.Player(seat).Cash;
            foreach (var p in gc.State.Properties)
                if (p.OwnerSeat == seat) total += PropertyValue(gc, p);
            return total;
        }

        public static bool HasMonopoly(GameContext gc, int seat, int groupId)
        {
            if (!gc.Map.GroupTiles.TryGetValue(groupId, out var tiles) || tiles.Count == 0) return false;
            foreach (var t in tiles)
                if (gc.State.PropertyAt(t).OwnerSeat != seat) return false;
            return true;
        }

        /// <summary>该地产所在色组是否被它的主人垄断</summary>
        public static bool IsInMonopoly(GameContext gc, PropertyState p)
        {
            var group = gc.PropertyDef(p.TileIndex).ColorGroupId;
            return p.OwnerSeat.HasValue && group.HasValue && HasMonopoly(gc, p.OwnerSeat.Value, group.Value);
        }

        public static int CountStations(GameContext gc, int seat)
        {
            var n = 0;
            foreach (var p in gc.State.Properties)
                if (p.OwnerSeat == seat && gc.PropertyDef(p.TileIndex).Kind == PropertyKind.Station) n++;
            return n;
        }

        public static int CountProperties(GameContext gc, int seat)
        {
            var n = 0;
            foreach (var p in gc.State.Properties)
                if (p.OwnerSeat == seat) n++;
            return n;
        }

        public static int CountBuildingLevels(GameContext gc, int seat)
        {
            var n = 0;
            foreach (var p in gc.State.Properties)
                if (p.OwnerSeat == seat) n += p.Level;
            return n;
        }

        /// <summary>基础租金（未经效果修正、未取整）：等级租金 × 垄断倍率；车站按拥有数量</summary>
        public static double BaseRent(GameContext gc, PropertyState p)
        {
            if (!p.OwnerSeat.HasValue) return 0;
            var def = gc.PropertyDef(p.TileIndex);
            if (def.Kind == PropertyKind.Station)
            {
                var count = CountStations(gc, p.OwnerSeat.Value);
                if (count <= 0 || def.Rents.Count == 0) return 0;
                return def.Rents[Math.Min(count, def.Rents.Count) - 1];
            }
            double rent = def.Rents[Math.Min(p.Level, def.Rents.Count - 1)];
            if (IsInMonopoly(gc, p))
            {
                var group = gc.Tables.TbColorGroup.GetOrDefault(def.ColorGroupId.Value);
                rent *= group?.MonopolyRentRate ?? gc.Const.MonopolyRentRate;
            }
            return rent;
        }

        /// <summary>购买价格：地价经过 OnBeforeBuy 修正后取整。dryRun 时只试算，不产出事件</summary>
        public static int BuyPrice(GameContext gc, int seat, int tileIndex, bool dryRun)
        {
            var ctx = new TriggerContext
            {
                Trigger = TriggerType.OnBeforeBuy,
                Subject = seat,
                TileIndex = tileIndex,
                Amount = gc.PropertyDef(tileIndex).Price,
                DryRun = dryRun,
            };
            EffectEngine.Raise(gc, ctx);
            return Math.Max(0, gc.RoundMoney(ctx.Amount));
        }

        /// <summary>
        /// 交租（EffectSystem.md §5.3）：基础租金 → OnBeforeCollectRent（地产 Buff → 收租人 Buff → 收租人被动）
        /// → OnBeforePayRent（付租人 Buff → 被动 → 手牌·自动卡）→ 取整 → 支付
        /// </summary>
        public static void CollectRent(GameContext gc, int payer, int tileIndex)
        {
            var prop = gc.State.PropertyAt(tileIndex);
            var owner = prop.OwnerSeat.Value;
            var baseRent = BaseRent(gc, prop);

            var collect = new TriggerContext
            {
                Trigger = TriggerType.OnBeforeCollectRent,
                Subject = owner,
                Other = payer,
                TileIndex = tileIndex,
                Amount = baseRent,
            };
            EffectEngine.Raise(gc, collect);
            if (gc.IsOver) return;
            if (collect.Cancelled)
            {
                Waived(gc, payer, owner, tileIndex, collect);
                return;
            }

            var pay = new TriggerContext
            {
                Trigger = TriggerType.OnBeforePayRent,
                Subject = payer,
                Other = owner,
                TileIndex = tileIndex,
                Amount = collect.Amount,
            };
            EffectEngine.Raise(gc, pay);
            if (gc.IsOver) return;
            if (pay.Cancelled)
            {
                Waived(gc, payer, owner, tileIndex, pay);
                return;
            }

            var amount = Math.Max(0, gc.RoundMoney(pay.Amount));
            gc.Emit(new RentPaidEvent
            {
                FromSeat = payer, ToSeat = owner, TileIndex = tileIndex, BaseAmount = gc.RoundMoney(baseRent), Amount = amount,
            });
            gc.Pay(payer, owner, amount, MoneyReason.Rent);
        }

        private static void Waived(GameContext gc, int payer, int owner, int tileIndex, TriggerContext ctx)
        {
            gc.Emit(new RentWaivedEvent
            {
                FromSeat = payer, ToSeat = owner, TileIndex = tileIndex, SourceKind = ctx.CancelSourceKind, SourceId = ctx.CancelSourceId,
            });
        }

        /// <summary>当前玩家在整理阶段可以升级的地产</summary>
        public static List<UpgradeOption> UpgradeOptions(GameContext gc, int seat)
        {
            var list = new List<UpgradeOption>();
            var p = gc.Player(seat);
            foreach (var prop in gc.State.Properties)
            {
                if (prop.OwnerSeat != seat) continue;
                var def = gc.PropertyDef(prop.TileIndex);
                if (def.Kind != PropertyKind.Land || prop.Level >= MaxLevel(gc, def)) continue;
                if (gc.State.Turn.UpgradedTiles.Contains(prop.TileIndex)) continue;
                if (p.Cash < def.UpgradeCost) continue;
                list.Add(new UpgradeOption { TileIndex = prop.TileIndex, Cost = def.UpgradeCost });
            }
            return list;
        }

        // ==================== 自动变卖与破产（GDD §6） ====================

        /// <summary>
        /// 自动变卖，直到现金 ≥ targetCash 或没有可卖的资产：
        /// 1. 拆建筑（每级退升级费 × 50%）：先拆不属于垄断色组的，其次地价从低到高，一次 1 级；
        /// 2. 卖地（退地价 × 50%）：非垄断普通地产 → 车站 → 垄断色组地产，每类地价从低到高。
        /// </summary>
        public static void AutoSell(GameContext gc, int seat, int targetCash)
        {
            var p = gc.Player(seat);
            while (p.Cash < targetCash)
            {
                var building = PickBuildingToSell(gc, seat);
                if (building != null)
                {
                    var def = gc.PropertyDef(building.TileIndex);
                    var refund = gc.RoundMoney(def.UpgradeCost * (double)gc.Const.SellBuildingRefundRate);
                    building.Level--;
                    p.Cash += refund;
                    gc.Emit(new PropertyDowngradedEvent { Seat = seat, TileIndex = building.TileIndex, Level = building.Level, Refund = refund });
                    gc.Emit(new MoneyChangedEvent { Seat = seat, Delta = refund, Cash = p.Cash, Reason = MoneyReason.SellBuilding });
                    continue;
                }

                var land = PickLandToSell(gc, seat);
                if (land == null) break;
                var landDef = gc.PropertyDef(land.TileIndex);
                var landRefund = gc.RoundMoney(landDef.Price * (double)gc.Const.SellLandRefundRate);
                gc.SetOwner(land.TileIndex, null, OwnerChangeReason.Sold, landRefund);
                p.Cash += landRefund;
                gc.Emit(new MoneyChangedEvent { Seat = seat, Delta = landRefund, Cash = p.Cash, Reason = MoneyReason.SellLand });
            }
        }

        private static PropertyState PickBuildingToSell(GameContext gc, int seat)
        {
            PropertyState best = null;
            var bestKey = (0, 0, 0);
            foreach (var prop in gc.State.Properties)
            {
                if (prop.OwnerSeat != seat || prop.Level <= 0) continue;
                var key = (IsInMonopoly(gc, prop) ? 1 : 0, gc.PropertyDef(prop.TileIndex).Price, prop.TileIndex);
                if (best == null || key.CompareTo(bestKey) < 0)
                {
                    best = prop;
                    bestKey = key;
                }
            }
            return best;
        }

        private static PropertyState PickLandToSell(GameContext gc, int seat)
        {
            PropertyState best = null;
            var bestKey = (0, 0, 0);
            foreach (var prop in gc.State.Properties)
            {
                if (prop.OwnerSeat != seat) continue;
                var def = gc.PropertyDef(prop.TileIndex);
                var category = def.Kind == PropertyKind.Station ? 1 : IsInMonopoly(gc, prop) ? 2 : 0;
                var key = (category, def.Price, prop.TileIndex);
                if (best == null || key.CompareTo(bestKey) < 0)
                {
                    best = prop;
                    bestKey = key;
                }
            }
            return best;
        }

        /// <summary>破产出局：名次 = 当前存活人数；手牌作废；Buff 移除；只剩 1 人时对局结束</summary>
        public static void Bankrupt(GameContext gc, int seat, int? creditor)
        {
            var p = gc.Player(seat);
            if (p.Bankrupt) return;
            var rank = gc.State.AliveCount;
            p.Bankrupt = true;
            p.Rank = rank;
            p.BankruptRound = gc.State.Round;
            p.JailTurns = 0;

            // 正常情况下地产已在变卖阶段全部归还银行，这里兜底
            foreach (var prop in gc.State.Properties)
                if (prop.OwnerSeat == seat) gc.SetOwner(prop.TileIndex, null, OwnerChangeReason.Bankrupt, 0);
            foreach (var card in p.Hand.ToArray())
                gc.DiscardFromHand(seat, card, CardDiscardReason.Bankrupt);
            foreach (var b in gc.State.Buffs.ToArray())
                if (b.TargetSeat == seat) gc.RemoveBuff(b);

            gc.Emit(new PlayerBankruptEvent { Seat = seat, CreditorSeat = creditor, Rank = rank });

            if (gc.State.AliveCount <= 1) TurnFlow.GameOver(gc, GameOverReason.LastSurvivor);
        }
    }
}
