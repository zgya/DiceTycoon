using System;
using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;

namespace DiceTycoon.Shared.Client
{
    /// <summary>
    /// 客户端场面模型：从 GameStartedEvent（或重连快照）开始，按 seq 逐条应用收到的（已脱敏）事件，
    /// 始终维护一份与服务器 Visibility.Snapshot(state, 本座位) 完全相同的快照。
    /// 这里只“记账”（事件里已经给出的结果），不运行任何规则：金额、位置、名次全部来自事件。
    /// 用于 BotClient（重建 GameView 交给 AI 决策）和 Unity 客户端（界面数据源）。
    /// </summary>
    public sealed class ClientGame
    {
        private sealed class Buff
        {
            public int InstanceId;
            public string BuffId;
            public int? Seat;
            public int? Tile;
            public int Remaining;
        }

        private readonly Tables _tables;
        private readonly List<Buff> _buffs = new List<Buff>();

        public int ViewerSeat { get; }

        /// <summary>当前快照（与服务器按本座位生成的快照一致）。只读使用</summary>
        public GameSnapshot Snapshot { get; private set; }

        public bool Started => Snapshot != null;
        public long LastSeq => Snapshot?.Seq ?? 0;
        public PendingSnapshot Pending => Snapshot?.Pending;
        public bool IsOver => Snapshot != null && Snapshot.Phase == Phase.GameOver;

        /// <summary>开局用：等待第一条 GameStartedEvent</summary>
        public ClientGame(Tables tables, int viewerSeat)
        {
            _tables = tables ?? throw new ArgumentNullException(nameof(tables));
            ViewerSeat = viewerSeat;
        }

        /// <summary>重连用：从服务器下发的快照继续</summary>
        public static ClientGame FromSnapshot(Tables tables, GameSnapshot snap)
        {
            if (snap == null) throw new ArgumentNullException(nameof(snap));
            var g = new ClientGame(tables, snap.ViewerSeat) { Snapshot = snap };
            var seen = new HashSet<int>();
            foreach (var p in snap.Players)
                if (p.Buffs != null)
                    foreach (var b in p.Buffs)
                        if (seen.Add(b.BuffInstanceId)) g._buffs.Add(new Buff { InstanceId = b.BuffInstanceId, BuffId = b.BuffId, Seat = p.Seat, Remaining = b.RemainingRounds });
            foreach (var pr in snap.Properties)
                if (pr.Buffs != null)
                    foreach (var b in pr.Buffs)
                    {
                        var existing = g._buffs.Find(x => x.InstanceId == b.BuffInstanceId);
                        if (existing != null) existing.Tile = pr.TileIndex;
                        else g._buffs.Add(new Buff { InstanceId = b.BuffInstanceId, BuffId = b.BuffId, Tile = pr.TileIndex, Remaining = b.RemainingRounds });
                    }
            // Buff 实例 ID 按添加顺序递增，与服务器内部顺序一致
            g._buffs.Sort((a, b) => a.InstanceId.CompareTo(b.InstanceId));
            g.RebuildBuffs();
            return g;
        }

        /// <summary>给 AI 决策用的视图</summary>
        public GameView ToView()
        {
            if (Snapshot == null) throw new InvalidOperationException("对局尚未开始");
            return GameView.FromSnapshot(Snapshot);
        }

        // ==================== 展示用的数值（界面显示，不影响任何结果） ====================

        /// <summary>只读查询不会用到随机数；万一用到说明调用错了</summary>
        private sealed class NoRandom : IRandom
        {
            public int Next(int minInclusive, int maxExclusive) => throw new InvalidOperationException("展示查询不应使用随机数");
        }

        private GameEngine _displayEngine;
        private GameEngine DisplayEngine => _displayEngine ?? (_displayEngine = new GameEngine(_tables, new NoRandom()));

        /// <summary>
        /// 各座位的总资产（现金 + 地产价值），与服务器结算排名用的是同一个公式（Economy.TotalAssets）。
        /// 只在场面变化时调用：每次都会从快照生成一份视图。
        /// </summary>
        public int[] TotalAssetsAll()
        {
            var state = ToView().State;
            var result = new int[state.Players.Count];
            for (var i = 0; i < result.Length; i++) result[i] = DisplayEngine.GetTotalAssets(state, i);
            return result;
        }

        /// <summary>
        /// 地产当前的基础租金（含垄断倍率、车站数量，未计 Buff/技能等效果修正）；无主地产返回 0。
        /// 用于格子详情展示，实际收租以服务器的 RentPaid 为准。
        /// </summary>
        public int DisplayRent(int tileIndex)
        {
            var gc = DisplayEngine.CreateContext(ToView().State);
            var prop = gc.State.PropertyAt(tileIndex);
            return prop == null ? 0 : gc.RoundMoney(Economy.BaseRent(gc, prop));
        }

        public void ApplyAll(IEnumerable<GameEvent> events)
        {
            foreach (var e in events) Apply(e);
        }

        /// <summary>应用一条事件。seq 不大于当前的旧事件直接忽略；出现缺口抛出异常（调用方应走重连）</summary>
        public void Apply(GameEvent e)
        {
            if (e == null) throw new ArgumentNullException(nameof(e));
            if (Snapshot == null)
            {
                if (!(e is GameStartedEvent started)) throw new InvalidOperationException($"第一条事件必须是 GameStarted，收到 {e.GetType().Name}");
                Init(started);
                return;
            }
            if (e.Seq <= Snapshot.Seq) return;
            if (e.Seq != Snapshot.Seq + 1) throw new InvalidOperationException($"事件 seq 不连续：当前 {Snapshot.Seq}，收到 {e.Seq}");
            Snapshot.Seq = e.Seq;

            var s = Snapshot;
            // 除托管 / 连接变化外，任何事件都意味着上一次等待输入已经结束
            if (!(e is AwaitingInputEvent) && !(e is HostingChangedEvent) && !(e is ConnectionChangedEvent)) s.Pending = null;

            switch (e)
            {
                case RoundStartedEvent r:
                    s.Round = r.Round;
                    foreach (var b in _buffs)
                        if (b.Remaining > 0) b.Remaining--;
                    RebuildBuffs();
                    break;
                case TurnStartedEvent t:
                    s.CurrentSeat = t.Seat;
                    s.Phase = Phase.TurnStart;
                    s.UpgradedThisTurn.Clear();
                    break;
                case TurnSkippedEvent ts:
                    Player(ts.Seat).JailTurns--;
                    break;
                case AwaitingInputEvent w:
                    s.Phase = w.Phase;
                    s.Pending = new PendingSnapshot
                    {
                        Seat = w.Seat, Phase = w.Phase, DeadlineMs = w.DeadlineMs,
                        Options = w.Seat == ViewerSeat ? w.Options : null,
                    };
                    break;
                case TurnEndedEvent _:
                    s.Phase = Phase.TurnEnd;
                    break;
                case GameOverEvent over:
                    s.Phase = Phase.GameOver;
                    if (over.Rankings != null)
                        foreach (var r in over.Rankings)
                            if (r.Rank > 0) Player(r.Seat).Rank = r.Rank;
                    break;
                case DiceRolledEvent _:
                    s.Phase = Phase.Resolving;
                    break;
                case PlayerMovedEvent m:
                    Player(m.Seat).Position = m.To;
                    break;
                case SentToJailEvent j:
                    Player(j.Seat).JailTurns = j.JailTurns;
                    break;
                case ReleasedFromJailEvent rel:
                    Player(rel.Seat).JailTurns = 0;
                    break;
                case MoneyChangedEvent money:
                    Player(money.Seat).Cash = money.Cash;
                    break;
                case PropertyBoughtEvent bought:
                    Property(bought.TileIndex).OwnerSeat = bought.Seat;
                    break;
                case PropertyUpgradedEvent up:
                    Property(up.TileIndex).Level = up.Level;
                    // 付费升级计入“本回合已升级”（与规则一致：免费升级不占用本回合的升级机会）
                    if (up.Cost > 0) s.UpgradedThisTurn.Add(up.TileIndex);
                    break;
                case PropertyDowngradedEvent down:
                    Property(down.TileIndex).Level = down.Level;
                    break;
                case PropertyOwnerChangedEvent owner:
                {
                    var prop = Property(owner.TileIndex);
                    prop.OwnerSeat = owner.ToSeat;
                    if (!owner.ToSeat.HasValue) prop.Level = 0;
                    break;
                }
                case CardDrawnEvent drawn:
                    if (drawn.Deck == DeckType.Chance) s.ChanceDeckCount--;
                    else s.FateDeckCount--;
                    break;
                case DeckReshuffledEvent reshuffled:
                    if (reshuffled.Deck == DeckType.Chance) s.ChanceDeckCount = reshuffled.Count;
                    else s.FateDeckCount = reshuffled.Count;
                    break;
                case CardAddedToHandEvent added:
                {
                    var p = Player(added.Seat);
                    if (added.Seat == ViewerSeat && added.InstanceId.HasValue)
                        p.Hand.Add(new HandCard { InstanceId = added.InstanceId.Value, CardId = added.CardId });
                    p.HandCount = added.HandCount;
                    break;
                }
                case CardUsedEvent used:
                    if (used.Seat == ViewerSeat) Player(used.Seat).Hand.RemoveAll(c => c.InstanceId == used.InstanceId);
                    break;
                case CardDiscardedEvent discarded:
                {
                    var p = Player(discarded.Seat);
                    // Used：已在 CardUsed 中移除；HandFull：新抽到的牌没有进入手牌
                    if (discarded.Seat == ViewerSeat && discarded.Reason != CardDiscardReason.Used && discarded.Reason != CardDiscardReason.HandFull)
                    {
                        var index = p.Hand.FindIndex(c => c.CardId == discarded.CardId);
                        if (index >= 0) p.Hand.RemoveAt(index);
                    }
                    p.HandCount = discarded.HandCount;
                    break;
                }
                case SkillUsedEvent skill:
                    Player(skill.Seat).ActiveSkillUsed = true;
                    break;
                case BuffAddedEvent ba:
                    _buffs.Add(new Buff { InstanceId = ba.BuffInstanceId, BuffId = ba.BuffId, Seat = ba.TargetSeat, Tile = ba.TileIndex, Remaining = ba.Rounds });
                    RebuildBuffs();
                    break;
                case BuffRemovedEvent br:
                    _buffs.RemoveAll(b => b.InstanceId == br.BuffInstanceId);
                    RebuildBuffs();
                    break;
                case PlayerBankruptEvent bankrupt:
                {
                    var p = Player(bankrupt.Seat);
                    p.Bankrupt = true;
                    p.Rank = bankrupt.Rank;
                    p.JailTurns = 0;
                    break;
                }
                case HostingChangedEvent h:
                    Player(h.Seat).Hosted = h.Hosted;
                    break;
                case ConnectionChangedEvent c:
                    Player(c.Seat).Online = c.Online;
                    break;
                // 其余事件（PassedStart、RentPaid、RentWaived、MonopolyChanged、EffectApplied、AutoSellStarted、GameStarted 重复）只用于表现
            }
        }

        private void Init(GameStartedEvent e)
        {
            if (e.Seq != 1) throw new InvalidOperationException($"GameStarted 的 seq 应为 1，收到 {e.Seq}");
            var map = MapInfo.Build(_tables, e.MapId);
            var snap = new GameSnapshot
            {
                GameId = e.GameId,
                MapId = e.MapId,
                Seq = e.Seq,
                Round = 0,
                CurrentSeat = 0,
                Phase = Phase.TurnStart,
                Players = new List<PlayerSnapshot>(),
                Properties = new List<PropertySnapshot>(),
                ChanceDeckCount = e.ChanceDeckCount,
                FateDeckCount = e.FateDeckCount,
                UpgradedThisTurn = new List<int>(),
                ViewerSeat = ViewerSeat,
            };
            foreach (var p in e.Players)
            {
                snap.Players.Add(new PlayerSnapshot
                {
                    Seat = p.Seat, PlayerId = p.PlayerId, Nickname = p.Nickname, IsAI = p.IsAI, CharacterId = p.CharacterId,
                    Cash = e.InitialCash, Position = map.StartIndex, Online = true,
                    Hand = p.Seat == ViewerSeat ? new List<HandCard>() : null,
                    Buffs = new List<BuffSnapshot>(),
                });
            }
            foreach (var t in map.PropertyTiles)
                snap.Properties.Add(new PropertySnapshot { TileIndex = t, Buffs = new List<BuffSnapshot>() });
            Snapshot = snap;
        }

        private PlayerSnapshot Player(int seat) => Snapshot.Players[seat];

        private PropertySnapshot Property(int tileIndex)
        {
            var prop = Snapshot.Properties.Find(p => p.TileIndex == tileIndex);
            if (prop == null) throw new InvalidOperationException($"格子 {tileIndex} 不是地产");
            return prop;
        }

        /// <summary>按 Visibility.Snapshot 的方式把 Buff 分到玩家和地产上</summary>
        private void RebuildBuffs()
        {
            foreach (var p in Snapshot.Players)
            {
                p.Buffs = new List<BuffSnapshot>();
                foreach (var b in _buffs)
                    if (b.Seat == p.Seat) p.Buffs.Add(ToSnapshot(b));
            }
            foreach (var pr in Snapshot.Properties)
            {
                pr.Buffs = new List<BuffSnapshot>();
                foreach (var b in _buffs)
                    if (b.Tile == pr.TileIndex) pr.Buffs.Add(ToSnapshot(b));
            }
        }

        private static BuffSnapshot ToSnapshot(Buff b)
            => new BuffSnapshot { BuffInstanceId = b.InstanceId, BuffId = b.BuffId, RemainingRounds = b.Remaining };
    }
}
