using System;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Client.Net
{
    public enum NetState
    {
        /// <summary>未连接（初始状态，或主动断开、被踢、登录被拒）</summary>
        Offline,
        /// <summary>首次连接中</summary>
        Connecting,
        /// <summary>已连上，等待登录响应</summary>
        LoggingIn,
        /// <summary>已登录，可以收发业务消息</summary>
        Online,
        /// <summary>意外断线，正在按指数退避自动重连</summary>
        Reconnecting,
    }

    /// <summary>服务器返回了错误码（响应里的 Error 或同一 ReqId 的 ErrorPush）</summary>
    public sealed class NetException : Exception
    {
        public ErrorCode Error { get; }

        public NetException(ErrorCode error, string message = null)
            : base(string.IsNullOrEmpty(message) ? error.ToString() : $"{error}: {message}")
        {
            Error = error;
        }
    }

    /// <summary>连接不可用：请求发出前已断开，或等待响应时断开</summary>
    public sealed class NetDisconnectedException : Exception
    {
        public NetDisconnectedException(string message) : base(message) { }
    }

    /// <summary>请求超时</summary>
    public sealed class NetTimeoutException : TimeoutException
    {
        public NetTimeoutException(string message) : base(message) { }
    }

    /// <summary>网络参数</summary>
    [Serializable]
    public sealed class NetOptions
    {
        /// <summary>心跳间隔（秒）。服务器 30 秒收不到任何消息会断开</summary>
        public float HeartbeatInterval = 5f;
        /// <summary>多久收不到任何消息就认为连接已死，主动断开并重连（秒）</summary>
        public float DeadTimeout = 15f;
        /// <summary>建立 WebSocket 的超时（秒）</summary>
        public float ConnectTimeout = 5f;
        /// <summary>请求默认超时（秒）</summary>
        public float RequestTimeout = 10f;
        /// <summary>重连退避：第一次等待（秒）</summary>
        public float BackoffBase = 0.5f;
        /// <summary>重连退避：最长等待（秒）</summary>
        public float BackoffMax = 10f;
        /// <summary>切到后台超过这么久再回来，直接断开重连（拿最新场面），不等心跳超时（秒）</summary>
        public float ResumeReconnectAfter = 8f;
    }

    /// <summary>指数退避：base × 2^attempt，封顶 max，再乘 0.8~1.2 的抖动避免大量客户端同时重连</summary>
    public static class Backoff
    {
        /// <param name="attempt">第几次重试，从 0 开始</param>
        /// <param name="jitter01">0~1 的随机数</param>
        public static float GetDelay(int attempt, float baseSeconds, float maxSeconds, float jitter01)
        {
            if (attempt < 0) attempt = 0;
            var raw = baseSeconds * Math.Pow(2, Math.Min(attempt, 20));
            var capped = Math.Min(raw, maxSeconds);
            var factor = 0.8 + 0.4 * Math.Max(0f, Math.Min(1f, jitter01));
            return (float)(capped * factor);
        }
    }

    /// <summary>
    /// 服务器时钟：用心跳往返估算本地与服务器的时差（NTP 式：offset = server + rtt/2 - recv）。
    /// 倒计时一律用 NowMs 和服务器给的截止时间相减。
    /// </summary>
    public sealed class ServerClock
    {
        private long _offsetMs;
        private long _bestRttMs = long.MaxValue;

        public bool Synced { get; private set; }
        public long OffsetMs => _offsetMs;
        public long LastRttMs { get; private set; }

        public static long LocalNowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        public long NowMs => LocalNowMs + _offsetMs;

        /// <summary>登录响应里的服务器时间：粗略对时（不知道往返延迟）</summary>
        public void SetRough(long serverMs, long localMs)
        {
            if (Synced) return;
            _offsetMs = serverMs - localMs;
        }

        /// <summary>一次心跳采样</summary>
        public void AddSample(long clientSendMs, long serverMs, long clientRecvMs)
        {
            var rtt = clientRecvMs - clientSendMs;
            if (rtt < 0) return;
            LastRttMs = rtt;
            var offset = serverMs + rtt / 2 - clientRecvMs;
            if (!Synced)
            {
                _offsetMs = offset;
                _bestRttMs = rtt;
                Synced = true;
                return;
            }
            // 往返越短的样本越可信：明显变慢的样本只做小幅修正
            if (rtt <= _bestRttMs * 3 / 2 + 20)
            {
                _bestRttMs = Math.Min(_bestRttMs, rtt);
                _offsetMs = (_offsetMs * 3 + offset) / 4;
            }
            else
            {
                _offsetMs = (_offsetMs * 15 + offset) / 16;
            }
        }

        public void Reset()
        {
            Synced = false;
            _offsetMs = 0;
            _bestRttMs = long.MaxValue;
            LastRttMs = 0;
        }
    }
}
