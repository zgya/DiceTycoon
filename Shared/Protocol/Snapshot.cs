using System.Collections.Generic;
using MessagePack;

// 对局快照：断线重连、开局时下发，按观看者脱敏。见 docs/Architecture.md §4.1
namespace DiceTycoon.Shared.Protocol
{
    [MessagePackObject]
    public sealed class GameSnapshot
    {
        [Key(0)] public string GameId { get; set; }
        [Key(1)] public int MapId { get; set; }
        /// <summary>快照对应的最后一个事件 seq</summary>
        [Key(2)] public long Seq { get; set; }
        [Key(3)] public int Round { get; set; }
        [Key(4)] public int CurrentSeat { get; set; }
        [Key(5)] public Phase Phase { get; set; }
        [Key(6)] public PendingSnapshot Pending { get; set; }
        [Key(7)] public List<PlayerSnapshot> Players { get; set; }
        [Key(8)] public List<PropertySnapshot> Properties { get; set; }
        [Key(9)] public int ChanceDeckCount { get; set; }
        [Key(10)] public int FateDeckCount { get; set; }
        /// <summary>本回合已升级过的格子</summary>
        [Key(11)] public List<int> UpgradedThisTurn { get; set; }
        /// <summary>观看者座位</summary>
        [Key(12)] public int ViewerSeat { get; set; }
    }

    [MessagePackObject]
    public sealed class PendingSnapshot
    {
        [Key(0)] public int Seat { get; set; }
        [Key(1)] public Phase Phase { get; set; }
        [Key(2)] public long DeadlineMs { get; set; }
        /// <summary>只对本人不为 null</summary>
        [Key(3)] public AwaitOptions Options { get; set; }
    }

    [MessagePackObject]
    public sealed class HandCard
    {
        [Key(0)] public int InstanceId { get; set; }
        [Key(1)] public string CardId { get; set; }
    }

    [MessagePackObject]
    public sealed class BuffSnapshot
    {
        [Key(0)] public int BuffInstanceId { get; set; }
        [Key(1)] public string BuffId { get; set; }
        /// <summary>剩余轮数；0 = 本回合</summary>
        [Key(2)] public int RemainingRounds { get; set; }
    }

    [MessagePackObject]
    public sealed class PlayerSnapshot
    {
        [Key(0)] public int Seat { get; set; }
        [Key(1)] public string PlayerId { get; set; }
        [Key(2)] public string Nickname { get; set; }
        [Key(3)] public bool IsAI { get; set; }
        [Key(4)] public int CharacterId { get; set; }
        [Key(5)] public int Cash { get; set; }
        [Key(6)] public int Position { get; set; }
        /// <summary>剩余需要跳过的回合数</summary>
        [Key(7)] public int JailTurns { get; set; }
        [Key(8)] public int HandCount { get; set; }
        /// <summary>只对本人不为 null</summary>
        [Key(9)] public List<HandCard> Hand { get; set; }
        [Key(10)] public bool ActiveSkillUsed { get; set; }
        [Key(11)] public bool Bankrupt { get; set; }
        /// <summary>破产后的名次；未破产为 null</summary>
        [Key(12)] public int? Rank { get; set; }
        [Key(13)] public bool Hosted { get; set; }
        [Key(14)] public bool Online { get; set; }
        [Key(15)] public List<BuffSnapshot> Buffs { get; set; }
    }

    [MessagePackObject]
    public sealed class PropertySnapshot
    {
        [Key(0)] public int TileIndex { get; set; }
        /// <summary>null 表示无主</summary>
        [Key(1)] public int? OwnerSeat { get; set; }
        [Key(2)] public int Level { get; set; }
        [Key(3)] public List<BuffSnapshot> Buffs { get; set; }
    }
}
