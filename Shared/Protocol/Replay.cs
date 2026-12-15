using System.Collections.Generic;
using MessagePack;

// 对局回放：随机种子 + 按顺序成功执行的输入。同样的回放在任何地方重放都得到完全相同的事件。
// 服务器在对局结束时写入战绩；回放包含种子（可推出牌堆顺序），只在对局结束后提供。
namespace DiceTycoon.Shared.Protocol
{
    public enum ReplayStepKind
    {
        /// <summary>玩家或 AI 的 Intent</summary>
        Intent = 0,
        /// <summary>托管状态变化（SetHostingInput）</summary>
        Hosting = 1,
        /// <summary>在线状态变化（SetOnlineInput）</summary>
        Online = 2,
    }

    [MessagePackObject]
    public sealed class ReplayStep
    {
        [Key(0)] public ReplayStepKind Kind { get; set; }
        [Key(1)] public int Seat { get; set; }
        /// <summary>Kind = Intent 时有值</summary>
        [Key(2)] public Intent Intent { get; set; }
        /// <summary>Hosting：是否托管；Online：是否在线</summary>
        [Key(3)] public bool Flag { get; set; }
        /// <summary>Kind = Hosting 时的原因</summary>
        [Key(4)] public HostingReason Reason { get; set; }
    }

    [MessagePackObject]
    public sealed class GameReplay
    {
        [Key(0)] public string GameId { get; set; }
        [Key(1)] public int MapId { get; set; }
        [Key(2)] public ulong Seed { get; set; }
        /// <summary>座位（含角色），与开局 GameStartedEvent 一致</summary>
        [Key(3)] public List<GamePlayerInfo> Players { get; set; } = new List<GamePlayerInfo>();
        [Key(4)] public List<ReplayStep> Steps { get; set; } = new List<ReplayStep>();
    }
}
