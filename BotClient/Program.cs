using DiceTycoon.Shared.Protocol;

// BotClient：真实走 WebSocket 协议的机器人，用于联网回归测试（Day 3 实现）。
var frame = ProtocolSerializer.Pack(new HeartbeatReq { ClientTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
Console.WriteLine($"[BotClient] 协议可用，心跳帧 {frame.Length} 字节。联网逻辑尚未实现（Day 3 提示词 ⑥）");
