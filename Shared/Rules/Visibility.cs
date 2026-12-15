using System.Collections.Generic;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>
    /// 事件和快照脱敏（Architecture.md §4）：手牌内容、抽到的手牌卡、等待输入的选项只对本人可见。
    /// 脱敏不修改原事件（返回副本），seq 不变。
    /// </summary>
    public static class Visibility
    {
        public static GameEvent Redact(GameEvent e, int viewerSeat)
        {
            switch (e)
            {
                case CardDrawnEvent d when d.ToHand && d.Seat != viewerSeat:
                    return new CardDrawnEvent { Seq = d.Seq, Seat = d.Seat, Deck = d.Deck, CardId = null, ToHand = true };
                case CardAddedToHandEvent a when a.Seat != viewerSeat:
                    return new CardAddedToHandEvent { Seq = a.Seq, Seat = a.Seat, InstanceId = null, CardId = null, HandCount = a.HandCount };
                case AwaitingInputEvent w when w.Seat != viewerSeat && w.Options != null:
                    return new AwaitingInputEvent { Seq = w.Seq, Seat = w.Seat, Phase = w.Phase, DeadlineMs = w.DeadlineMs, Options = null };
                default:
                    return e;
            }
        }

        public static List<GameEvent> RedactAll(IEnumerable<GameEvent> events, int viewerSeat)
        {
            var list = new List<GameEvent>();
            foreach (var e in events) list.Add(Redact(e, viewerSeat));
            return list;
        }

        /// <summary>按观看者生成快照（deadlineMs 由服务器填写）</summary>
        public static GameSnapshot Snapshot(GameState s, int viewerSeat, long deadlineMs = 0)
        {
            var snap = new GameSnapshot
            {
                GameId = s.GameId,
                MapId = s.MapId,
                Seq = s.LastSeq,
                Round = s.Round,
                CurrentSeat = s.CurrentSeat,
                Phase = s.Phase,
                Players = new List<PlayerSnapshot>(),
                Properties = new List<PropertySnapshot>(),
                ChanceDeckCount = s.ChanceDeck.DrawPile.Count,
                FateDeckCount = s.FateDeck.DrawPile.Count,
                UpgradedThisTurn = new List<int>(s.Turn.UpgradedTiles),
                ViewerSeat = viewerSeat,
            };

            if (s.Pending != null)
            {
                snap.Pending = new PendingSnapshot
                {
                    Seat = s.Pending.Seat,
                    Phase = s.Pending.Phase,
                    DeadlineMs = deadlineMs,
                    Options = s.Pending.Seat == viewerSeat ? s.Pending.Options : null,
                };
            }

            foreach (var p in s.Players)
            {
                var ps = new PlayerSnapshot
                {
                    Seat = p.Seat, PlayerId = p.PlayerId, Nickname = p.Nickname, IsAI = p.IsAI, CharacterId = p.CharacterId,
                    Cash = p.Cash, Position = p.Position, JailTurns = p.JailTurns, HandCount = p.Hand.Count,
                    ActiveSkillUsed = p.ActiveSkillUses > 0, Bankrupt = p.Bankrupt, Rank = p.Rank, Hosted = p.Hosted, Online = p.Online,
                    Buffs = new List<BuffSnapshot>(),
                };
                if (p.Seat == viewerSeat)
                {
                    ps.Hand = new List<HandCard>();
                    foreach (var c in p.Hand) ps.Hand.Add(new HandCard { InstanceId = c.InstanceId, CardId = c.CardId });
                }
                foreach (var b in s.Buffs)
                    if (b.TargetSeat == p.Seat) ps.Buffs.Add(ToSnapshot(b));
                snap.Players.Add(ps);
            }

            foreach (var prop in s.Properties)
            {
                var pr = new PropertySnapshot { TileIndex = prop.TileIndex, OwnerSeat = prop.OwnerSeat, Level = prop.Level, Buffs = new List<BuffSnapshot>() };
                foreach (var b in s.Buffs)
                    if (b.TileIndex == prop.TileIndex) pr.Buffs.Add(ToSnapshot(b));
                snap.Properties.Add(pr);
            }
            return snap;
        }

        private static BuffSnapshot ToSnapshot(BuffInstance b)
            => new BuffSnapshot { BuffInstanceId = b.InstanceId, BuffId = b.BuffId, RemainingRounds = b.RemainingRounds };
    }
}
