using System.Net.WebSockets;
using DiceTycoon.Server.Auth;
using DiceTycoon.Server.Game;
using DiceTycoon.Server.Matching;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Gateway;

/// <summary>
/// 网关（Architecture.md §5.1）：处理一条 /ws 连接的整个生命周期。
/// - Envelope 解码后按消息类型分发，响应带回请求的 ReqId；
/// - 心跳：heartbeatTimeoutSec 秒内没有收到任何消息就断开；
/// - 限流：每秒最多 maxMsgPerSec 条，超出的消息丢弃并返回 ErrorPush(RateLimited)；
/// - 断开时：取消排队、通知所在对局（离线托管）。
/// </summary>
public sealed class ConnectionHandler(
    SessionManager sessions, IAuthProvider auth, Matchmaker matchmaker, CharSelectService charSelect,
    GameRoomManager rooms, ServerSettings settings, TimeProvider time, ILogger<ConnectionHandler> log)
{
    public async Task HandleAsync(WebSocket socket, CancellationToken requestAborted)
    {
        var session = new Session(socket);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(requestAborted, session.Aborted);
        var writer = session.RunWriterAsync(requestAborted);
        using var heartbeat = time.CreateTimer(_ => session.Close("heartbeat-timeout"), null, settings.HeartbeatTimeout, Timeout.InfiniteTimeSpan);
        var rateWindow = new Queue<long>();
        var buffer = new byte[8 * 1024];
        using var message = new MemoryStream();
        log.LogDebug("连接 {Session} 建立", session.Id);

        try
        {
            while (!linked.IsCancellationRequested)
            {
                var r = await socket.ReceiveAsync(buffer, linked.Token);
                if (r.MessageType == WebSocketMessageType.Close) break;
                message.Write(buffer, 0, r.Count);
                if (message.Length > settings.MaxMessageBytes)
                {
                    session.Close("message-too-large");
                    break;
                }
                if (!r.EndOfMessage) continue;

                var frame = message.ToArray();
                message.SetLength(0);
                heartbeat.Change(settings.HeartbeatTimeout, Timeout.InfiniteTimeSpan);
                await DispatchAsync(session, frame, rateWindow, linked.Token);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        finally
        {
            session.Close(session.CloseReason ?? "disconnected");
            OnDisconnected(session);
            try { await writer; } catch { /* 连接已断开 */ }
            log.LogDebug("连接 {Session} 关闭（{Reason}）", session.Id, session.CloseReason);
        }
    }

    private bool AllowRate(Queue<long> window)
    {
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        while (window.Count > 0 && now - window.Peek() >= 1000) window.Dequeue();
        if (window.Count >= settings.MaxMsgPerSec) return false;
        window.Enqueue(now);
        return true;
    }

    private async Task DispatchAsync(Session session, byte[] frame, Queue<long> rateWindow, CancellationToken ct)
    {
        object msg;
        Envelope env;
        try
        {
            msg = ProtocolSerializer.Unpack(frame, out env);
        }
        catch (Exception ex)
        {
            log.LogWarning("连接 {Session} 收到无法解析的消息：{Error}", session.Id, ex.Message);
            session.Send(new ErrorPush { Error = ErrorCode.Unknown, Message = "无法解析的消息" });
            return;
        }

        var reqId = env.ReqId;
        if (!AllowRate(rateWindow))
        {
            session.Send(new ErrorPush { Error = ErrorCode.RateLimited, Message = "消息过于频繁" }, reqId);
            return;
        }

        switch (msg)
        {
            case HeartbeatReq h:
                session.Send(new HeartbeatResp { ClientTimeMs = h.ClientTimeMs, ServerTimeMs = time.GetUtcNow().ToUnixTimeMilliseconds() }, reqId);
                return;
            case LoginReq login:
                await LoginAsync(session, login, reqId, ct);
                return;
        }

        var playerId = session.PlayerId;
        if (playerId == null)
        {
            session.Send(new ErrorPush { Error = ErrorCode.NotLoggedIn, Message = "请先登录" }, reqId);
            return;
        }

        switch (msg)
        {
            case MatchStartReq m:
                session.Send(new MatchStartResp { Error = matchmaker.Enqueue(session, m.MapId) }, reqId);
                break;
            case MatchCancelReq:
                session.Send(new MatchCancelResp { Error = matchmaker.Cancel(playerId) ? ErrorCode.Ok : ErrorCode.NotInQueue }, reqId);
                break;
            case CharSelectReq c:
                session.Send(new CharSelectResp { Error = charSelect.Select(playerId, c.MatchId, c.CharacterId) }, reqId);
                break;
            case IntentReq i:
            {
                var room = rooms.FindByPlayer(playerId);
                if (room == null) session.Send(new IntentResp { Error = ErrorCode.NotInGame }, reqId);
                else if (room.GameId != i.GameId) session.Send(new IntentResp { Error = ErrorCode.GameNotFound }, reqId);
                else if (i.Intent == null) session.Send(new IntentResp { Error = ErrorCode.InvalidIntent }, reqId);
                else room.PostIntent(session, reqId, i.Intent);
                break;
            }
            case ReconnectReq rc:
            {
                var room = rooms.Find(rc.GameId);
                if (room == null) session.Send(new ReconnectResp { Error = ErrorCode.GameNotFound }, reqId);
                else room.PostReconnect(session, reqId, rc.LastSeq);
                break;
            }
            default:
                session.Send(new ErrorPush { Error = ErrorCode.Unknown, Message = "不支持的消息：" + env.Type }, reqId);
                break;
        }
    }

    private async Task LoginAsync(Session session, LoginReq req, uint reqId, CancellationToken ct)
    {
        if (session.PlayerId != null)
        {
            // 一条连接只能登录一次
            session.Send(new LoginResp { Error = ErrorCode.Unknown }, reqId);
            return;
        }
        // 协议版本不一致（客户端没热更新，或服务器还没部署）：拒绝登录，客户端提示更新
        if (req.ProtocolVersion != ProtocolInfo.Version)
        {
            log.LogInformation("协议版本不一致：客户端 {Client}，服务器 {Server}", req.ProtocolVersion, ProtocolInfo.Version);
            session.Send(new LoginResp { Error = ErrorCode.VersionMismatch }, reqId);
            return;
        }
        var result = await auth.AuthenticateAsync(req, ct);
        if (result.Error != ErrorCode.Ok)
        {
            session.Send(new LoginResp { Error = result.Error }, reqId);
            return;
        }

        session.PlayerId = result.PlayerId;
        session.Nickname = result.Nickname;
        sessions.Bind(result.PlayerId, session);
        log.LogInformation("玩家 {PlayerId}（{Nickname}）登录，连接 {Session}", result.PlayerId, result.Nickname, session.Id);
        session.Send(new LoginResp
        {
            Error = ErrorCode.Ok,
            PlayerId = result.PlayerId,
            Token = result.Token,
            Nickname = result.Nickname,
            ActiveGameId = rooms.FindByPlayer(result.PlayerId)?.GameId,
            ServerTimeMs = time.GetUtcNow().ToUnixTimeMilliseconds(),
        }, reqId);
    }

    private void OnDisconnected(Session session)
    {
        var playerId = session.PlayerId;
        if (playerId == null) return;
        sessions.Unbind(playerId, session);
        matchmaker.OnDisconnected(playerId, session.Id);
        rooms.FindByPlayer(playerId)?.PostDisconnect(playerId, session.Id);
        log.LogInformation("玩家 {PlayerId} 连接 {Session} 断开（{Reason}）", playerId, session.Id, session.CloseReason);
    }
}
