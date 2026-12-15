using System;
using System.Collections.Generic;
using MessagePack;

namespace DiceTycoon.Shared.Protocol
{
    /// <summary>
    /// 消息编解码：MsgType ↔ 消息类型的唯一登记处。
    /// 使用 DefaultAot 选项，Unity IL2CPP 与服务器行为一致。
    /// </summary>
    public static class ProtocolSerializer
    {
        public static readonly MessagePackSerializerOptions Options = MessagePackSerializerOptions.DefaultAot;

        private static readonly Dictionary<MsgType, Func<byte[], object>> Decoders = new Dictionary<MsgType, Func<byte[], object>>();
        private static readonly Dictionary<Type, MsgType> TypeToMsg = new Dictionary<Type, MsgType>();

        static ProtocolSerializer()
        {
            Register<HeartbeatReq>(MsgType.HeartbeatReq);
            Register<HeartbeatResp>(MsgType.HeartbeatResp);
            Register<LoginReq>(MsgType.LoginReq);
            Register<LoginResp>(MsgType.LoginResp);
            Register<KickedPush>(MsgType.KickedPush);
            Register<MatchStartReq>(MsgType.MatchStartReq);
            Register<MatchStartResp>(MsgType.MatchStartResp);
            Register<MatchCancelReq>(MsgType.MatchCancelReq);
            Register<MatchCancelResp>(MsgType.MatchCancelResp);
            Register<MatchStatusPush>(MsgType.MatchStatusPush);
            Register<MatchFoundPush>(MsgType.MatchFoundPush);
            Register<CharSelectStartPush>(MsgType.CharSelectStartPush);
            Register<CharSelectReq>(MsgType.CharSelectReq);
            Register<CharSelectResp>(MsgType.CharSelectResp);
            Register<CharSelectUpdatePush>(MsgType.CharSelectUpdatePush);
            Register<CharSelectDonePush>(MsgType.CharSelectDonePush);
            Register<IntentReq>(MsgType.IntentReq);
            Register<IntentResp>(MsgType.IntentResp);
            Register<GameEventsPush>(MsgType.GameEventsPush);
            Register<ReconnectReq>(MsgType.ReconnectReq);
            Register<ReconnectResp>(MsgType.ReconnectResp);
            Register<SnapshotPush>(MsgType.SnapshotPush);
            Register<ErrorPush>(MsgType.ErrorPush);
        }

        private static void Register<T>(MsgType type)
        {
            Decoders.Add(type, bytes => MessagePackSerializer.Deserialize<T>(bytes, Options));
            TypeToMsg.Add(typeof(T), type);
        }

        /// <summary>所有已登记的消息类型（测试用）</summary>
        public static IEnumerable<KeyValuePair<Type, MsgType>> RegisteredTypes => TypeToMsg;

        public static MsgType GetMsgType(Type messageType)
        {
            if (TypeToMsg.TryGetValue(messageType, out var t)) return t;
            throw new ArgumentException("未登记的消息类型：" + messageType.FullName);
        }

        /// <summary>把消息打包成 Envelope 字节</summary>
        public static byte[] Pack<T>(T message, uint reqId = 0)
        {
            var envelope = new Envelope
            {
                Type = GetMsgType(typeof(T)),
                ReqId = reqId,
                Body = MessagePackSerializer.Serialize(message, Options),
            };
            return MessagePackSerializer.Serialize(envelope, Options);
        }

        /// <summary>解析 Envelope 字节，返回外层和解码后的消息对象</summary>
        public static object Unpack(byte[] frame, out Envelope envelope)
        {
            envelope = MessagePackSerializer.Deserialize<Envelope>(frame, Options);
            if (!Decoders.TryGetValue(envelope.Type, out var decode))
                throw new MessagePackSerializationException("未知的消息类型：" + envelope.Type);
            return decode(envelope.Body);
        }
    }
}
