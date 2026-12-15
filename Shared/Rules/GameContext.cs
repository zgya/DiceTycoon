using System;
using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules.Effects;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>
    /// 一次引擎调用（Start / Apply）的执行上下文：持有状态、配表、随机数和本次产出的事件。
    /// 所有改变状态的操作都在这里，并且都会产出对应的 GameEvent。效果实现只能通过这里修改状态。
    /// </summary>
    public sealed class GameContext
    {
        /// <summary>落地结算的最大嵌套层数（卡牌移动后再落地……），防止配表写出死循环</summary>
        private const int MaxLandDepth = 8;

        private int _landDepth;

        public Tables Tables { get; }
        public IRandom Random { get; }
        public GameState State { get; }
        public MapInfo Map { get; }
        public List<GameEvent> Events { get; }

        public GameContext(Tables tables, IRandom random, GameState state, MapInfo map, List<GameEvent> events)
        {
            Tables = tables;
            Random = random;
            State = state;
            Map = map;
            Events = events ?? new List<GameEvent>();
        }

        public TbConstant Const => Tables.TbConstant;
        public bool IsOver => State.Phase == Phase.GameOver;

        // ==================== 事件 ====================

        /// <summary>分配 seq 并记录事件</summary>
        public void Emit(GameEvent e)
        {
            e.Seq = ++State.LastSeq;
            Events.Add(e);
        }

        /// <summary>效果修正类事件（客户端飘字用）；试算时不产出</summary>
        public void EmitEffect(TriggerContext ctx, string effectType, int value)
        {
            if (ctx.DryRun) return;
            Emit(new EffectAppliedEvent
            {
                SourceKind = ctx.SourceKind,
                SourceId = ctx.SourceId,
                EffectType = effectType,
                OwnerSeat = ctx.Owner,
                TargetSeats = new List<int> { ctx.Subject },
                TileIndex = ctx.TileIndex,
                Value = value,
                TextKey = "effect." + ctx.SourceId,
            });
        }

        /// <summary>金额在最后一步四舍五入到 MoneyRounding（10）</summary>
        public int RoundMoney(double amount)
        {
            var unit = Math.Max(1, Const.MoneyRounding);
            return (int)(Math.Round(amount / unit, MidpointRounding.AwayFromZero) * unit);
        }

        public PlayerState Player(int seat) => State.Players[seat];

        public PropertyDef PropertyDef(int tileIndex) => Map.PropertyByTile[tileIndex];

        // ==================== 金钱 ====================

        public void Gain(int seat, int amount, MoneyReason reason)
        {
            if (amount <= 0 || IsOver) return;
            var p = Player(seat);
            if (p.Bankrupt) return;
            p.Cash += amount;
            Emit(new MoneyChangedEvent { Seat = seat, Delta = amount, Cash = p.Cash, Reason = reason });
        }

        /// <summary>
        /// 付钱给债主（null = 银行）。现金不够时自动变卖；仍然不够就破产，剩余现金全部交给债主。
        /// 返回实际支付的金额。
        /// </summary>
        public int Pay(int payer, int? creditor, int amount, MoneyReason reason)
        {
            if (amount <= 0 || IsOver) return 0;
            var p = Player(payer);
            if (p.Bankrupt) return 0;
            if (creditor.HasValue && Player(creditor.Value).Bankrupt) creditor = null;

            if (p.Cash < amount)
            {
                Emit(new AutoSellStartedEvent { Seat = payer, Needed = amount - p.Cash });
                Economy.AutoSell(this, payer, amount);
            }

            if (p.Cash >= amount)
            {
                p.Cash -= amount;
                Emit(new MoneyChangedEvent { Seat = payer, Delta = -amount, Cash = p.Cash, Reason = reason });
                if (creditor.HasValue) Gain(creditor.Value, amount, reason);
                return amount;
            }

            // 破产：剩余现金全部交给债主
            var paid = p.Cash;
            if (paid > 0)
            {
                p.Cash = 0;
                Emit(new MoneyChangedEvent { Seat = payer, Delta = -paid, Cash = 0, Reason = MoneyReason.Bankrupt });
                if (creditor.HasValue) Gain(creditor.Value, paid, MoneyReason.Bankrupt);
            }
            Economy.Bankrupt(this, payer, creditor);
            return paid;
        }

        // ==================== 移动 ====================

        /// <summary>逐格移动：正数向前（经过起点领奖励），负数后退（不领奖励）；然后落地结算</summary>
        public void MoveSteps(int seat, int steps)
        {
            var p = Player(seat);
            if (p.Bankrupt || IsOver) return;
            var from = p.Position;
            var path = new List<int>();
            var passes = 0;
            var n = Map.TileCount;
            var pos = from;
            for (var i = 0; i < Math.Abs(steps); i++)
            {
                pos = steps > 0 ? (pos + 1) % n : (pos - 1 + n) % n;
                path.Add(pos);
                if (steps > 0 && pos == Map.StartIndex) passes++;
            }
            p.Position = pos;
            if (steps != 0)
            {
                Emit(new PlayerMovedEvent
                {
                    Seat = seat, From = from, Path = path, To = pos,
                    Kind = steps > 0 ? MoveKind.Walk : MoveKind.Backward,
                });
            }
            for (var i = 0; i < passes && !p.Bankrupt && !IsOver; i++) PassStart(seat);
            Land(seat);
        }

        /// <summary>向前走到指定格子（已经在该格时原地落地）</summary>
        public void MoveForwardTo(int seat, int tileIndex)
        {
            var n = Map.TileCount;
            var steps = (tileIndex - Player(seat).Position + n) % n;
            MoveSteps(seat, steps);
        }

        /// <summary>经过或停在起点：触发 OnPassStart（可修改奖励、可取消）后发奖励</summary>
        public void PassStart(int seat)
        {
            var ctx = new TriggerContext
            {
                Trigger = TriggerType.OnPassStart,
                Subject = seat,
                Amount = Const.PassStartReward,
            };
            EffectEngine.Raise(this, ctx);
            if (ctx.Cancelled || IsOver) return;
            var reward = RoundMoney(ctx.Amount);
            Emit(new PassedStartEvent { Seat = seat, Reward = reward });
            Gain(seat, reward, MoneyReason.StartReward);
        }

        /// <summary>落地结算：交租 → OnLand（地块规则、玩家被动和 Buff）</summary>
        public void Land(int seat)
        {
            var p = Player(seat);
            if (p.Bankrupt || IsOver || _landDepth >= MaxLandDepth) return;
            _landDepth++;
            try
            {
                var tile = p.Position;
                var prop = State.PropertyAt(tile);
                if (prop != null && prop.OwnerSeat.HasValue && prop.OwnerSeat.Value != seat)
                {
                    Economy.CollectRent(this, seat, tile);
                    if (p.Bankrupt || IsOver) return;
                }

                var ctx = new TriggerContext
                {
                    Trigger = TriggerType.OnLand,
                    Subject = seat,
                    TileIndex = tile,
                };
                EffectEngine.Raise(this, ctx);
            }
            finally
            {
                _landDepth--;
            }
        }

        /// <summary>送往拘留所：触发 OnBeforeSentToJail（可取消），否则传送并设置跳过回合数（不经过起点）</summary>
        public void SendToJail(int seat)
        {
            var p = Player(seat);
            if (p.Bankrupt || IsOver) return;
            var ctx = new TriggerContext { Trigger = TriggerType.OnBeforeSentToJail, Subject = seat };
            EffectEngine.Raise(this, ctx);
            if (ctx.Cancelled || IsOver) return;

            var from = p.Position;
            p.Position = Map.JailIndex;
            p.JailTurns = Const.JailSkipTurns;
            Emit(new PlayerMovedEvent
            {
                Seat = seat, From = from, Path = new List<int> { Map.JailIndex }, To = Map.JailIndex, Kind = MoveKind.Teleport,
            });
            Emit(new SentToJailEvent { Seat = seat, JailTurns = p.JailTurns });
        }

        // ==================== 卡牌 ====================

        /// <summary>从牌堆抽 1 张：即时卡立即生效后进入弃牌堆；手牌卡进入手牌（满了直接丢弃）</summary>
        public void DrawCard(int seat, DeckType deckType)
        {
            var p = Player(seat);
            if (p.Bankrupt || IsOver) return;
            var deck = State.Deck(deckType);
            if (deck.DrawPile.Count == 0)
            {
                if (deck.DiscardPile.Count == 0) return; // 所有牌都在手牌中
                deck.DrawPile.AddRange(deck.DiscardPile);
                deck.DiscardPile.Clear();
                Shuffle(deck.DrawPile);
                Emit(new DeckReshuffledEvent { Deck = deckType, Count = deck.DrawPile.Count });
            }

            var cardId = deck.DrawPile[0];
            deck.DrawPile.RemoveAt(0);
            var card = Tables.TbCard.Get(cardId);

            if (card.UseMode == CardUseMode.Instant)
            {
                Emit(new CardDrawnEvent { Seat = seat, Deck = deckType, CardId = cardId, ToHand = false });
                try
                {
                    var ctx = new TriggerContext { Trigger = TriggerType.OnDraw, Subject = seat };
                    EffectEngine.ExecuteRules(this, ctx, EffectSourceKind.Card, cardId, seat, card.Rules);
                }
                finally
                {
                    deck.DiscardPile.Add(cardId);
                }
                return;
            }

            if (p.Hand.Count >= Const.HandLimit)
            {
                Emit(new CardDrawnEvent { Seat = seat, Deck = deckType, CardId = cardId, ToHand = false });
                deck.DiscardPile.Add(cardId);
                Emit(new CardDiscardedEvent { Seat = seat, CardId = cardId, Reason = CardDiscardReason.HandFull, HandCount = p.Hand.Count });
                return;
            }

            var inst = new CardInstance { InstanceId = State.NextCardInstanceId++, CardId = cardId };
            p.Hand.Add(inst);
            Emit(new CardDrawnEvent { Seat = seat, Deck = deckType, CardId = cardId, ToHand = true });
            Emit(new CardAddedToHandEvent { Seat = seat, InstanceId = inst.InstanceId, CardId = cardId, HandCount = p.Hand.Count });
        }

        /// <summary>手牌离开手牌进入弃牌堆</summary>
        public void DiscardFromHand(int seat, CardInstance inst, CardDiscardReason reason)
        {
            var p = Player(seat);
            if (!p.Hand.Remove(inst)) return;
            var card = Tables.TbCard.Get(inst.CardId);
            State.Deck(card.Deck).DiscardPile.Add(inst.CardId);
            Emit(new CardDiscardedEvent { Seat = seat, CardId = inst.CardId, Reason = reason, HandCount = p.Hand.Count });
        }

        /// <summary>Fisher–Yates 洗牌，随机数来自 IRandom</summary>
        public void Shuffle<T>(List<T> list)
        {
            for (var i = list.Count - 1; i > 0; i--)
            {
                var j = Random.Next(0, i + 1);
                var t = list[i];
                list[i] = list[j];
                list[j] = t;
            }
        }

        // ==================== Buff ====================

        public void AddBuff(string buffId, int rounds, int? targetSeat, int? tileIndex, int sourceSeat)
        {
            var def = Tables.TbBuff.Get(buffId);
            var existing = State.Buffs.Find(b => b.BuffId == buffId && b.TargetSeat == targetSeat && b.TileIndex == tileIndex);
            if (existing != null)
            {
                if (def.Stack == BuffStack.Ignore) return;
                if (def.Stack == BuffStack.Refresh) RemoveBuff(existing);
            }
            var buff = new BuffInstance
            {
                InstanceId = State.NextBuffInstanceId++,
                BuffId = buffId,
                TargetSeat = targetSeat,
                TileIndex = tileIndex,
                RemainingRounds = Math.Max(0, rounds),
                SourceSeat = sourceSeat,
            };
            State.Buffs.Add(buff);
            Emit(new BuffAddedEvent
            {
                BuffInstanceId = buff.InstanceId, BuffId = buffId, TargetSeat = targetSeat, TileIndex = tileIndex, Rounds = buff.RemainingRounds,
            });
        }

        public void RemoveBuff(BuffInstance buff)
        {
            if (!State.Buffs.Remove(buff)) return;
            Emit(new BuffRemovedEvent { BuffInstanceId = buff.InstanceId, BuffId = buff.BuffId, TargetSeat = buff.TargetSeat, TileIndex = buff.TileIndex });
        }

        // ==================== 地产 ====================

        /// <summary>
        /// 改变地产主人，并产出色组垄断变化事件。归还银行时等级清零、地产上的 Buff 移除。
        /// reason 为 null 时不产出 PropertyOwnerChanged（从银行购买时由调用方产出 PropertyBought）。
        /// </summary>
        public void SetOwner(int tileIndex, int? newOwner, OwnerChangeReason? reason, int amount)
        {
            var prop = State.PropertyAt(tileIndex);
            var def = PropertyDef(tileIndex);
            var oldOwner = prop.OwnerSeat;
            var group = def.ColorGroupId;
            var oldHad = oldOwner.HasValue && group.HasValue && Economy.HasMonopoly(this, oldOwner.Value, group.Value);
            var newHad = newOwner.HasValue && group.HasValue && Economy.HasMonopoly(this, newOwner.Value, group.Value);

            prop.OwnerSeat = newOwner;
            if (!newOwner.HasValue)
            {
                prop.Level = 0;
                foreach (var b in State.Buffs.ToArray())
                    if (b.TileIndex == tileIndex) RemoveBuff(b);
            }

            if (reason.HasValue)
            {
                Emit(new PropertyOwnerChangedEvent
                {
                    TileIndex = tileIndex, FromSeat = oldOwner, ToSeat = newOwner, Reason = reason.Value, Amount = amount,
                });
            }

            if (!group.HasValue) return;
            if (oldHad && !Economy.HasMonopoly(this, oldOwner.Value, group.Value))
                Emit(new MonopolyChangedEvent { Seat = oldOwner.Value, ColorGroupId = group.Value, Gained = false });
            if (newOwner.HasValue && !newHad && Economy.HasMonopoly(this, newOwner.Value, group.Value))
                Emit(new MonopolyChangedEvent { Seat = newOwner.Value, ColorGroupId = group.Value, Gained = true });
        }
    }
}
