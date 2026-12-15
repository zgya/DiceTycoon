using Microsoft.EntityFrameworkCore;

namespace DiceTycoon.Server.Data;

/// <summary>服务器数据库（SQLite + EF Core）：账号、战绩</summary>
public sealed class ServerDb(DbContextOptions<ServerDb> options) : DbContext(options)
{
    public DbSet<PlayerAccount> Players => Set<PlayerAccount>();
    public DbSet<GameRecord> GameRecords => Set<GameRecord>();
    public DbSet<GameRecordPlayer> GameRecordPlayers => Set<GameRecordPlayer>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<PlayerAccount>(e =>
        {
            e.HasKey(x => x.PlayerId);
            e.HasIndex(x => x.DeviceId).IsUnique();
        });
        b.Entity<GameRecord>(e =>
        {
            e.HasKey(x => x.GameId);
            e.HasMany(x => x.Players).WithOne().HasForeignKey(x => x.GameId);
        });
        b.Entity<GameRecordPlayer>(e =>
        {
            e.HasKey(x => new { x.GameId, x.Seat });
            e.HasIndex(x => x.PlayerId);
        });
    }
}

/// <summary>玩家账号（游客：一个设备 ID 对应一个账号）</summary>
public sealed class PlayerAccount
{
    public string PlayerId { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string Nickname { get; set; } = "";
    /// <summary>最近一次登录签发的 Token（预留给后续的 Token 续登）</summary>
    public string Token { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastLoginAt { get; set; }
}

/// <summary>一局的战绩</summary>
public sealed class GameRecord
{
    public string GameId { get; set; } = "";
    public int MapId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public int TotalRounds { get; set; }
    /// <summary>结束原因（GameOverReason 的名字）</summary>
    public string Reason { get; set; } = "";
    /// <summary>回放（MessagePack 序列化的 GameReplay：种子 + 输入序列），可完全重现这一局</summary>
    public byte[]? Replay { get; set; }
    public List<GameRecordPlayer> Players { get; set; } = new();
}

/// <summary>一局中每个座位的结果</summary>
public sealed class GameRecordPlayer
{
    public string GameId { get; set; } = "";
    public int Seat { get; set; }
    public string PlayerId { get; set; } = "";
    public string Nickname { get; set; } = "";
    public bool IsAI { get; set; }
    public int CharacterId { get; set; }
    public int Rank { get; set; }
    public int TotalAssets { get; set; }
    public int Cash { get; set; }
    public int? BankruptRound { get; set; }
}
