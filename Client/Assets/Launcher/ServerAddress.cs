using System;

namespace DiceTycoon.Launcher
{
    /// <summary>服务器地址规范化。启动器（AOT）和客户端设置界面（AppSettings）共用</summary>
    public static class ServerAddress
    {
        public const int DefaultPort = 5294;

        /// <summary>
        /// 把用户输入规范成 WebSocket 地址：
        /// "192.168.1.5" → ws://192.168.1.5:5294/ws；"192.168.1.5:6000" → ws://192.168.1.5:6000/ws；
        /// 完整的 ws:// 或 wss:// 地址原样保留（没有路径时补 /ws）。无法解析时返回 null。
        /// </summary>
        public static string Normalize(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            var s = input.Trim();
            if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = "ws://" + s.Substring(7);
            else if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = "wss://" + s.Substring(8);
            else if (!s.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
                s = "ws://" + s;

            if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)) return null;
            var b = new UriBuilder(uri);
            // 没写端口时使用默认端口（ws 默认 80 一般不是我们的服务器）
            if (uri.IsDefaultPort && !HasExplicitPort(s)) b.Port = DefaultPort;
            if (string.IsNullOrEmpty(b.Path) || b.Path == "/") b.Path = "/ws";
            return b.Uri.ToString().TrimEnd('/');
        }

        private static bool HasExplicitPort(string url)
        {
            var hostStart = url.IndexOf("://", StringComparison.Ordinal) + 3;
            var pathStart = url.IndexOf('/', hostStart);
            var authority = pathStart < 0 ? url.Substring(hostStart) : url.Substring(hostStart, pathStart - hostStart);
            // IPv6 形如 [::1]:5294
            var close = authority.LastIndexOf(']');
            return authority.IndexOf(':', close + 1) >= 0;
        }
    }
}
