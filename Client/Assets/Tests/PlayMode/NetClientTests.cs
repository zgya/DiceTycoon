using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Shared.Protocol;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace DiceTycoon.Client.Tests
{
    /// <summary>
    /// 连接本机服务器的 PlayMode 测试。先运行仓库根目录的 run-server.bat（默认 ws://127.0.0.1:5294/ws）。
    /// 其他地址用环境变量 DT_TEST_SERVER 指定。
    /// </summary>
    public sealed class NetClientTests
    {
        private NetClient _net;

        private static string ServerUrl
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("DT_TEST_SERVER");
                return string.IsNullOrEmpty(env) ? DiceTycoon.Launcher.HotUpdateInfo.LocalServerUrl : AppSettings.NormalizeServerUrl(env);
            }
        }

        [SetUp]
        public void SetUp()
        {
            _net = new GameObject("NetClientTest").AddComponent<NetClient>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_net != null)
            {
                _net.Disconnect();
                Object.Destroy(_net.gameObject);
            }
        }

        private static LoginReq NewLogin() => new LoginReq
        {
            DeviceId = "playmode-" + Guid.NewGuid().ToString("N").Substring(0, 12),
            ClientVersion = Application.version,
            Nickname = "测试玩家",
        };

        private async UniTask<LoginResp> ConnectOrFailAsync()
        {
            try
            {
                return await _net.ConnectAsync(ServerUrl, NewLogin());
            }
            catch (Exception ex) when (ex is NetDisconnectedException || ex is NetTimeoutException)
            {
                Assert.Fail($"连接不到 {ServerUrl}：{ex.Message}\n请先在仓库根目录运行 run-server.bat");
                throw;
            }
        }

        [UnityTest]
        public IEnumerator 连接本机服务器并游客登录成功() => UniTask.ToCoroutine(async () =>
        {
            var loggedIn = 0;
            _net.LoggedIn += (_, reconnect) => { if (!reconnect) loggedIn++; };

            var resp = await ConnectOrFailAsync();

            Assert.AreEqual(ErrorCode.Ok, resp.Error);
            Assert.IsFalse(string.IsNullOrEmpty(resp.PlayerId), "PlayerId 为空");
            Assert.IsFalse(string.IsNullOrEmpty(resp.Nickname), "昵称为空");
            Assert.IsTrue(string.IsNullOrEmpty(resp.ActiveGameId), "新账号不应有进行中的对局");
            Assert.AreEqual(NetState.Online, _net.State);
            Assert.AreEqual(1, loggedIn);
            Assert.AreSame(resp, _net.Login);

            // 登录后立即发心跳对时：几秒内应完成
            var deadline = Time.realtimeSinceStartup + 5;
            while (!_net.Clock.Synced && Time.realtimeSinceStartup < deadline) await UniTask.Yield();
            Assert.IsTrue(_net.Clock.Synced, "心跳对时没有完成");
            Assert.Less(Math.Abs(_net.Clock.NowMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), 60_000, "本机服务器时钟偏差不应超过 1 分钟");
        });

        [UnityTest]
        public IEnumerator 请求响应按ReqId匹配且推送按类型派发() => UniTask.ToCoroutine(async () =>
        {
            await ConnectOrFailAsync();
            MatchStatusPush status = null;
            using (_net.On<MatchStatusPush>(p => status = p))
            {
                var start = await _net.RequestAsync<MatchStartReq, MatchStartResp>(new MatchStartReq { MapId = 1 });
                Assert.AreEqual(ErrorCode.Ok, start.Error);

                var deadline = Time.realtimeSinceStartup + 5;
                while (status == null && Time.realtimeSinceStartup < deadline) await UniTask.Yield();
                Assert.NotNull(status, "没有收到 MatchStatusPush");
                Assert.GreaterOrEqual(status.MatchedCount, 1);

                // 重复开始匹配：服务器返回错误码（不应影响后续请求）
                var again = await _net.RequestAsync<MatchStartReq, MatchStartResp>(new MatchStartReq { MapId = 1 });
                Assert.AreEqual(ErrorCode.AlreadyInQueue, again.Error);

                var cancel = await _net.RequestAsync<MatchCancelReq, MatchCancelResp>(new MatchCancelReq());
                Assert.AreEqual(ErrorCode.Ok, cancel.Error);
            }
        });

        [UnityTest]
        public IEnumerator 服务器不可达时连接失败并回到Offline() => UniTask.ToCoroutine(async () =>
        {
            _net.Options.ConnectTimeout = 3;
            var failed = false;
            try
            {
                // 端口 1 上没有服务
                await _net.ConnectAsync("ws://127.0.0.1:1/ws", NewLogin());
            }
            catch (Exception ex) when (ex is NetDisconnectedException || ex is NetTimeoutException)
            {
                failed = true;
            }
            Assert.IsTrue(failed);
            Assert.AreEqual(NetState.Offline, _net.State);
        });

        [UnityTest]
        public IEnumerator 意外断线后自动重连并重新登录() => UniTask.ToCoroutine(async () =>
        {
            _net.Options.BackoffBase = 0.2f;
            var first = await ConnectOrFailAsync();
            LoginResp relogin = null;
            _net.LoggedIn += (resp, reconnect) => { if (reconnect) relogin = resp; };

            // 模拟网络断开：把“收不到消息就断开”的阈值调到极小，触发断线检测
            _net.Options.DeadTimeout = 0.01f;
            var killDeadline = Time.realtimeSinceStartup + 5;
            while (_net.State == NetState.Online && Time.realtimeSinceStartup < killDeadline) await UniTask.Yield();
            _net.Options.DeadTimeout = 15;
            Assert.AreEqual(NetState.Reconnecting, _net.State, "断线后应进入自动重连");

            var deadline = Time.realtimeSinceStartup + 10;
            while (relogin == null && Time.realtimeSinceStartup < deadline) await UniTask.Yield();
            Assert.NotNull(relogin, "没有自动重连");
            Assert.AreEqual(NetState.Online, _net.State);
            Assert.AreEqual(first.PlayerId, relogin.PlayerId, "重连后应是同一账号");
            Assert.GreaterOrEqual(_net.ReconnectAttempts, 1);
        });
    }

    /// <summary>不需要服务器的纯逻辑测试</summary>
    public sealed class NetLogicTests
    {
        [TestCase("192.168.1.5", "ws://192.168.1.5:5294/ws")]
        [TestCase("192.168.1.5:6000", "ws://192.168.1.5:6000/ws")]
        [TestCase(" ws://10.0.0.2:5294/ws ", "ws://10.0.0.2:5294/ws")]
        [TestCase("http://10.0.0.2:7000/ws", "ws://10.0.0.2:7000/ws")]
        [TestCase("wss://example.com", "wss://example.com:5294/ws")]
        [TestCase("localhost", "ws://localhost:5294/ws")]
        public void 服务器地址规范化(string input, string expected)
        {
            Assert.AreEqual(expected, AppSettings.NormalizeServerUrl(input));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("ws://")]
        public void 无效地址返回null(string input)
        {
            Assert.IsNull(AppSettings.NormalizeServerUrl(input));
        }

        [Test]
        public void 退避时间指数增长并封顶()
        {
            Assert.AreEqual(0.5f, Backoff.GetDelay(0, 0.5f, 10, 0.5f), 1e-4);
            Assert.AreEqual(1f, Backoff.GetDelay(1, 0.5f, 10, 0.5f), 1e-4);
            Assert.AreEqual(4f, Backoff.GetDelay(3, 0.5f, 10, 0.5f), 1e-4);
            Assert.AreEqual(10f, Backoff.GetDelay(10, 0.5f, 10, 0.5f), 1e-4);
            Assert.AreEqual(10f, Backoff.GetDelay(1000, 0.5f, 10, 0.5f), 1e-4);
            Assert.AreEqual(8f, Backoff.GetDelay(10, 0.5f, 10, 0f), 1e-4);
            Assert.AreEqual(12f, Backoff.GetDelay(10, 0.5f, 10, 1f), 1e-4);
        }

        [Test]
        public void 时钟对时取往返中点()
        {
            var clock = new ServerClock();
            // 本地 1000 发出，服务器在 5050 收到，本地 1100 收到回包：rtt=100，offset=5050+50-1100=4000
            clock.AddSample(1000, 5050, 1100);
            Assert.IsTrue(clock.Synced);
            Assert.AreEqual(4000, clock.OffsetMs);
            Assert.AreEqual(100, clock.LastRttMs);
        }

        [Test]
        public void 协议在Unity中可以序列化往返()
        {
            // 确认 MessagePack 源码生成的格式化器在 Unity 编译的 Shared 里可用（IL2CPP 同样依赖它）
            var frame = ProtocolSerializer.Pack(new LoginReq { DeviceId = "d", ClientVersion = "v", Nickname = "昵称" }, 7);
            var body = ProtocolSerializer.Unpack(frame, out var env);
            Assert.AreEqual(7u, env.ReqId);
            Assert.AreEqual(MsgType.LoginReq, env.Type);
            Assert.AreEqual("昵称", ((LoginReq)body).Nickname);
        }
    }
}
