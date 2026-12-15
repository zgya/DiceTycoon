using System.Collections.Concurrent;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.BotClient;

/// <summary>所有机器人共享的统计（线程安全）</summary>
public sealed class BotStats
{
    public sealed record GameResult(string GameId, int Bot, int Seat, int CharacterId, int Rank, int TotalRounds, GameOverReason Reason, TimeSpan Duration);

    private readonly ConcurrentQueue<string> _anomalies = new();
    private readonly ConcurrentDictionary<string, List<MatchPlayer>> _matches = new();
    private readonly ConcurrentQueue<GameResult> _results = new();
    private int _intents;
    private int _reconnectDelta;
    private int _reconnectSnapshot;
    private int _endedWhileOffline;
    private int _verified;
    private int _verifySkipped;
    private int _stalls;

    public IReadOnlyCollection<string> Anomalies => _anomalies;
    public IReadOnlyDictionary<string, List<MatchPlayer>> Matches => _matches;
    public IReadOnlyCollection<GameResult> Results => _results;
    public int Intents => _intents;
    public int ReconnectDelta => _reconnectDelta;
    public int ReconnectSnapshot => _reconnectSnapshot;
    public int EndedWhileOffline => _endedWhileOffline;
    public int Verified => _verified;
    public int VerifySkipped => _verifySkipped;
    public int Stalls => _stalls;

    public void Anomaly(int bot, string message)
    {
        _anomalies.Enqueue($"[bot{bot}] {message}");
        Console.WriteLine($"  ! bot{bot}: {message}");
    }

    public void Stall(int bot, string message)
    {
        Interlocked.Increment(ref _stalls);
        Anomaly(bot, "卡死：" + message);
    }

    public void Match(string matchId, List<MatchPlayer> players) => _matches.TryAdd(matchId, players);
    public void Intent() => Interlocked.Increment(ref _intents);
    public void Reconnected(ReconnectMode mode)
    {
        if (mode == ReconnectMode.Delta) Interlocked.Increment(ref _reconnectDelta);
        else Interlocked.Increment(ref _reconnectSnapshot);
    }
    public void EndedOffline() => Interlocked.Increment(ref _endedWhileOffline);
    public void Result(GameResult r) => _results.Enqueue(r);
    public void VerifyOk() => Interlocked.Increment(ref _verified);
    public void VerifySkip() => Interlocked.Increment(ref _verifySkipped);
}
