using System.Security.Cryptography;
using DiceTycoon.Server.Data;
using DiceTycoon.Shared.Protocol;
using Microsoft.EntityFrameworkCore;

namespace DiceTycoon.Server.Auth;

public sealed record AuthResult(ErrorCode Error, string PlayerId = "", string Token = "", string Nickname = "")
{
    public static AuthResult Fail(ErrorCode error) => new(error);
}

/// <summary>
/// 登录方式的抽象。当前只有游客登录（设备 ID）；以后接入渠道账号时新增实现即可，网关不用改。
/// </summary>
public interface IAuthProvider
{
    Task<AuthResult> AuthenticateAsync(LoginReq req, CancellationToken ct);
}

/// <summary>游客登录：设备 ID → PlayerId；每次登录重新签发 Token</summary>
public sealed class GuestAuthProvider(IDbContextFactory<ServerDb> dbFactory, TimeProvider time, ILogger<GuestAuthProvider> log) : IAuthProvider
{
    public const int MaxDeviceIdLength = 128;
    public const int MaxNicknameLength = 16;

    public async Task<AuthResult> AuthenticateAsync(LoginReq req, CancellationToken ct)
    {
        var deviceId = req.DeviceId?.Trim();
        if (string.IsNullOrEmpty(deviceId) || deviceId.Length > MaxDeviceIdLength) return AuthResult.Fail(ErrorCode.TokenInvalid);

        var now = time.GetUtcNow();
        var nickname = CleanNickname(req.Nickname);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await db.Players.FirstOrDefaultAsync(p => p.DeviceId == deviceId, ct);
        if (account == null)
        {
            var playerId = "p-" + Guid.NewGuid().ToString("N");
            account = new PlayerAccount
            {
                PlayerId = playerId,
                DeviceId = deviceId,
                Nickname = nickname ?? "玩家" + playerId[^4..],
                CreatedAt = now,
            };
            db.Players.Add(account);
            log.LogInformation("新游客账号 {PlayerId}", playerId);
        }
        else if (nickname != null)
        {
            account.Nickname = nickname;
        }
        account.Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        account.LastLoginAt = now;
        await db.SaveChangesAsync(ct);
        return new AuthResult(ErrorCode.Ok, account.PlayerId, account.Token, account.Nickname);
    }

    private static string? CleanNickname(string? nickname)
    {
        var n = nickname?.Trim();
        if (string.IsNullOrEmpty(n)) return null;
        return n.Length > MaxNicknameLength ? n[..MaxNicknameLength] : n;
    }
}
