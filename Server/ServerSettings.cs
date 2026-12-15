using DiceTycoon.Config;

namespace DiceTycoon.Server;

/// <summary>
/// 服务器运行参数。默认全部来自配表（constants / ai_config），集成测试可以覆盖个别值。
/// </summary>
public sealed class ServerSettings
{
    public int PlayerCount { get; set; } = 3;
    public TimeSpan TurnTimeout { get; set; } = TimeSpan.FromSeconds(15);
    public int TimeoutsToHost { get; set; } = 2;
    public TimeSpan MatchFillTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan CharSelectDuration { get; set; } = TimeSpan.FromSeconds(10);
    public TimeSpan ReconnectHold { get; set; } = TimeSpan.FromSeconds(120);
    public TimeSpan HeartbeatTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public int MaxMsgPerSec { get; set; } = 5;
    public int DeltaReplayMaxEvents { get; set; } = 50;

    /// <summary>事件表现时长预算（键为事件名去掉 Event 后缀；MoveStep 按每走一格计）</summary>
    public Dictionary<string, int> AnimBudgetMs { get; set; } = new();
    public int AnimBudgetCapMs { get; set; } = 8000;

    /// <summary>表现预算倍率（回归测试 / 压测时调成 0 加快 AI 节奏；正式环境为 1）</summary>
    public double AnimBudgetScale { get; set; } = 1;

    /// <summary>AI / 托管玩家的思考延迟（在动画预算之后）</summary>
    public int ThinkDelayMinMs { get; set; } = 1000;
    public int ThinkDelayMaxMs { get; set; } = 2000;

    /// <summary>对局结束后房间保留多久（供重连查看结算）</summary>
    public TimeSpan RoomKeepAfterGameOver { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>单条消息的最大字节数</summary>
    public int MaxMessageBytes { get; set; } = 64 * 1024;

    public static ServerSettings FromTables(Tables tables)
    {
        var c = tables.TbConstant;
        var ai = tables.TbAiConfig;
        return new ServerSettings
        {
            PlayerCount = c.PlayerCount,
            TurnTimeout = TimeSpan.FromSeconds(c.TurnTimeoutSec),
            TimeoutsToHost = c.TimeoutsToHost,
            MatchFillTimeout = TimeSpan.FromSeconds(c.MatchFillTimeoutSec),
            CharSelectDuration = TimeSpan.FromSeconds(c.CharSelectSec),
            ReconnectHold = TimeSpan.FromSeconds(c.ReconnectHoldSec),
            HeartbeatTimeout = TimeSpan.FromSeconds(c.HeartbeatTimeoutSec),
            MaxMsgPerSec = c.MaxMsgPerSec,
            DeltaReplayMaxEvents = c.DeltaReplayMaxEvents,
            AnimBudgetMs = new Dictionary<string, int>(c.AnimBudgetMs),
            AnimBudgetCapMs = c.AnimBudgetCapMs,
            ThinkDelayMinMs = ai.ThinkDelayMinMs,
            ThinkDelayMaxMs = ai.ThinkDelayMaxMs,
        };
    }
}
