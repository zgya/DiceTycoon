using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules.Effects;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>
    /// 回合状态机（Architecture.md §2）：TurnStart → PreRoll → Resolving → AwaitBuy → Manage → TurnEnd。
    /// 引擎会一直推进，直到再次需要玩家输入或对局结束。
    /// </summary>
    public static class TurnFlow
    {
        /// <summary>开局：第 1 轮从座位 0 开始</summary>
        public static void BeginGame(GameContext gc)
        {
            gc.State.Round = 1;
            gc.Emit(new RoundStartedEvent { Round = 1 });
            RoundStart(gc);
            if (gc.IsOver) return;
            StartTurn(gc, FirstAliveFrom(gc, 0));
        }

        /// <summary>回合开始：OnTurnStart → 拘留判定（跳过本回合）→ 掷骰前阶段</summary>
        public static void StartTurn(GameContext gc, int seat)
        {
            var s = gc.State;
            s.CurrentSeat = seat;
            s.Phase = Phase.TurnStart;
            s.Pending = null;
            s.Turn = new TurnState { Seat = seat };
            gc.Emit(new TurnStartedEvent { Seat = seat });

            EffectEngine.Raise(gc, new TriggerContext { Trigger = TriggerType.OnTurnStart, Subject = seat });
            if (gc.IsOver) return;

            var p = gc.Player(seat);
            if (p.Bankrupt)
            {
                FinishTurn(gc);
                return;
            }
            if (p.JailTurns > 0)
            {
                p.JailTurns--;
                gc.Emit(new TurnSkippedEvent { Seat = seat, Reason = TurnSkipReason.Jailed });
                if (p.JailTurns == 0) gc.Emit(new ReleasedFromJailEvent { Seat = seat });
                FinishTurn(gc);
                return;
            }
            Await(gc, Phase.PreRoll);
        }

        /// <summary>落地结算完成后：购买决策 → 整理阶段 → 结束回合</summary>
        public static void AfterResolve(GameContext gc)
        {
            if (gc.IsOver) return;
            var s = gc.State;
            var seat = s.CurrentSeat;
            var p = gc.Player(seat);
            if (p.Bankrupt)
            {
                FinishTurn(gc);
                return;
            }

            var prop = s.PropertyAt(p.Position);
            if (prop != null && !prop.OwnerSeat.HasValue)
            {
                var price = Economy.BuyPrice(gc, seat, p.Position, dryRun: true);
                if (p.Cash >= price)
                {
                    s.Turn.PendingBuyTile = p.Position;
                    Await(gc, Phase.AwaitBuy);
                    return;
                }
            }
            ManageOrEnd(gc);
        }

        /// <summary>有可升级的地产就进入整理阶段，否则结束回合</summary>
        public static void ManageOrEnd(GameContext gc)
        {
            if (gc.IsOver) return;
            gc.State.Turn.PendingBuyTile = null;
            if (Economy.UpgradeOptions(gc, gc.State.CurrentSeat).Count > 0) Await(gc, Phase.Manage);
            else FinishTurn(gc);
        }

        /// <summary>回合结束：移除本回合有效的 Buff，切换到下一位存活玩家</summary>
        public static void FinishTurn(GameContext gc)
        {
            var s = gc.State;
            s.Phase = Phase.TurnEnd;
            s.Pending = null;
            foreach (var b in s.Buffs.ToArray())
                if (b.RemainingRounds == 0) gc.RemoveBuff(b);
            gc.Emit(new TurnEndedEvent { Seat = s.CurrentSeat });
            NextTurn(gc);
        }

        private static void NextTurn(GameContext gc)
        {
            var s = gc.State;
            if (s.AliveCount <= 1)
            {
                GameOver(gc, GameOverReason.LastSurvivor);
                return;
            }

            var n = s.Players.Count;
            var cur = s.CurrentSeat;
            var next = cur;
            var wrapped = false;
            do
            {
                next++;
                if (next >= n)
                {
                    next = 0;
                    wrapped = true;
                }
            } while (s.Players[next].Bankrupt);

            if (wrapped)
            {
                if (s.Round >= gc.Const.MaxRounds)
                {
                    GameOver(gc, GameOverReason.MaxRounds);
                    return;
                }
                s.Round++;
                gc.Emit(new RoundStartedEvent { Round = s.Round });
                RoundStart(gc);
                if (gc.IsOver) return;
                if (s.Players[next].Bankrupt) next = FirstAliveFrom(gc, next);
            }
            StartTurn(gc, next);
        }

        /// <summary>每轮开始：持续 N 轮的 Buff 计时 -1（到 0 移除）；对每位存活玩家触发 OnRoundStart</summary>
        private static void RoundStart(GameContext gc)
        {
            var s = gc.State;
            foreach (var b in s.Buffs.ToArray())
            {
                if (b.RemainingRounds <= 0) continue;
                b.RemainingRounds--;
                if (b.RemainingRounds == 0) gc.RemoveBuff(b);
            }
            foreach (var p in s.Players)
            {
                if (p.Bankrupt) continue;
                EffectEngine.Raise(gc, new TriggerContext { Trigger = TriggerType.OnRoundStart, Subject = p.Seat });
                if (gc.IsOver) return;
            }
        }

        private static int FirstAliveFrom(GameContext gc, int seat)
        {
            var n = gc.State.Players.Count;
            for (var i = 0; i < n; i++)
            {
                var s = (seat + i) % n;
                if (!gc.State.Players[s].Bankrupt) return s;
            }
            return seat;
        }

        /// <summary>进入需要玩家输入的阶段并产出 AwaitingInput（DeadlineMs 由服务器填写）</summary>
        public static void Await(GameContext gc, Phase phase)
        {
            var s = gc.State;
            s.Phase = phase;
            var options = BuildOptions(gc, s.CurrentSeat, phase);
            s.Pending = new PendingInput { Seat = s.CurrentSeat, Phase = phase, Options = options };
            gc.Emit(new AwaitingInputEvent { Seat = s.CurrentSeat, Phase = phase, Options = options });
        }

        public static AwaitOptions BuildOptions(GameContext gc, int seat, Phase phase)
        {
            var o = new AwaitOptions
            {
                Upgrades = new List<UpgradeOption>(), UsableCardInstanceIds = new List<int>(),
                SkillTargets = new List<TargetArgs>(), CardTargets = new List<CardTargetOption>(),
            };
            switch (phase)
            {
                case Phase.PreRoll:
                    o.SkillTargets = SkillUse.Targets(gc, seat);
                    o.CanUseSkill = o.SkillTargets.Count > 0;
                    foreach (var c in gc.Player(seat).Hand)
                    {
                        var targets = CardUse.Targets(gc, seat, c.InstanceId);
                        if (targets.Count == 0) continue;
                        o.UsableCardInstanceIds.Add(c.InstanceId);
                        o.CardTargets.Add(new CardTargetOption { InstanceId = c.InstanceId, Targets = targets });
                    }
                    break;
                case Phase.AwaitBuy:
                    o.BuyTileIndex = gc.State.Turn.PendingBuyTile;
                    o.BuyPrice = Economy.BuyPrice(gc, seat, gc.State.Turn.PendingBuyTile.Value, dryRun: true);
                    break;
                case Phase.Manage:
                    o.Upgrades = Economy.UpgradeOptions(gc, seat);
                    break;
            }
            return o;
        }

        /// <summary>对局结束：存活者按总资产（相同比现金、再比座位）排名，破产者按破产时的名次</summary>
        public static void GameOver(GameContext gc, GameOverReason reason)
        {
            var s = gc.State;
            if (s.Phase == Phase.GameOver) return;

            var alive = new List<PlayerState>();
            foreach (var p in s.Players)
                if (!p.Bankrupt) alive.Add(p);
            var assets = new Dictionary<int, int>();
            foreach (var p in s.Players) assets[p.Seat] = Economy.TotalAssets(gc, p.Seat);
            alive.Sort((a, b) =>
            {
                var c = assets[b.Seat].CompareTo(assets[a.Seat]);
                if (c != 0) return c;
                c = b.Cash.CompareTo(a.Cash);
                return c != 0 ? c : a.Seat.CompareTo(b.Seat);
            });
            for (var i = 0; i < alive.Count; i++) alive[i].Rank = i + 1;

            var rankings = new List<RankEntry>();
            foreach (var p in s.Players)
            {
                rankings.Add(new RankEntry
                {
                    Seat = p.Seat, Rank = p.Rank ?? 0, TotalAssets = assets[p.Seat], Cash = p.Cash, BankruptRound = p.BankruptRound,
                });
            }
            rankings.Sort((a, b) => a.Rank.CompareTo(b.Rank));

            s.Phase = Phase.GameOver;
            s.Pending = null;
            s.EndReason = reason;
            s.Rankings = rankings;
            gc.Emit(new GameOverEvent { Reason = reason, Rankings = rankings, TotalRounds = s.Round });
        }
    }
}
