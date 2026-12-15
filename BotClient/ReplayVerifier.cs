using System.Net;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using MessagePack;

namespace DiceTycoon.BotClient;

/// <summary>
/// 结果核对：下载服务器写入战绩的回放（种子 + 输入序列），用 Shared 规则直接重放，
/// 与机器人从网络收到的事件逐条比对（按本座位脱敏；截止时间由服务器填写，不参与比较），
/// 并比对最终场面。不一致说明服务器没有严格按 Shared 规则执行，或者事件下发 / 脱敏有误。
/// </summary>
public sealed class ReplayVerifier(Tables tables, HttpClient http)
{
    public enum Outcome { Ok, Skipped, Failed }

    public async Task<(Outcome Outcome, string Detail)> VerifyAsync(string gameId, int seat, IReadOnlyDictionary<long, GameEvent> received, GameSnapshot? finalSnapshot)
    {
        byte[]? bytes = null;
        // 战绩在 GameOver 广播之后写入，稍等片刻
        for (var attempt = 0; attempt < 25 && bytes == null; attempt++)
        {
            var resp = await http.GetAsync($"debug/replay/{gameId}");
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                // 调试接口没开（整个路由都 404）时，第一次就能看出来
                if (attempt == 0 && !await DebugApiEnabledAsync()) return (Outcome.Skipped, "服务器未打开 Server:EnableDebugApi");
                await Task.Delay(200);
                continue;
            }
            resp.EnsureSuccessStatusCode();
            bytes = await resp.Content.ReadAsByteArrayAsync();
        }
        if (bytes == null) return (Outcome.Failed, "5 秒内没有拿到回放");

        var replay = MessagePackSerializer.Deserialize<GameReplay>(bytes, ProtocolSerializer.Options);
        StepResult replayed;
        try
        {
            replayed = ReplayRunner.Run(tables, replay);
        }
        catch (Exception ex)
        {
            return (Outcome.Failed, "重放失败：" + ex.Message);
        }

        var expected = Visibility.RedactAll(replayed.Events, seat).ToDictionary(e => e.Seq);
        if (received.Count == 0) return (Outcome.Failed, "没有收到任何事件");
        foreach (var (seq, actual) in received.OrderBy(kv => kv.Key))
        {
            if (!expected.TryGetValue(seq, out var exp)) return (Outcome.Failed, $"重放中没有 seq={seq}（{actual.GetType().Name}）");
            if (actual is AwaitingInputEvent w) w.DeadlineMs = 0;
            var a = MessagePackSerializer.Serialize(actual, ProtocolSerializer.Options);
            var b = MessagePackSerializer.Serialize(exp, ProtocolSerializer.Options);
            if (!a.AsSpan().SequenceEqual(b))
                return (Outcome.Failed, $"seq={seq} 不一致\n    收到：{Json(actual)}\n    重放：{Json(exp)}");
        }
        if (replayed.State.LastSeq != received.Keys.Max() && received.Values.OfType<GameOverEvent>().Any())
            return (Outcome.Failed, $"最后一条 seq 不一致：收到 {received.Keys.Max()}，重放 {replayed.State.LastSeq}");

        if (finalSnapshot != null)
        {
            var exp = Json(Visibility.Snapshot(replayed.State, seat));
            var act = Json(finalSnapshot);
            if (exp != act) return (Outcome.Failed, $"最终场面不一致\n    客户端：{act}\n    重放：{exp}");
        }
        return (Outcome.Ok, $"{received.Count}/{expected.Count} 条事件一致");
    }

    private async Task<bool> DebugApiEnabledAsync()
    {
        // “接口没开”和“战绩还没写”都是 404，用探测路径 /debug/ping 区分（调试接口打开时返回 200）
        var resp = await http.GetAsync("debug/ping");
        return resp.IsSuccessStatusCode;
    }

    private static string Json<T>(T value) => MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(value, ProtocolSerializer.Options));
}
