using System.Collections.Generic;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Rules.AI
{
    /// <summary>
    /// AI 看到的对局：某个座位的脱敏视图（与快照同源）。
    /// 内部转换成一个“只含公开信息 + 本人手牌”的 GameState，这样 AI 可以复用 Economy 和目标枚举。
    /// 对手的手牌、牌堆顺序都不在里面，AI 不能偷看。
    /// </summary>
    public sealed class GameView
    {
        public int ViewerSeat { get; private set; }
        /// <summary>脱敏后的状态（只读使用）</summary>
        public GameState State { get; private set; }

        /// <summary>服务器 / Simulator：从完整状态生成某个座位的视图</summary>
        public static GameView Create(GameState full, int viewerSeat)
            => FromSnapshot(Visibility.Snapshot(full, viewerSeat));

        /// <summary>BotClient / 客户端：从收到的快照生成视图</summary>
        public static GameView FromSnapshot(GameSnapshot snap)
        {
            var s = new GameState
            {
                GameId = snap.GameId,
                MapId = snap.MapId,
                LastSeq = snap.Seq,
                Round = snap.Round,
                CurrentSeat = snap.CurrentSeat,
                Phase = snap.Phase,
            };

            foreach (var ps in snap.Players)
            {
                var p = new PlayerState
                {
                    Seat = ps.Seat, PlayerId = ps.PlayerId, Nickname = ps.Nickname, IsAI = ps.IsAI, CharacterId = ps.CharacterId,
                    Cash = ps.Cash, Position = ps.Position, JailTurns = ps.JailTurns, ActiveSkillUses = ps.ActiveSkillUsed ? 1 : 0,
                    Bankrupt = ps.Bankrupt, Rank = ps.Rank, Hosted = ps.Hosted, Online = ps.Online,
                };
                if (ps.Hand != null)
                    foreach (var h in ps.Hand) p.Hand.Add(new CardInstance { InstanceId = h.InstanceId, CardId = h.CardId });
                if (ps.Buffs != null)
                    foreach (var b in ps.Buffs) s.Buffs.Add(ToBuff(b, ps.Seat, null));
                s.Players.Add(p);
            }

            foreach (var pr in snap.Properties)
            {
                s.Properties.Add(new PropertyState { TileIndex = pr.TileIndex, OwnerSeat = pr.OwnerSeat, Level = pr.Level });
                if (pr.Buffs != null)
                    foreach (var b in pr.Buffs) s.Buffs.Add(ToBuff(b, null, pr.TileIndex));
            }

            s.Turn = new TurnState { Seat = snap.CurrentSeat };
            if (snap.UpgradedThisTurn != null) s.Turn.UpgradedTiles.AddRange(snap.UpgradedThisTurn);
            if (snap.Pending != null)
            {
                s.Pending = new PendingInput { Seat = snap.Pending.Seat, Phase = snap.Pending.Phase, Options = snap.Pending.Options };
                if (snap.Pending.Phase == Phase.AwaitBuy && snap.Pending.Seat == snap.ViewerSeat)
                    s.Turn.PendingBuyTile = snap.Pending.Options?.BuyTileIndex ?? s.Players[snap.ViewerSeat].Position;
            }

            return new GameView { ViewerSeat = snap.ViewerSeat, State = s };
        }

        private static BuffInstance ToBuff(BuffSnapshot b, int? seat, int? tile)
            => new BuffInstance
            {
                InstanceId = b.BuffInstanceId, BuffId = b.BuffId, TargetSeat = seat, TileIndex = tile,
                RemainingRounds = b.RemainingRounds, SourceSeat = seat ?? -1,
            };
    }

    /// <summary>
    /// AI 决策接口（Architecture.md §6）。纯函数：同样的输入得到同样的输出（需要随机时使用传入的 IRandom），
    /// 毫秒级返回，没有副作用。复用在：服务器超时/掉线托管、Simulator、BotClient、匹配补位。
    /// </summary>
    public interface IPlayerAgent
    {
        Intent Decide(GameView view, PendingInput pending, IRandom random);
    }
}
