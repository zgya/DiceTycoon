using System.Net.WebSockets;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Tests.Infrastructure;

/// <summary>
/// 测试用 WebSocket 客户端：后台持续接收，消息放进收件箱。
/// - WaitAsync 取出（并移除）第一条匹配的消息，不匹配的消息留在收件箱里；
/// - GameEventsPush 拆成单条事件放进收件箱，同时按顺序记录在 Events 中；
/// - 收件箱中的条目带 ReqId，便于匹配响应。
/// </summary>
public sealed class TestClient : IAsyncDisposable
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private sealed record Item(MsgType Type, uint ReqId, object Body);

    private readonly WebSocket _socket;
    private readonly List<Item> _inbox = new();
    private readonly List<GameEvent> _events = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private uint _nextReqId;
    private Task? _reader;

    private TestClient(WebSocket socket)
    {
        _socket = socket;
    }

    public static async Task<TestClient> ConnectAsync(TestServerFactory factory)
    {
        var ws = await factory.Server.CreateWebSocketClient().ConnectAsync(new Uri(factory.Server.BaseAddress, "ws"), CancellationToken.None);
        var client = new TestClient(ws);
        client._reader = Task.Run(client.ReadLoopAsync);
        return client;
    }

    /// <summary>到目前为止收到的全部对局事件（按到达顺序，不会被 WaitAsync 移除）</summary>
    public List<GameEvent> Events
    {
        get { lock (_inbox) return _events.ToList(); }
    }

    public long LastSeq
    {
        get { lock (_inbox) return _events.Count == 0 ? 0 : _events.Max(e => e.Seq); }
    }

    public bool IsClosed => _closed.Task.IsCompleted;

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        try
        {
            while (true)
            {
                var r = await _socket.ReceiveAsync(buffer, CancellationToken.None);
                if (r.MessageType == WebSocketMessageType.Close) break;
                ms.Write(buffer, 0, r.Count);
                if (!r.EndOfMessage) continue;
                var body = ProtocolSerializer.Unpack(ms.ToArray(), out var env);
                ms.SetLength(0);
                lock (_inbox)
                {
                    if (body is GameEventsPush push)
                    {
                        foreach (var e in push.Events)
                        {
                            _events.Add(e);
                            _inbox.Add(new Item(env.Type, 0, e));
                        }
                    }
                    else
                    {
                        _inbox.Add(new Item(env.Type, env.ReqId, body));
                    }
                }
                _signal.Release();
            }
        }
        catch (Exception)
        {
            // 连接被服务器关闭
        }
        finally
        {
            _closed.TrySetResult();
            _signal.Release();
        }
    }

    public async Task<uint> SendAsync<T>(T message)
    {
        var reqId = Interlocked.Increment(ref _nextReqId);
        await SendRawAsync(ProtocolSerializer.Pack(message, reqId));
        return reqId;
    }

    public async Task SendRawAsync(byte[] frame)
    {
        await _sendLock.WaitAsync();
        try
        {
            await _socket.SendAsync(frame, WebSocketMessageType.Binary, true, CancellationToken.None);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task<TResp> RequestAsync<TReq, TResp>(TReq req, TimeSpan? timeout = null)
    {
        var reqId = await SendAsync(req);
        return (TResp)await WaitItemAsync(i => i.ReqId == reqId && i.Body is TResp, timeout, $"{typeof(TResp).Name}(reqId={reqId})");
    }

    /// <summary>等待一条 T 类型的消息（或事件）并取出</summary>
    public async Task<T> WaitAsync<T>(Func<T, bool>? predicate = null, TimeSpan? timeout = null)
        => (T)await WaitItemAsync(i => i.Body is T t && (predicate == null || predicate(t)), timeout, typeof(T).Name);

    /// <summary>立即检查是否已有匹配的消息（有则取出）</summary>
    public bool TryTake<T>(out T value, Func<T, bool>? predicate = null)
    {
        lock (_inbox)
        {
            var index = _inbox.FindIndex(i => i.Body is T t && (predicate == null || predicate(t)));
            if (index >= 0)
            {
                value = (T)_inbox[index].Body;
                _inbox.RemoveAt(index);
                return true;
            }
        }
        value = default!;
        return false;
    }

    /// <summary>在一小段真实时间内确认没有收到匹配的消息</summary>
    public async Task AssertNoneAsync<T>(Func<T, bool>? predicate = null, int waitMs = 200)
    {
        await Task.Delay(waitMs);
        lock (_inbox)
        {
            Assert.DoesNotContain(_inbox, i => i.Body is T t && (predicate == null || predicate(t)));
        }
    }

    public async Task<bool> WaitClosedAsync(TimeSpan? timeout = null)
    {
        var done = await Task.WhenAny(_closed.Task, Task.Delay(timeout ?? DefaultTimeout));
        return done == _closed.Task;
    }

    private async Task<object> WaitItemAsync(Func<Item, bool> match, TimeSpan? timeout, string what)
    {
        using var cts = new CancellationTokenSource(timeout ?? DefaultTimeout);
        while (true)
        {
            lock (_inbox)
            {
                var index = _inbox.FindIndex(i => match(i));
                if (index >= 0)
                {
                    var body = _inbox[index].Body;
                    _inbox.RemoveAt(index);
                    return body;
                }
                if (_closed.Task.IsCompleted) throw new InvalidOperationException($"连接已关闭，没有等到 {what}");
            }
            try
            {
                await _signal.WaitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                string pending;
                lock (_inbox) pending = string.Join(", ", _inbox.Select(i => i.Body.GetType().Name));
                throw new TimeoutException($"没有等到 {what}；收件箱：[{pending}]");
            }
        }
    }

    /// <summary>直接断开（不发送关闭帧之外的任何消息）</summary>
    public async Task DisconnectAsync()
    {
        try
        {
            if (_socket.State == WebSocketState.Open)
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        }
        catch (Exception)
        {
        }
        await WaitClosedAsync();
        _socket.Abort();
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        if (_reader != null) await Task.WhenAny(_reader, Task.Delay(1000));
        _socket.Dispose();
    }
}
