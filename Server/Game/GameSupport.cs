using System.Security.Cryptography;
using DiceTycoon.Server.Data;
using DiceTycoon.Shared.Protocol;
using Microsoft.EntityFrameworkCore;

namespace DiceTycoon.Server.Game;

/// <summary>服务器随机种子：来自系统密码学随机数，只在服务器生成</summary>
public static class RandomSeed
{
    public static ulong Next() => BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8));
}

/// <summary>表现时长预算（Architecture.md §5.3）：按事件类型累加配表估算值，封顶 animBudgetCapMs</summary>
public static class AnimBudget
{
    public const string MoveStepKey = "MoveStep";

    public static int Compute(IEnumerable<GameEvent> events, ServerSettings settings)
    {
        var total = 0;
        foreach (var e in events)
        {
            var name = e.GetType().Name;
            if (name.EndsWith("Event", StringComparison.Ordinal)) name = name[..^5];
            if (settings.AnimBudgetMs.TryGetValue(name, out var ms)) total += ms;
            if (e is PlayerMovedEvent moved && moved.Path != null && settings.AnimBudgetMs.TryGetValue(MoveStepKey, out var step))
                total += step * moved.Path.Count;
        }
        return (int)(Math.Min(total, settings.AnimBudgetCapMs) * settings.AnimBudgetScale);
    }
}

/// <summary>战绩存储</summary>
public interface IGameRecordStore
{
    Task SaveAsync(GameRecord record, CancellationToken ct = default);
}

public sealed class EfGameRecordStore(IDbContextFactory<ServerDb> dbFactory) : IGameRecordStore
{
    public async Task SaveAsync(GameRecord record, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        db.GameRecords.Add(record);
        await db.SaveChangesAsync(ct);
    }
}
