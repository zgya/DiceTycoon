using MessagePack;

namespace DiceTycoon.Shared.Protocol
{
    /// <summary>
    /// 所有 WebSocket 二进制帧的外层结构。Body 是 Type 对应消息的 MessagePack 字节。
    /// </summary>
    [MessagePackObject]
    public sealed class Envelope
    {
        /// <summary>消息类型</summary>
        [Key(0)] public MsgType Type { get; set; }

        /// <summary>请求序号：客户端自增，响应原样带回；推送消息为 0</summary>
        [Key(1)] public uint ReqId { get; set; }

        /// <summary>消息体</summary>
        [Key(2)] public byte[] Body { get; set; }
    }

    /// <summary>消息类型编号。范围划分见 docs/Architecture.md §3.2</summary>
    public enum MsgType : ushort
    {
        None = 0,

        // 系统
        HeartbeatReq = 1,
        HeartbeatResp = 2,

        // 登录
        LoginReq = 10,
        LoginResp = 11,
        KickedPush = 12,

        // 匹配
        MatchStartReq = 20,
        MatchStartResp = 21,
        MatchCancelReq = 22,
        MatchCancelResp = 23,
        MatchStatusPush = 24,
        MatchFoundPush = 25,

        // 选角
        CharSelectStartPush = 30,
        CharSelectReq = 31,
        CharSelectResp = 32,
        CharSelectUpdatePush = 33,
        CharSelectDonePush = 34,

        // 对局
        IntentReq = 40,
        IntentResp = 41,
        GameEventsPush = 42,
        ReconnectReq = 43,
        ReconnectResp = 44,
        SnapshotPush = 45,

        // 通用
        ErrorPush = 90,
    }
}
