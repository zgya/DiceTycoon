using System;
using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules.Effects;

namespace DiceTycoon.Shared.Rules.AI
{
    /// <summary>
    /// 唯一的 AI 实现：中等水平、像正常玩家（Architecture.md §6）。参数来自 ai_config 表。
    /// - 保留安全现金线：max(safeCashMin, 对手最高租金 × safeCashRentRatio)；
    /// - 购买：基础分 + 凑齐色组 / 阻止对手垄断 / 车站加分，低于安全线不买（凑齐色组时放宽）；
    /// - 升级：优先垄断色组、租金增量/费用高的地产，每回合最多 upgradeMaxPerTurn 次；
    /// - 卡牌和技能：按效果类型评估，第 skillUseMinRound 轮之后才用主动技能，临近结束时把能用的都用掉。
    /// AI 不依赖 AwaitOptions，所有选项都从视图重新计算，因此只会产出合法意图。
    /// </summary>
    public sealed class DefaultAgent : IPlayerAgent
    {
        private readonly Tables _tables;
        private readonly Dictionary<int, MapInfo> _maps = new Dictionary<int, MapInfo>();

        public DefaultAgent(Tables tables)
        {
            _tables = tables ?? throw new ArgumentNullException(nameof(tables));
        }

        private AiConfig Cfg => _tables.TbAiConfig.Data;

        public Intent Decide(GameView view, PendingInput pending, IRandom random)
        {
            pending = pending ?? view.State.Pending;
            if (pending == null || pending.Seat != view.ViewerSeat) return new RollDiceIntent();
            var gc = Context(view);
            var seat = view.ViewerSeat;
            switch (pending.Phase)
            {
                case Phase.AwaitBuy: return DecideBuy(gc, seat);
                case Phase.Manage: return DecideManage(gc, seat);
                default: return DecidePreRoll(gc, seat, random);
            }
        }

        private GameContext Context(GameView view)
        {
            MapInfo map;
            lock (_maps) // 服务器上多个房间可能共用一个 AI 实例
            {
                if (!_maps.TryGetValue(view.State.MapId, out map))
                    _maps[view.State.MapId] = map = MapInfo.Build(_tables, view.State.MapId);
            }
            // 试算不应消耗真实随机数：用一个固定返回下限的随机数
            return new GameContext(_tables, FixedRandom.Instance, view.State, map, new List<GameEvent>());
        }

        // ==================== 估值工具 ====================

        /// <summary>对手地产中最高的单次租金</summary>
        private static int MaxOpponentRent(GameContext gc, int seat)
        {
            var max = 0;
            foreach (var p in gc.State.Properties)
                if (p.OwnerSeat.HasValue && p.OwnerSeat != seat)
                    max = Math.Max(max, gc.RoundMoney(Economy.BaseRent(gc, p)));
            return max;
        }

        private int SafeCash(GameContext gc, int seat)
            => Math.Max(Cfg.SafeCashMin, (int)(MaxOpponentRent(gc, seat) * Cfg.SafeCashRentRatio));

        private bool NearEnd(GameContext gc) => gc.State.Round >= gc.Const.MaxRounds - 3;

        private static int OwnedInGroup(GameContext gc, List<int> tiles, int seat)
        {
            var n = 0;
            foreach (var t in tiles)
                if (gc.State.PropertyAt(t).OwnerSeat == seat) n++;
            return n;
        }

        /// <summary>购买评分（不含现金线）</summary>
        private int BuyScore(GameContext gc, int seat, int tile)
        {
            var def = gc.PropertyDef(tile);
            var score = Cfg.BuyBaseScore;
            if (def.Kind == PropertyKind.Station)
                return score + Cfg.BuyStationBonus + 10 * Economy.CountStations(gc, seat);
            if (!def.ColorGroupId.HasValue) return score;

            var tiles = gc.Map.GroupTiles[def.ColorGroupId.Value];
            var mine = OwnedInGroup(gc, tiles, seat);
            var owners = new HashSet<int>();
            foreach (var t in tiles)
                if (gc.State.PropertyAt(t).OwnerSeat is int o && o != seat) owners.Add(o);

            if (mine == tiles.Count - 1) score += Cfg.BuyCompleteMonopolyBonus;
            else if (mine > 0 && owners.Count == 0) score += Cfg.BuyCompleteMonopolyBonus / 3;

            if (owners.Count == 1)
            {
                foreach (var o in owners)
                    if (OwnedInGroup(gc, tiles, o) == tiles.Count - 1) score += Cfg.BuyBlockMonopolyBonus;
            }
            else if (owners.Count > 1) score -= 10;
            return score;
        }

        private bool CompletesMonopoly(GameContext gc, int seat, int tile)
        {
            var def = gc.PropertyDef(tile);
            if (!def.ColorGroupId.HasValue) return false;
            var tiles = gc.Map.GroupTiles[def.ColorGroupId.Value];
            return OwnedInGroup(gc, tiles, seat) == tiles.Count - 1 && gc.State.PropertyAt(tile).OwnerSeat != seat;
        }

        // ==================== 购买 ====================

        private Intent DecideBuy(GameContext gc, int seat)
        {
            var tile = gc.State.Turn.PendingBuyTile ?? gc.Player(seat).Position;
            var prop = gc.State.PropertyAt(tile);
            if (prop == null || prop.OwnerSeat.HasValue) return new SkipBuyIntent();
            var cash = gc.Player(seat).Cash;
            var price = Economy.BuyPrice(gc, seat, tile, dryRun: true);
            if (price > cash) return new SkipBuyIntent();

            var score = BuyScore(gc, seat, tile);
            var after = cash - price;
            if (after < SafeCash(gc, seat))
            {
                var stretch = CompletesMonopoly(gc, seat, tile) && after >= Cfg.SafeCashMin / 2;
                if (!stretch) score -= 100;
            }
            return score >= Cfg.BuyScoreThreshold ? (Intent)new BuyPropertyIntent { TileIndex = tile } : new SkipBuyIntent();
        }

        // ==================== 整理阶段 ====================

        private Intent DecideManage(GameContext gc, int seat)
        {
            if (gc.State.Turn.UpgradedTiles.Count >= Cfg.UpgradeMaxPerTurn) return new EndTurnIntent();
            var budget = gc.Player(seat).Cash - SafeCash(gc, seat);
            UpgradeOption best = null;
            var bestKey = (0, 0.0, 0);
            foreach (var o in Economy.UpgradeOptions(gc, seat))
            {
                if (o.Cost > budget) continue;
                var key = UpgradeKey(gc, o.TileIndex, o.Cost);
                if (best == null || Compare(key, bestKey) > 0)
                {
                    best = o;
                    bestKey = key;
                }
            }
            return best != null ? (Intent)new UpgradeIntent { TileIndex = best.TileIndex } : new EndTurnIntent();
        }

        /// <summary>升级优先级：(是否垄断, 租金增量/费用, -格子编号)，越大越优先</summary>
        private (int, double, int) UpgradeKey(GameContext gc, int tile, int cost)
        {
            var prop = gc.State.PropertyAt(tile);
            var def = gc.PropertyDef(tile);
            var mono = Cfg.UpgradeMonopolyFirst && Economy.IsInMonopoly(gc, prop) ? 1 : 0;
            var next = Math.Min(prop.Level + 1, def.Rents.Count - 1);
            var gain = def.Rents[next] - def.Rents[prop.Level];
            return (mono, gain / (double)Math.Max(1, cost), -tile);
        }

        private static int Compare((int, double, int) a, (int, double, int) b)
        {
            var c = a.Item1.CompareTo(b.Item1);
            if (c != 0) return c;
            c = a.Item2.CompareTo(b.Item2);
            return c != 0 ? c : a.Item3.CompareTo(b.Item3);
        }

        // ==================== 掷骰前：卡牌、技能 ====================

        private Intent DecidePreRoll(GameContext gc, int seat, IRandom random)
        {
            var p = gc.Player(seat);
            var handFull = p.Hand.Count >= gc.Const.HandLimit;

            // 手牌：按配表 aiUsePriority 从高到低评估
            var cards = new List<(CardInstance inst, CardDef def)>();
            foreach (var inst in p.Hand)
            {
                var def = CardUse.Usable(gc, seat, inst.InstanceId, out _);
                if (def != null) cards.Add((inst, def));
            }
            cards.Sort((a, b) => b.def.AiUsePriority != a.def.AiUsePriority
                ? b.def.AiUsePriority.CompareTo(a.def.AiUsePriority)
                : a.inst.InstanceId.CompareTo(b.inst.InstanceId));
            foreach (var (inst, def) in cards)
            {
                var targets = CardUse.Targets(gc, seat, inst.InstanceId);
                if (targets.Count == 0) continue;
                var args = Choose(gc, seat, def.Target, def.Rules, targets, isSkill: false, handFull, def.AiUsePriority, random);
                if (args != null) return new UseCardIntent { CardInstanceId = inst.InstanceId, Args = args };
            }

            // 主动技能
            var skill = SkillUse.ActiveSkill(gc, seat);
            if (skill != null && SkillUse.HasUsesLeft(gc, seat, skill))
            {
                var targets = SkillUse.Targets(gc, seat);
                if (targets.Count > 0)
                {
                    var args = Choose(gc, seat, skill.Target, skill.Rules, targets, isSkill: true, handFull: false, priority: 0, random);
                    if (args != null) return new UseSkillIntent { SkillId = skill.Id, Args = args };
                }
            }

            return new RollDiceIntent();
        }

        /// <summary>按效果类型评估是否使用，返回选中的目标；不使用时返回 null</summary>
        private TargetArgs Choose(GameContext gc, int seat, TargetSpec target, List<EffectRule> rules, List<TargetArgs> candidates,
            bool isSkill, bool handFull, int priority, IRandom random)
        {
            var effect = FirstUseEffect(rules);
            var late = NearEnd(gc);
            var skillReady = !isSkill || gc.State.Round >= Cfg.SkillUseMinRound;

            switch (effect)
            {
                case UpgradeProperty _:
                    // 免费升级：总是使用，选升级收益最高的
                    return BestBy(candidates, a => UpgradeKeyScore(gc, a.TileIndex.Value));

                case ForceBuy fb:
                {
                    if (!skillReady && !late) return null;
                    var cash = gc.Player(seat).Cash;
                    var safe = SafeCash(gc, seat);
                    TargetArgs best = null;
                    var bestScore = 0;
                    foreach (var a in candidates)
                    {
                        var prop = gc.State.PropertyAt(a.TileIndex.Value);
                        var price = gc.RoundMoney(Economy.PropertyValue(gc, prop) * (double)fb.PriceRate);
                        if (price > cash * Cfg.ForceBuyMaxCashRatio || cash - price < safe) continue;
                        var score = 10;
                        if (CompletesMonopoly(gc, seat, a.TileIndex.Value)) score = 100;
                        else if (Economy.IsInMonopoly(gc, prop)) score = 60;
                        else
                        {
                            var group = gc.PropertyDef(a.TileIndex.Value).ColorGroupId;
                            if (group.HasValue && OwnedInGroup(gc, gc.Map.GroupTiles[group.Value], seat) > 0) score = 30;
                        }
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = a;
                        }
                    }
                    // 有战略价值（凑色组、拆对手垄断）就用；第 2×skillUseMinRound 轮后任何买得起的目标都可以；临近结束必用
                    var anyOk = gc.State.Round >= Cfg.SkillUseMinRound * 2;
                    return bestScore >= 30 || ((anyOk || late) && best != null) ? best : null;
                }

                case SetFixedDice _:
                    return ChooseFixedDie(gc, seat, candidates, late || skillReady);

                case AddBuff ab:
                    return ChooseBuff(gc, seat, target, ab, candidates, skillReady, late, handFull, priority, random);

                default:
                    // 未知效果：只在手牌满或临近结束时随手用掉
                    return handFull || late ? candidates[0] : null;
            }
        }

        private TargetArgs ChooseBuff(GameContext gc, int seat, TargetSpec target, AddBuff ab, List<TargetArgs> candidates,
            bool skillReady, bool late, bool handFull, int priority, IRandom random)
        {
            var threshold = Cfg.RentBlockMinRent;
            switch (target)
            {
                case ChosenOwnProperty _:
                {
                    // 给自己的地产加租：选当前租金最高的
                    var best = BestBy(candidates, a => RentAt(gc, a.TileIndex.Value));
                    var rent = RentAt(gc, best.TileIndex.Value);
                    return skillReady && rent >= threshold / 2 || late || handFull ? best : null;
                }
                case ChosenOpponentProperty _:
                {
                    // 封锁对手地产：选租金最高的
                    var best = BestBy(candidates, a => RentAt(gc, a.TileIndex.Value));
                    var rent = RentAt(gc, best.TileIndex.Value);
                    return skillReady && rent >= threshold / 2 || late || handFull ? best : null;
                }
                case ChosenOpponent _:
                {
                    // 封锁对手全部收租：选最高租金最大的对手
                    var best = BestBy(candidates, a => MaxRentOf(gc, a.PlayerSeat.Value));
                    var rent = MaxRentOf(gc, best.PlayerSeat.Value);
                    return skillReady && rent >= threshold || late && rent > 0 ? best : null;
                }
                default:
                    // 例如弹簧鞋（多掷骰子）：手牌满时用掉，否则按优先级概率使用
                    return handFull || late || random.Next(0, 100) < priority / 2 ? candidates[0] : null;
            }
        }

        /// <summary>精准投递：比较指定 1–6 的落点和正常掷 2 颗骰子的期望</summary>
        private TargetArgs ChooseFixedDie(GameContext gc, int seat, List<TargetArgs> candidates, bool ready)
        {
            var pos = gc.Player(seat).Position;
            TargetArgs best = null;
            var bestScore = double.MinValue;
            foreach (var a in candidates)
            {
                var s = LandingScore(gc, seat, pos, a.Number.Value);
                if (s > bestScore)
                {
                    bestScore = s;
                    best = a;
                }
            }

            // 正常掷骰的期望分（2d6）
            var faces = gc.Const.DiceFaces;
            double expected = 0;
            var combos = 0;
            for (var i = 1; i <= faces; i++)
                for (var j = 1; j <= faces; j++)
                {
                    expected += LandingScore(gc, seat, pos, i + j);
                    combos++;
                }
            expected /= combos;

            var gainNeeded = ready ? 25 : 60;
            return bestScore - expected >= gainNeeded ? best : null;
        }

        /// <summary>落点评分：买到好地 + 、交租 − 、税 − 、进拘留所 −</summary>
        private double LandingScore(GameContext gc, int seat, int pos, int steps)
        {
            var n = gc.Map.TileCount;
            var dest = (pos + steps) % n;
            double score = pos + steps >= n ? 20 : 0;
            var tile = gc.Map.Tiles[dest];
            var prop = gc.State.PropertyAt(dest);
            var cash = gc.Player(seat).Cash;
            if (prop != null)
            {
                if (!prop.OwnerSeat.HasValue)
                {
                    var price = Economy.BuyPrice(gc, seat, dest, dryRun: true);
                    if (price <= cash - Cfg.SafeCashMin) score += 30 + (BuyScore(gc, seat, dest) - Cfg.BuyBaseScore);
                }
                else if (prop.OwnerSeat != seat)
                {
                    score -= gc.RoundMoney(Economy.BaseRent(gc, prop)) / 50.0;
                }
                return score;
            }
            switch (tile.Type)
            {
                case TileType.Chance:
                case TileType.Fate:
                    return score + 10;
                case TileType.Tax:
                    return score - 15;
                case TileType.GoToJail:
                    return score - 30;
                default:
                    return score;
            }
        }

        // ==================== 小工具 ====================

        private static EffectDef FirstUseEffect(List<EffectRule> rules)
        {
            foreach (var r in rules)
                if (r.Trigger == TriggerType.OnUse && r.Effects.Count > 0) return r.Effects[0];
            return null;
        }

        private int RentAt(GameContext gc, int tile) => gc.RoundMoney(Economy.BaseRent(gc, gc.State.PropertyAt(tile)));

        private int MaxRentOf(GameContext gc, int seat)
        {
            var max = 0;
            foreach (var p in gc.State.Properties)
                if (p.OwnerSeat == seat) max = Math.Max(max, RentAt(gc, p.TileIndex));
            return max;
        }

        private double UpgradeKeyScore(GameContext gc, int tile)
        {
            var prop = gc.State.PropertyAt(tile);
            var def = gc.PropertyDef(tile);
            var next = Math.Min(prop.Level + 1, def.Rents.Count - 1);
            var mono = Economy.IsInMonopoly(gc, prop) ? 1000000 : 0;
            return mono + def.Rents[next] - def.Rents[prop.Level];
        }

        /// <summary>取评分最高的候选（相同时取靠前的，保证确定性）</summary>
        private static TargetArgs BestBy(List<TargetArgs> candidates, Func<TargetArgs, double> score)
        {
            TargetArgs best = null;
            var bestScore = double.MinValue;
            foreach (var a in candidates)
            {
                var s = score(a);
                if (s > bestScore)
                {
                    bestScore = s;
                    best = a;
                }
            }
            return best;
        }

        /// <summary>试算用：总是返回下限，不消耗真实随机数</summary>
        private sealed class FixedRandom : IRandom
        {
            public static readonly FixedRandom Instance = new FixedRandom();

            public int Next(int minInclusive, int maxExclusive) => minInclusive;
        }
    }
}
