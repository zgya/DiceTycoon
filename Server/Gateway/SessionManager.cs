using System.Collections.Concurrent;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Server.Gateway;

/// <summary>在线玩家 → 连接。同一账号只允许一个连接：新登录会踢掉旧连接。</summary>
public sealed class SessionManager(ILogger<SessionManager> log)
{
    private readonly ConcurrentDictionary<string, Session> _byPlayer = new();

    public Session? Get(string playerId) => _byPlayer.TryGetValue(playerId, out var s) ? s : null;

    public int OnlineCount => _byPlayer.Count;

    /// <summary>登记登录成功的连接；返回被顶掉的旧连接（已发送 KickedPush 并关闭）</summary>
    public Session? Bind(string playerId, Session session)
    {
        Session? old = null;
        _byPlayer.AddOrUpdate(playerId, session, (_, existing) =>
        {
            old = existing;
            return session;
        });
        if (old != null && old != session)
        {
            log.LogInformation("玩家 {PlayerId} 重复登录，踢掉旧连接 {Old}", playerId, old.Id);
            old.Send(new KickedPush { Reason = KickReason.DuplicateLogin });
            old.Close("duplicate-login");
            return old;
        }
        return null;
    }

    /// <summary>连接断开时调用；只有它仍是该玩家的当前连接时才移除，返回是否移除</summary>
    public bool Unbind(string playerId, Session session)
        => _byPlayer.TryRemove(new KeyValuePair<string, Session>(playerId, session));
}
