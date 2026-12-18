using System.Diagnostics;
using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;

namespace DiceTycoon.BotClient;

/// <summary>
/// 一个机器人：登录 → 开始匹配 → 选角 → 对局（从收到的事件重建 GameView，交给 IPlayerAgent 决策）→ 结束后下一局。
/// 可按概率在对局中途断线，然后重新登录并按 lastSeq 重连。
/// </summary>
public sealed class Bot(int index, BotOptions options, Tables tables, IPlayerAgent agent, BotStats stats, ReplayVerifier? verifier)
{
    private readonly IRandom _random = new SeededRandom(options.Seed * 1_000_003UL + (ulong)index);
    private readonly List<Task> _verifications = new();
    private BotConnection? _conn;
    private string _playerId = "";

    private TimeSpan Stall => TimeSpan.FromSeconds(options.StallSec);
    private string DeviceId => $"{options.Prefix}-{index:D3}";

    /// <summary>后台核对任务（全部局打完后等待）</summary>
    public IReadOnlyList<Task> Verifications => _verifications;

    public async Task RunAsync()
    {
        try
        {
            _conn = await ConnectAndLoginAsync();
            for (var g = 0; g < options.Games; g++)
                await PlayOneGameAsync(g);
        }
        catch (TimeoutException ex)
        {
            stats.Stall(index, ex.Message);
        }
        catch (Exception ex)
        {
            stats.Anomaly(index, $"异常：{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (_conn != null) await _conn.DisposeAsync();
        }
    }

    private async Task<BotConnection> ConnectAndLoginAsync(Action<LoginResp>? onLogin = null)
    {
        var conn = await BotConnection.ConnectAsync(options.ServerUri, CancellationToken.None);
        var login = await conn.RequestAsync<LoginReq, LoginResp>(new LoginReq { DeviceId = DeviceId, ClientVersion = "bot", ProtocolVersion = ProtocolInfo.Version, Nickname = $"机器人{index}" }, Stall);
        if (login.Error != ErrorCode.Ok) throw new InvalidOperationException("登录失败：" + login.Error);
        _playerId = login.PlayerId;
        onLogin?.Invoke(login);
        return conn;
    }

    /// <summary>匹配和选角阶段之外收到的消息：只有错误和被踢需要关注</summary>
    private void Unexpected(BotConnection.Message m)
    {
        switch (m.Body)
        {
            case ErrorPush e: stats.Anomaly(index, $"ErrorPush {e.Error} {e.Message}"); break;
            case KickedPush k: stats.Anomaly(index, $"被踢下线 {k.Reason}"); break;
        }
    }

    private async Task PlayOneGameAsync(int gameNo)
    {
        var conn = _conn!;
        var sw = Stopwatch.StartNew();

        // ---------- 匹配 ----------
        var start = await conn.RequestAsync<MatchStartReq, MatchStartResp>(new MatchStartReq { MapId = options.MapId }, Stall);
        if (start.Error != ErrorCode.Ok) throw new InvalidOperationException("开始匹配失败：" + start.Error);
        var found = await conn.WaitForAsync<MatchFoundPush>(Stall, onOther: Unexpected);
        stats.Match(found.MatchId, found.Players);
        var mySeat = found.YourSeat;
        if (found.Players[mySeat].PlayerId != _playerId) stats.Anomaly(index, $"MatchFound 座位 {mySeat} 不是自己");

        // ---------- 选角：随机选一个还没人选的 ----------
        var cs = await conn.WaitForAsync<CharSelectStartPush>(Stall, onOther: Unexpected);
        var taken = new HashSet<int>();
        CharSelectDonePush? done = null;
        void OnSelectMessage(BotConnection.Message m)
        {
            switch (m.Body)
            {
                case CharSelectUpdatePush u: taken.Add(u.CharacterId); break;
                case CharSelectDonePush d: done = d; break;
                default: Unexpected(m); break;
            }
        }
        while (done == null)
        {
            var free = cs.AvailableCharacterIds.Where(id => !taken.Contains(id)).ToList();
            if (free.Count == 0) break;
            var pick = free[_random.Next(0, free.Count)];
            var resp = await conn.RequestAsync<CharSelectReq, CharSelectResp>(new CharSelectReq { MatchId = found.MatchId, CharacterId = pick }, Stall);
            // 等待响应期间到达的选角推送（别人选了什么、选角结束）
            conn.DrainStash(OnSelectMessage);
            if (resp.Error == ErrorCode.Ok) break;
            if (resp.Error == ErrorCode.CharacterTaken) { taken.Add(pick); continue; }
            if (resp.Error == ErrorCode.CharSelectClosed) break;
            stats.Anomaly(index, "选角失败：" + resp.Error);
            break;
        }
        done ??= await conn.WaitForAsync<CharSelectDonePush>(Stall, onOther: OnSelectMessage);
        var assignments = done.Assignments;
        if (assignments.Select(a => a.CharacterId).Distinct().Count() != assignments.Count) stats.Anomaly(index, "选角结果有重复角色");

        // ---------- 对局 ----------
        var model = new ClientGame(tables, mySeat);
        var received = new Dictionary<long, GameEvent>();
        string? gameId = null;
        long lastAwaitSeq = 0, lastActedSeq = 0;
        var intentInFlight = false;
        var actions = 0;
        var disconnectAt = _random.Next(0, 1_000_000) < options.DisconnectRate * 1_000_000 ? _random.Next(1, 30) : -1;
        var endedOffline = false;

        void ApplyEvents(IEnumerable<GameEvent> events)
        {
            foreach (var e in events)
            {
                received[e.Seq] = e;
                if (e is GameStartedEvent gs) gameId = gs.GameId;
                model.Apply(e);
                if (e is AwaitingInputEvent w && w.Seat == mySeat) lastAwaitSeq = w.Seq;
            }
        }

        while (!model.IsOver)
        {
            // 轮到自己且没有未完成的请求：决策
            if (!intentInFlight && model.Started && model.Pending?.Seat == mySeat && lastAwaitSeq > lastActedSeq)
            {
                if (actions + 1 == disconnectAt)
                {
                    disconnectAt = -1;
                    endedOffline = await DisconnectAndReconnectAsync(gameId!, model, m =>
                    {
                        model = m.Model ?? model;
                        if (m.Events != null) ApplyEvents(m.Events);
                        if (m.Snapshot) lastAwaitSeq = model.Pending?.Seat == mySeat ? model.LastSeq : lastAwaitSeq;
                    });
                    conn = _conn!;
                    if (endedOffline) break;
                    continue;
                }

                if (options.ThinkMs > 0) await Task.Delay(options.ThinkMs);
                var view = model.ToView();
                var intent = agent.Decide(view, view.State.Pending, _random);
                lastActedSeq = lastAwaitSeq;
                intentInFlight = true;
                actions++;
                stats.Intent();
                await conn.SendAsync(new IntentReq { GameId = gameId, Intent = intent });
                continue;
            }

            var msg = await conn.ReceiveAsync(Stall) ?? throw new IOException("连接被服务器关闭");
            switch (msg.Body)
            {
                case GameEventsPush push:
                    if (gameId != null && push.GameId != gameId) stats.Anomaly(index, $"收到其他对局的事件 {push.GameId}");
                    ApplyEvents(push.Events);
                    break;
                case IntentResp ir:
                    intentInFlight = false;
                    if (ir.Error != ErrorCode.Ok) stats.Anomaly(index, $"Intent 被拒绝：{ir.Error}（seq={model.LastSeq} phase={model.Snapshot?.Phase}）");
                    break;
                default:
                    Unexpected(msg);
                    break;
            }
        }

        // ---------- 结束 ----------
        if (gameId == null) throw new InvalidOperationException("没有收到 GameStarted");
        var over = received.Values.OfType<GameOverEvent>().FirstOrDefault();
        if (over != null)
        {
            var rank = over.Rankings.First(r => r.Seat == mySeat).Rank;
            var character = assignments.First(a => a.Seat == mySeat).CharacterId;
            stats.Result(new BotStats.GameResult(gameId, index, mySeat, character, rank, over.TotalRounds, over.Reason, sw.Elapsed));
            if (options.Verbose)
                Console.WriteLine($"  bot{index} 第 {gameNo + 1} 局 {gameId[..10]} 座位 {mySeat} 角色 {character} 第 {rank} 名，{over.TotalRounds} 轮，{actions} 次操作，{sw.Elapsed.TotalSeconds:0.0}s");
        }

        // 后台核对，不耽误下一局排队（排队时间影响匹配分组）
        if (verifier != null)
        {
            var snapshot = endedOffline ? null : model.Snapshot;
            var id = gameId;
            _verifications.Add(Task.Run(async () =>
            {
                try
                {
                    var (outcome, detail) = await verifier.VerifyAsync(id, mySeat, received, snapshot);
                    if (outcome == ReplayVerifier.Outcome.Ok) stats.VerifyOk();
                    else if (outcome == ReplayVerifier.Outcome.Skipped) stats.VerifySkip();
                    else stats.Anomaly(index, $"核对失败 {id}：{detail}");
                }
                catch (Exception ex)
                {
                    stats.Anomaly(index, $"核对异常 {id}：{ex.Message}");
                }
            }));
        }
    }

    private sealed record Resync(ClientGame? Model, List<GameEvent>? Events, bool Snapshot);

    /// <summary>模拟掉线：断开 → 等一会 → 重新登录 → ReconnectReq(lastSeq)。返回 true 表示离线期间对局已经结束</summary>
    private async Task<bool> DisconnectAndReconnectAsync(string gameId, ClientGame model, Action<Resync> apply)
    {
        _conn!.Abort();
        await _conn.DisposeAsync();
        // 一半短断线（通常走补发），一半长断线（离线期间事件多，通常走快照）
        await Task.Delay(_random.Next(0, 2) == 0 ? _random.Next(20, 100) : _random.Next(500, 1500));

        LoginResp? login = null;
        _conn = await ConnectAndLoginAsync(l => login = l);
        if (login!.ActiveGameId == null)
        {
            // 离线期间对局结束（服务器托管打完）
            stats.EndedOffline();
            return true;
        }
        if (login.ActiveGameId != gameId) stats.Anomaly(index, $"重新登录返回的对局不对：{login.ActiveGameId}");

        var resp = await _conn.RequestAsync<ReconnectReq, ReconnectResp>(new ReconnectReq { GameId = gameId, LastSeq = model.LastSeq }, Stall);
        if (resp.Error != ErrorCode.Ok) throw new InvalidOperationException("重连失败：" + resp.Error);
        stats.Reconnected(resp.Mode);
        if (resp.Mode == ReconnectMode.Delta) apply(new Resync(null, resp.Events, false));
        else apply(new Resync(ClientGame.FromSnapshot(tables, resp.Snapshot), null, true));
        if (options.Verbose) Console.WriteLine($"  bot{index} 断线重连（{resp.Mode}，lastSeq={model.LastSeq}）");
        return false;
    }
}
