using System.Net.WebSockets;
using System.Threading.Channels;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Gateway;

/// <summary>
/// 一条 WebSocket 连接。
/// - 发送：任何线程调用 Send，消息进入发件箱，由唯一的写循环按顺序发出（WebSocket 不允许并发发送）；
/// - 关闭：Close 后发件箱里已有的消息仍会发出，然后发送关闭帧并结束接收循环。
/// </summary>
public sealed class Session
{
    private static long _nextId;

    private readonly WebSocket _socket;
    private readonly Channel<byte[]> _outbox = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private int _closing;

    public long Id { get; } = Interlocked.Increment(ref _nextId);
    public string? PlayerId { get; set; }
    public string Nickname { get; set; } = "";
    public bool IsClosing => Volatile.Read(ref _closing) != 0;
    public string? CloseReason { get; private set; }

    /// <summary>连接被关闭（心跳超时、被踢、服务器关闭）时取消，用于中断接收循环</summary>
    public CancellationToken Aborted => _cts.Token;

    public Session(WebSocket socket)
    {
        _socket = socket;
    }

    public void Send<T>(T message, uint reqId = 0)
    {
        if (IsClosing) return;
        _outbox.Writer.TryWrite(ProtocolSerializer.Pack(message, reqId));
    }

    /// <summary>发完已排队的消息后关闭连接（可重复调用）</summary>
    public void Close(string reason)
    {
        if (Interlocked.Exchange(ref _closing, 1) != 0) return;
        CloseReason = reason;
        _outbox.Writer.TryComplete();
    }

    /// <summary>写循环：由连接处理器启动，连接结束时退出</summary>
    public async Task RunWriterAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var frame in _outbox.Reader.ReadAllAsync(ct))
                await _socket.SendAsync(frame, WebSocketMessageType.Binary, true, ct);
            // 主动关闭：发送关闭帧，然后中断接收循环（不等待对端回应）
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, CloseReason, timeout.Token);
            }
        }
        catch (Exception) when (ct.IsCancellationRequested || _socket.State != WebSocketState.Open)
        {
            // 连接已断开
        }
        catch (WebSocketException)
        {
        }
        finally
        {
            Close("writer-exit");
            _cts.Cancel();
        }
    }
}
