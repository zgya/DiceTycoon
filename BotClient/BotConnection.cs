using System.Net.WebSockets;
using System.Threading.Channels;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.BotClient;

/// <summary>一条 WebSocket 连接：后台接收放进队列；发送串行；定时心跳</summary>
public sealed class BotConnection : IAsyncDisposable
{
    public sealed record Message(Envelope Envelope, object Body);

    private readonly ClientWebSocket _socket = new();
    private readonly Channel<Message> _inbox = Channel.CreateUnbounded<Message>();
    /// <summary>等待某条消息时先到的其他消息暂存在这里，按原顺序优先交给下一次读取</summary>
    private readonly LinkedList<Message> _stash = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private uint _nextReqId;
    private Task? _reader;
    private Task? _heartbeat;

    public bool IsOpen => _socket.State == WebSocketState.Open;

    public static async Task<BotConnection> ConnectAsync(Uri server, CancellationToken ct)
    {
        var c = new BotConnection();
        await c._socket.ConnectAsync(server, ct);
        c._reader = Task.Run(c.ReadLoopAsync);
        c._heartbeat = Task.Run(c.HeartbeatLoopAsync);
        return c;
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var r = await _socket.ReceiveAsync(buffer, _cts.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                ms.Write(buffer, 0, r.Count);
                if (!r.EndOfMessage) continue;
                var body = ProtocolSerializer.Unpack(ms.ToArray(), out var env);
                ms.SetLength(0);
                // 心跳回包不算“有进展”，不放进队列（否则卡死检测会被心跳一直续期）
                if (body is HeartbeatResp) continue;
                await _inbox.Writer.WriteAsync(new Message(env, body));
            }
        }
        catch (Exception) when (_cts.IsCancellationRequested || _socket.State != WebSocketState.Open)
        {
        }
        finally
        {
            _inbox.Writer.TryComplete();
        }
    }

    private async Task HeartbeatLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(10), _cts.Token);
                await SendAsync(new HeartbeatReq { ClientTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
            }
        }
        catch (Exception)
        {
            // 连接结束
        }
    }

    public async Task<uint> SendAsync<T>(T message)
    {
        var reqId = Interlocked.Increment(ref _nextReqId);
        var frame = ProtocolSerializer.Pack(message, reqId);
        await _sendLock.WaitAsync();
        try
        {
            await _socket.SendAsync(frame, WebSocketMessageType.Binary, true, _cts.Token);
        }
        finally
        {
            _sendLock.Release();
        }
        return reqId;
    }

    /// <summary>取下一条消息（先取暂存的）；超时抛 TimeoutException；连接关闭返回 null</summary>
    public async Task<Message?> ReceiveAsync(TimeSpan timeout)
    {
        if (_stash.First != null)
        {
            var first = _stash.First.Value;
            _stash.RemoveFirst();
            return first;
        }
        if (timeout <= TimeSpan.Zero) throw new TimeoutException("等待超时");
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            if (await _inbox.Reader.WaitToReadAsync(cts.Token) && _inbox.Reader.TryRead(out var m)) return m;
            return null;
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"{timeout.TotalSeconds:0} 秒没有收到消息");
        }
    }

    /// <summary>
    /// 等待某类消息，timeout 是总时长。其他消息：有 onOther 就交给它处理，否则按原顺序暂存，留给之后的读取。
    /// </summary>
    public async Task<T> WaitForAsync<T>(TimeSpan timeout, Func<T, bool>? match = null, Action<Message>? onOther = null)
    {
        var m = await WaitMessageAsync(timeout, x => x.Body is T t && (match == null || match(t)), onOther, typeof(T).Name);
        return (T)m.Body;
    }

    /// <summary>发送请求并等待同一 ReqId 的响应；途中到达的推送按原顺序暂存（不会丢）</summary>
    public async Task<TResp> RequestAsync<TReq, TResp>(TReq req, TimeSpan timeout)
    {
        var reqId = await SendAsync(req);
        var m = await WaitMessageAsync(timeout, x => x.Envelope.ReqId == reqId && (x.Body is TResp || x.Body is ErrorPush), null, typeof(TResp).Name);
        if (m.Body is ErrorPush err) throw new InvalidOperationException($"{typeof(TReq).Name} 被拒绝：{err.Error} {err.Message}");
        return (TResp)m.Body;
    }

    /// <summary>处理并清空暂存的消息</summary>
    public void DrainStash(Action<Message> handler)
    {
        while (_stash.First != null)
        {
            var m = _stash.First.Value;
            _stash.RemoveFirst();
            handler(m);
        }
    }

    private async Task<Message> WaitMessageAsync(TimeSpan timeout, Func<Message, bool> match, Action<Message>? onOther, string what)
    {
        var deadline = DateTime.UtcNow + timeout;
        var skipped = new List<Message>();
        try
        {
            while (true)
            {
                Message? m;
                try
                {
                    m = await ReceiveAsync(deadline - DateTime.UtcNow);
                }
                catch (TimeoutException)
                {
                    throw new TimeoutException($"{timeout.TotalSeconds:0} 秒内没有等到 {what}");
                }
                if (m == null) throw new IOException($"连接已关闭，没有等到 {what}");
                if (match(m)) return m;
                if (onOther != null) onOther(m);
                else skipped.Add(m);
            }
        }
        finally
        {
            // 暂存的消息放回队首，保持原顺序
            for (var i = skipped.Count - 1; i >= 0; i--) _stash.AddFirst(skipped[i]);
        }
    }

    /// <summary>模拟掉线：直接断开，不发送关闭帧</summary>
    public void Abort()
    {
        _cts.Cancel();
        _socket.Abort();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", timeout.Token);
            }
        }
        catch (Exception)
        {
        }
        _cts.Cancel();
        _socket.Abort();
        if (_reader != null) await Task.WhenAny(_reader, Task.Delay(1000));
        if (_heartbeat != null) await Task.WhenAny(_heartbeat, Task.Delay(1000));
        _socket.Dispose();
    }
}
