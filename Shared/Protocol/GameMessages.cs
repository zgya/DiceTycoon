using System.Collections.Generic;
using MessagePack;

// 对局相关消息。见 docs/Architecture.md §3.2、§5.5
namespace DiceTycoon.Shared.Protocol
{
    [MessagePackObject]
    public sealed class IntentReq
    {
        [Key(0)] public string GameId { get; set; }
        [Key(1)] public Intent Intent { get; set; }
    }

    /// <summary>只返回是否被接受；产生的事件通过 GameEventsPush 广播</summary>
    [MessagePackObject]
    public sealed class IntentResp
    {
        [Key(0)] public ErrorCode Error { get; set; }
    }

    [MessagePackObject]
    public sealed class GameEventsPush
    {
        [Key(0)] public string GameId { get; set; }
        /// <summary>已按接收者脱敏，seq 连续递增</summary>
        [Key(1)] public List<GameEvent> Events { get; set; }
    }

    [MessagePackObject]
    public sealed class ReconnectReq
    {
        [Key(0)] public string GameId { get; set; }
        /// <summary>客户端已处理的最后一个事件 seq；冷启动传 0</summary>
        [Key(1)] public long LastSeq { get; set; }
    }

    [MessagePackObject]
    public sealed class ReconnectResp
    {
        [Key(0)] public ErrorCode Error { get; set; }
        [Key(1)] public ReconnectMode Mode { get; set; }
        /// <summary>Mode = Delta 时：lastSeq 之后的事件</summary>
        [Key(2)] public List<GameEvent> Events { get; set; }
        /// <summary>Mode = Snapshot 时：完整快照</summary>
        [Key(3)] public GameSnapshot Snapshot { get; set; }
    }

    [MessagePackObject]
    public sealed class SnapshotPush
    {
        [Key(0)] public GameSnapshot Snapshot { get; set; }
    }
}
