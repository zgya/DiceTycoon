using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Board;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;
using MessagePack;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace DiceTycoon.Client.Tests
{
    /// <summary>
    /// EventPlayer：用 Shared 引擎在本地让 AI 打一整局，把座位 0 视角的事件喂给播放器，
    /// 播完后的场面必须与服务器视角的快照逐字节一致（不需要服务器）。
    /// </summary>
    public sealed class EventPlayerTests
    {
        private static Tables _tables;
        private static Tables Tables => _tables ?? (_tables = ConfigBundle.LoadFromResources());

        private sealed class LocalGame
        {
            public GameState State;
            public readonly List<List<GameEvent>> Batches = new List<List<GameEvent>>();
            /// <summary>每批事件之后座位 0 的快照</summary>
            public readonly List<GameSnapshot> Snapshots = new List<GameSnapshot>();
        }

        /// <summary>本地打一局，记录座位 0 收到的每一批（脱敏）事件</summary>
        private static LocalGame Play(ulong seed, int maxSteps = 5000)
        {
            var engine = new GameEngine(Tables, new SeededRandom(seed));
            var agent = new DefaultAgent(Tables);
            var aiRandom = new SeededRandom(seed * 31 + 7);
            var characters = Tables.TbCharacter.DataList.Where(c => c.Enabled).Take(3).Select(c => c.Id).ToArray();
            var setup = new GameSetup
            {
                GameId = "local" + seed,
                MapId = 1,
                Seats = characters.Select((c, i) => new SeatSetup { PlayerId = "p" + i, Nickname = "P" + i, CharacterId = c }).ToList(),
            };
            var game = new LocalGame();
            var start = engine.Start(setup);
            game.State = start.State;
            void Record(List<GameEvent> events)
            {
                game.Batches.Add(Visibility.RedactAll(events, 0));
                game.Snapshots.Add(Visibility.Snapshot(game.State, 0));
            }
            Record(start.Events);
            for (var step = 0; step < maxSteps && game.State.Phase != Phase.GameOver; step++)
            {
                var pending = game.State.Pending;
                var view = GameView.Create(game.State, pending.Seat);
                var intent = agent.Decide(view, pending, aiRandom);
                var r = engine.Apply(game.State, pending.Seat, intent);
                Assert.IsTrue(r.IsOk, $"step {step}: {r.Error}");
                Record(r.Events);
            }
            return game;
        }

        private static string Json(GameSnapshot s) => MessagePackSerializer.ConvertToJson(MessagePackSerializer.Serialize(s, ProtocolSerializer.Options));

        private static GameSnapshot Clone(GameSnapshot s) => MessagePackSerializer.Deserialize<GameSnapshot>(MessagePackSerializer.Serialize(s, ProtocolSerializer.Options), ProtocolSerializer.Options);

        private static async UniTask WaitDrained(EventPlayer player, float timeoutSec = 30)
        {
            var deadline = Time.realtimeSinceStartup + timeoutSec;
            while ((player.Backlog > 0 || player.Current != null) && Time.realtimeSinceStartup < deadline) await UniTask.Yield();
            Assert.AreEqual(0, player.Backlog, "播放器没有播完");
        }

        [TearDown]
        public void TearDown()
        {
            Tween.Speed = 1;
            Tween.Instant = false;
        }

        [UnityTest]
        public IEnumerator 整局事件播放后场面与服务器快照一致() => UniTask.ToCoroutine(async () =>
        {
            var game = Play(11);
            var player = new EventPlayer(Tables);
            var finished = new List<long>();
            player.EventFinished += e => finished.Add(e.Seq);
            player.Reset(0);

            // 在播放前就全部入队：积压很大时应跳过动画
            foreach (var batch in game.Batches) player.Enqueue(batch);
            var total = game.Batches.Sum(b => b.Count);
            Assert.AreEqual(total, player.Backlog);
            Assert.IsTrue(player.InputLocked);

            player.Attach(new PresenterSet());
            await WaitDrained(player);
            player.Detach();

            Assert.AreEqual(Enumerable.Range(1, total).Select(i => (long)i), finished, "事件应按 seq 逐个播放");
            Assert.AreEqual(Json(game.Snapshots.Last()), Json(player.Presented.Snapshot));
            Assert.IsTrue(player.Presented.IsOver);
        });

        [UnityTest]
        public IEnumerator 表现被调用时场面是事件之前的状态且按顺序串行() => UniTask.ToCoroutine(async () =>
        {
            var game = Play(12, maxSteps: 60);
            var player = new EventPlayer(Tables);
            var calls = new List<string>();
            var concurrent = 0;
            var maxConcurrent = 0;

            async UniTask Slow(GameEvent e, DiceTycoon.Shared.Client.ClientGame model, System.Threading.CancellationToken ct)
            {
                Assert.AreEqual(e.Seq - 1, model.LastSeq, $"{e.GetType().Name} 表现时场面应停在上一个事件");
                concurrent++;
                maxConcurrent = Math.Max(maxConcurrent, concurrent);
                calls.Add(e.GetType().Name);
                await UniTask.Yield(ct);
                concurrent--;
            }

            var set = new PresenterSet()
                .Add<DiceRolledEvent>((e, m, ct) => Slow(e, m, ct))
                .Add<PlayerMovedEvent>((e, m, ct) => Slow(e, m, ct));
            player.Reset(0);
            player.Attach(set);
            // 边播边来：一批一批地入队
            foreach (var batch in game.Batches)
            {
                player.Enqueue(batch);
                await UniTask.Yield();
            }
            await WaitDrained(player);
            player.Detach();

            Assert.AreEqual(1, maxConcurrent, "表现必须串行");
            Assert.Greater(calls.Count(c => c == nameof(DiceRolledEvent)), 0);
            Assert.AreEqual(game.Batches.SelectMany(b => b).Count(e => e is DiceRolledEvent || e is PlayerMovedEvent), calls.Count, "每个登记过的事件都应播放一次");
            Assert.AreEqual(Json(game.Snapshots.Last()), Json(player.Presented.Snapshot));
        });

        [UnityTest]
        public IEnumerator 播放中收到快照会取消动画并直接重建() => UniTask.ToCoroutine(async () =>
        {
            var game = Play(13, maxSteps: 80);
            var player = new EventPlayer(Tables);
            var cancelled = 0;
            var rebuilt = 0;
            player.Rebuilt += () => rebuilt++;
            // 移动表现永远播不完，只能被取消
            var set = new PresenterSet().Add<PlayerMovedEvent>(async (e, m, ct) =>
            {
                try { await UniTask.Delay(TimeSpan.FromSeconds(60), DelayType.Realtime, cancellationToken: ct); }
                catch (OperationCanceledException) { cancelled++; throw; }
            });
            player.Reset(0);
            player.Attach(set);
            var half = game.Batches.Count / 2;
            for (var i = 0; i < half; i++) player.Enqueue(game.Batches[i]);

            var deadline = Time.realtimeSinceStartup + 5;
            while (!(player.Current is PlayerMovedEvent) && Time.realtimeSinceStartup < deadline) await UniTask.Yield();
            Assert.IsInstanceOf<PlayerMovedEvent>(player.Current, "应卡在移动表现上");

            // 断线重连：拿到第 half 批之后的快照
            var snap = Clone(game.Snapshots[half - 1]);
            player.Resync(snap);
            Assert.AreEqual(0, player.Backlog, "快照应清空队列");
            var cancelDeadline = Time.realtimeSinceStartup + 2;
            while (cancelled == 0 && Time.realtimeSinceStartup < cancelDeadline) await UniTask.Yield();
            Assert.AreEqual(1, cancelled, "正在播放的动画应被取消");

            // 之后的事件继续正常播放（移动表现换成立即完成）
            player.Detach();
            player.Attach(new PresenterSet());
            for (var i = half; i < game.Batches.Count; i++) player.Enqueue(game.Batches[i]);
            await WaitDrained(player);
            player.Detach();

            Assert.GreaterOrEqual(rebuilt, 2); // Reset + Resync
            Assert.AreEqual(Json(game.Snapshots.Last()), Json(player.Presented.Snapshot));
        });

        [UnityTest]
        public IEnumerator 表现抛异常时记录错误且事件照常应用() => UniTask.ToCoroutine(async () =>
        {
            var game = Play(16, maxSteps: 10);
            var player = new EventPlayer(Tables);
            var thrown = false;
            var set = new PresenterSet().Add<DiceRolledEvent>((e, m, ct) =>
            {
                if (thrown) return UniTask.CompletedTask;
                thrown = true;
                throw new InvalidOperationException("表现出错");
            });
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("表现出错"));
            player.Reset(0);
            player.Attach(set);
            foreach (var b in game.Batches) player.Enqueue(b);
            await WaitDrained(player);
            player.Detach();
            Assert.IsTrue(thrown);
            Assert.AreEqual(Json(game.Snapshots.Last()), Json(player.Presented.Snapshot));
        });

        [Test]
        public void seq断档时按ResyncSource的快照重建_重复事件忽略()
        {
            var game = Play(14, maxSteps: 20);
            var player = new EventPlayer(Tables);
            player.Reset(0);
            player.Enqueue(game.Batches[0]);
            var queued = player.Backlog;

            // 重复入队：忽略
            player.Enqueue(game.Batches[0]);
            Assert.AreEqual(queued, player.Backlog);

            // 跳过一批：断档 → 用最新快照重建
            player.ResyncSource = () => Clone(game.Snapshots[2]);
            player.Enqueue(game.Batches[2]);
            Assert.AreEqual(0, player.Backlog);
            Assert.AreEqual(game.Snapshots[2].Seq, player.Presented.LastSeq);
        }

        [Test]
        public void 积压时加速_严重积压时跳过动画()
        {
            var player = new EventPlayer(Tables) { SpeedUpBacklog = 3, SkipBacklog = 40, MaxSpeed = 4 };
            Assert.AreEqual(1f, player.SpeedFor(0, out var instant), 1e-4);
            Assert.IsFalse(instant);
            Assert.AreEqual(1f, player.SpeedFor(3, out _), 1e-4);
            var s5 = player.SpeedFor(5, out instant);
            Assert.Greater(s5, 1f);
            Assert.IsFalse(instant);
            Assert.Greater(player.SpeedFor(10, out _), s5, "积压越多越快");
            Assert.AreEqual(4f, player.SpeedFor(39, out instant), 1e-4, "封顶");
            Assert.IsFalse(instant);
            player.SpeedFor(40, out instant);
            Assert.IsTrue(instant);
        }

        // ================= 棋盘坐标 =================

        [Test]
        public void 棋盘坐标_格子互不重叠且相邻格子相距一步()
        {
            var layout = new BoardLayout(Tables, 1);
            var tiles = layout.Tiles.ToList();
            Assert.AreEqual(Tables.TbMap.Get(1).TileCount, tiles.Count);
            var positions = tiles.Select(t => layout.TileCenter(t.Index)).ToList();
            Assert.AreEqual(positions.Count, positions.Distinct().Count(), "格子坐标重复");

            // 相邻两格（含首尾）在等距投影下相差 (±W/2, ±H/2)
            for (var i = 0; i < tiles.Count; i++)
            {
                var a = layout.TileCenter(i);
                var b = layout.TileCenter((i + 1) % tiles.Count);
                Assert.AreEqual(layout.TileWidth / 2, Mathf.Abs(a.x - b.x), 1e-4, $"格子 {i}→{i + 1}");
                Assert.AreEqual(layout.TileHeight / 2, Mathf.Abs(a.y - b.y), 1e-4, $"格子 {i}→{i + 1}");
            }

            // 棋盘居中
            var bounds = layout.WorldBounds;
            Assert.AreEqual(0, bounds.center.x, 1e-4);
            Assert.AreEqual(0, bounds.center.y, 1e-4);
        }

        [Test]
        public void 棋盘坐标_棋子按顺时针前进()
        {
            // 屏幕上从起点出发：沿环绕中心的角度应单调递减（顺时针）
            var layout = new BoardLayout(Tables, 1);
            var total = 0f;
            for (var i = 0; i < layout.TileCount; i++)
            {
                var a = layout.TileCenter(i);
                var b = layout.TileCenter((i + 1) % layout.TileCount);
                total += Mathf.DeltaAngle(Mathf.Atan2(a.y, a.x) * Mathf.Rad2Deg, Mathf.Atan2(b.y, b.x) * Mathf.Rad2Deg);
            }
            Assert.AreEqual(-360f, total, 1f, "绕一圈应是顺时针 360°");
        }

        [Test]
        public void 同一格的多个棋子互相错开()
        {
            var layout = new BoardLayout(Tables, 1);
            var p = Enumerable.Range(0, 3).Select(s => layout.PawnPosition(5, s, 3)).ToList();
            Assert.AreEqual(3, p.Distinct().Count());
            foreach (var x in p) Assert.Less(Vector3.Distance(x, layout.TileCenter(5)), layout.TileWidth / 2);
        }
    }
}
