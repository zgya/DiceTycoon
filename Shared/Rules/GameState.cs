using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>
    /// 一局的完整状态（只在服务器 / Simulator 中存在完整版本）。
    /// 由 GameEngine 原地修改；客户端只能看到 Visibility 脱敏后的快照。
    /// </summary>
    public sealed class GameState
    {
        public string GameId { get; set; }
        public int MapId { get; set; }
        /// <summary>最后一个事件的 seq；下一个事件为 LastSeq + 1</summary>
        public long LastSeq { get; set; }
        /// <summary>当前轮数，从 1 开始</summary>
        public int Round { get; set; }
        public int CurrentSeat { get; set; }
        public Phase Phase { get; set; }
        public List<PlayerState> Players { get; set; } = new List<PlayerState>();
        /// <summary>全部地产（含车站），按格子编号升序</summary>
        public List<PropertyState> Properties { get; set; } = new List<PropertyState>();
        public DeckState ChanceDeck { get; set; } = new DeckState { Deck = DeckType.Chance };
        public DeckState FateDeck { get; set; } = new DeckState { Deck = DeckType.Fate };
        /// <summary>场上全部 Buff（玩家身上的和地产上的）</summary>
        public List<BuffInstance> Buffs { get; set; } = new List<BuffInstance>();
        /// <summary>当前回合的临时状态</summary>
        public TurnState Turn { get; set; } = new TurnState();
        /// <summary>正在等待的玩家输入；对局结束时为 null</summary>
        public PendingInput Pending { get; set; }
        public int NextBuffInstanceId { get; set; } = 1;
        public int NextCardInstanceId { get; set; } = 1;
        /// <summary>对局结束原因；未结束为 null</summary>
        public GameOverReason? EndReason { get; set; }
        /// <summary>最终排名；未结束为 null</summary>
        public List<RankEntry> Rankings { get; set; }

        public PlayerState Player(int seat) => Players[seat];

        /// <summary>该格子上的地产；不是地产格时返回 null</summary>
        public PropertyState PropertyAt(int tileIndex)
        {
            foreach (var p in Properties)
                if (p.TileIndex == tileIndex) return p;
            return null;
        }

        public DeckState Deck(DeckType deck) => deck == DeckType.Chance ? ChanceDeck : FateDeck;

        public int AliveCount
        {
            get
            {
                var n = 0;
                foreach (var p in Players)
                    if (!p.Bankrupt) n++;
                return n;
            }
        }

        public bool IsValidSeat(int seat) => seat >= 0 && seat < Players.Count;
    }

    public sealed class PlayerState
    {
        public int Seat { get; set; }
        public string PlayerId { get; set; }
        public string Nickname { get; set; }
        public bool IsAI { get; set; }
        /// <summary>角色 ID；0 表示没有角色（只在测试中使用）</summary>
        public int CharacterId { get; set; }
        public int Cash { get; set; }
        public int Position { get; set; }
        /// <summary>剩余需要跳过的回合数</summary>
        public int JailTurns { get; set; }
        /// <summary>手牌，按获得顺序</summary>
        public List<CardInstance> Hand { get; set; } = new List<CardInstance>();
        /// <summary>主动技能已使用次数</summary>
        public int ActiveSkillUses { get; set; }
        public bool Bankrupt { get; set; }
        /// <summary>名次：破产时确定；对局结束时存活者也会得到名次</summary>
        public int? Rank { get; set; }
        public int? BankruptRound { get; set; }
        public bool Hosted { get; set; }
        public bool Online { get; set; } = true;
    }

    public sealed class PropertyState
    {
        public int TileIndex { get; set; }
        public int PropertyId { get; set; }
        /// <summary>null 表示无主（银行）</summary>
        public int? OwnerSeat { get; set; }
        public int Level { get; set; }
    }

    public sealed class CardInstance
    {
        public int InstanceId { get; set; }
        public string CardId { get; set; }
    }

    public sealed class BuffInstance
    {
        public int InstanceId { get; set; }
        public string BuffId { get; set; }
        /// <summary>挂在玩家身上时为座位号</summary>
        public int? TargetSeat { get; set; }
        /// <summary>挂在地产上时为格子编号</summary>
        public int? TileIndex { get; set; }
        /// <summary>剩余轮数；0 表示只在本回合有效</summary>
        public int RemainingRounds { get; set; }
        /// <summary>施加者</summary>
        public int SourceSeat { get; set; }
    }

    public sealed class DeckState
    {
        public DeckType Deck { get; set; }
        /// <summary>牌堆（第 0 张是下一张）</summary>
        public List<string> DrawPile { get; set; } = new List<string>();
        public List<string> DiscardPile { get; set; } = new List<string>();
    }

    /// <summary>回合临时状态：每个回合开始时重置</summary>
    public sealed class TurnState
    {
        public int Seat { get; set; }
        /// <summary>SetDiceCount 写入的骰子数量</summary>
        public int? DiceCount { get; set; }
        /// <summary>SetFixedDice 写入的指定点数（只掷 1 颗）</summary>
        public int? FixedDie { get; set; }
        public bool Rolled { get; set; }
        /// <summary>本回合已经升级过的格子（免费升级不计入）</summary>
        public List<int> UpgradedTiles { get; set; } = new List<int>();
        /// <summary>AwaitBuy 阶段待购买的格子</summary>
        public int? PendingBuyTile { get; set; }
    }

    public sealed class PendingInput
    {
        public int Seat { get; set; }
        public Phase Phase { get; set; }
        public AwaitOptions Options { get; set; }
    }
}
