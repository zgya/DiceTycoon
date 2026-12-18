using System.Collections.Generic;
using MessagePack;

// 系统、登录、匹配、选角消息。字段含义见 docs/Architecture.md §3.2
namespace DiceTycoon.Shared.Protocol
{
    // ========== 系统 ==========

    [MessagePackObject]
    public sealed class HeartbeatReq
    {
        [Key(0)] public long ClientTimeMs { get; set; }
    }

    [MessagePackObject]
    public sealed class HeartbeatResp
    {
        [Key(0)] public long ClientTimeMs { get; set; }
        [Key(1)] public long ServerTimeMs { get; set; }
    }

    [MessagePackObject]
    public sealed class ErrorPush
    {
        [Key(0)] public ErrorCode Error { get; set; }
        [Key(1)] public string Message { get; set; }
    }

    // ========== 登录 ==========

    [MessagePackObject]
    public sealed class LoginReq
    {
        [Key(0)] public string DeviceId { get; set; }
        [Key(1)] public string ClientVersion { get; set; }
        /// <summary>可选：首次登录时的昵称</summary>
        [Key(2)] public string Nickname { get; set; }
        /// <summary>
        /// 协议版本，必须等于 <see cref="ProtocolInfo.Version"/>，否则服务器返回 VersionMismatch。
        /// 不给默认值：旧客户端没有这个字段时反序列化为 0，会被拒绝。
        /// </summary>
        [Key(3)] public int ProtocolVersion { get; set; }
    }

    [MessagePackObject]
    public sealed class LoginResp
    {
        [Key(0)] public ErrorCode Error { get; set; }
        [Key(1)] public string PlayerId { get; set; }
        [Key(2)] public string Token { get; set; }
        [Key(3)] public string Nickname { get; set; }
        /// <summary>有进行中的对局时不为空，客户端应发送 ReconnectReq</summary>
        [Key(4)] public string ActiveGameId { get; set; }
        [Key(5)] public long ServerTimeMs { get; set; }
    }

    [MessagePackObject]
    public sealed class KickedPush
    {
        [Key(0)] public KickReason Reason { get; set; }
    }

    // ========== 匹配 ==========

    [MessagePackObject]
    public sealed class MatchStartReq
    {
        [Key(0)] public int MapId { get; set; }
    }

    [MessagePackObject]
    public sealed class MatchStartResp
    {
        [Key(0)] public ErrorCode Error { get; set; }
    }

    [MessagePackObject]
    public sealed class MatchCancelReq
    {
    }

    [MessagePackObject]
    public sealed class MatchCancelResp
    {
        [Key(0)] public ErrorCode Error { get; set; }
    }

    [MessagePackObject]
    public sealed class MatchStatusPush
    {
        [Key(0)] public int MapId { get; set; }
        /// <summary>本人已等待的毫秒数</summary>
        [Key(1)] public long WaitedMs { get; set; }
        /// <summary>补位等待总时长（毫秒）</summary>
        [Key(2)] public long FillTimeoutMs { get; set; }
        /// <summary>当前队列中已匹配到的真人数（含自己）</summary>
        [Key(3)] public int MatchedCount { get; set; }
    }

    [MessagePackObject]
    public sealed class MatchPlayer
    {
        [Key(0)] public int Seat { get; set; }
        [Key(1)] public string PlayerId { get; set; }
        [Key(2)] public string Nickname { get; set; }
        [Key(3)] public bool IsAI { get; set; }
    }

    [MessagePackObject]
    public sealed class MatchFoundPush
    {
        [Key(0)] public string MatchId { get; set; }
        [Key(1)] public int MapId { get; set; }
        [Key(2)] public List<MatchPlayer> Players { get; set; }
        /// <summary>本人座位</summary>
        [Key(3)] public int YourSeat { get; set; }
    }

    // ========== 选角 ==========

    [MessagePackObject]
    public sealed class CharSelectStartPush
    {
        [Key(0)] public string MatchId { get; set; }
        /// <summary>截止时间（服务器时间，毫秒）</summary>
        [Key(1)] public long DeadlineMs { get; set; }
        [Key(2)] public List<int> AvailableCharacterIds { get; set; }
    }

    [MessagePackObject]
    public sealed class CharSelectReq
    {
        [Key(0)] public string MatchId { get; set; }
        [Key(1)] public int CharacterId { get; set; }
    }

    [MessagePackObject]
    public sealed class CharSelectResp
    {
        [Key(0)] public ErrorCode Error { get; set; }
    }

    [MessagePackObject]
    public sealed class CharSelectUpdatePush
    {
        [Key(0)] public int Seat { get; set; }
        [Key(1)] public int CharacterId { get; set; }
    }

    [MessagePackObject]
    public sealed class CharAssignment
    {
        [Key(0)] public int Seat { get; set; }
        [Key(1)] public int CharacterId { get; set; }
        /// <summary>是否为超时随机分配</summary>
        [Key(2)] public bool Random { get; set; }
    }

    [MessagePackObject]
    public sealed class CharSelectDonePush
    {
        [Key(0)] public string MatchId { get; set; }
        [Key(1)] public List<CharAssignment> Assignments { get; set; }
    }
}
