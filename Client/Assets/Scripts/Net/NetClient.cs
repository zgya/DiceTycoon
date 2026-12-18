using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using DiceTycoon.Shared.Protocol;
using NativeWebSocket;
using UnityEngine;

namespace DiceTycoon.Client.Net
{
    /// <summary>
    /// 与服务器的唯一连接（见 docs/Architecture.md §3）。
    /// - 收到的帧在 Update 里派发，所有回调都在主线程；
    /// - 请求-响应按 Envelope.ReqId 匹配，同一 ReqId 的 ErrorPush 视为请求失败；
    /// - 心跳维持连接并对时；长时间收不到消息视为断线；
    /// - 登录成功后意外断线会按指数退避自动重连并重新登录，然后发出 LoggedIn(isReconnect = true)，
    ///   由 GameSession 接着发 ReconnectReq 恢复对局。
    /// </summary>
    public sealed class NetClient : MonoBehaviour
    {
        /// <summary>一条 WebSocket 连接。旧连接的迟到回调按 Id 过滤掉</summary>
        private sealed class Connection
        {
            public int Id;
            public WebSocket Socket;
            public UniTaskCompletionSource<bool> Opened = new UniTaskCompletionSource<bool>();
            public bool Closed;
            public bool IsOpen;
            /// <summary>已判定为死连接、正在中断（避免每帧重复处理）</summary>
            public bool Killing;
            public string LastError;
        }

        private sealed class PendingRequest
        {
            public UniTaskCompletionSource<object> Source;
            public string Name;
        }

        public NetOptions Options = new NetOptions();

        public NetState State { get; private set; } = NetState.Offline;
        public string ServerUrl { get; private set; }
        /// <summary>最近一次登录响应</summary>
        public LoginResp Login { get; private set; }
        public ServerClock Clock { get; } = new ServerClock();
        public bool IsOnline => State == NetState.Online;
        /// <summary>当前这轮自动重连已尝试的次数</summary>
        public int ReconnectAttempts { get; private set; }

        public event Action<NetState> StateChanged;
        /// <summary>登录成功（首次或重连后）。第二个参数表示是否为自动重连</summary>
        public event Action<LoginResp, bool> LoggedIn;
        /// <summary>被服务器踢下线（例如同一账号在别处登录），不会自动重连</summary>
        public event Action<KickedPush> Kicked;
        /// <summary>自动重连时登录被拒，已放弃重连</summary>
        public event Action<ErrorCode> ReconnectRejected;

        private readonly Dictionary<Type, List<Action<object>>> _handlers = new Dictionary<Type, List<Action<object>>>();
        private readonly Dictionary<uint, PendingRequest> _pending = new Dictionary<uint, PendingRequest>();
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private Connection _conn;
        private int _nextConnId;
        private uint _nextReqId;
        private LoginReq _loginReq;
        private bool _autoReconnect;
        private int _reconnectLoopId;
        private double _lastReceiveTime;
        private double _lastHeartbeatTime;

        private static double Now => Time.realtimeSinceStartupAsDouble;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>调试用：模拟断网到这个时间点（期间所有连接尝试都失败）</summary>
        private double _debugOutageUntil;

        /// <summary>
        /// 调试用：立刻掐断当前连接（和真实断网一样走自动重连），并在 seconds 秒内让重连失败。
        /// 服务器会因为连接关闭把本座位标为掉线并托管；超过 ReconnectHold（120 秒）席位释放。
        /// </summary>
        public void DebugSimulateOutage(float seconds)
        {
            _debugOutageUntil = Now + seconds;
            var conn = _conn;
            if (conn == null || conn.Closed) return;
            Debug.LogWarning($"[Net] 调试：模拟断网 {seconds:0} 秒");
            conn.LastError = "调试：模拟断网";
            try { conn.Socket.CancelConnection(); } catch (Exception) { }
        }
#endif

        // ================= 公共接口 =================

        /// <summary>
        /// 连接并登录。成功后进入 Online，此后意外断线会自动重连。
        /// 登录被拒抛 NetException，连不上抛 NetDisconnectedException / NetTimeoutException。
        /// </summary>
        public async UniTask<LoginResp> ConnectAsync(string url, LoginReq login, CancellationToken ct = default)
        {
            if (login == null) throw new ArgumentNullException(nameof(login));
            Disconnect();
            ServerUrl = url;
            _loginReq = login;
            SetState(NetState.Connecting);
            try
            {
                var resp = await OpenAndLoginAsync(url, login, ct);
                _autoReconnect = true;
                SetState(NetState.Online);
                RaiseLoggedIn(resp, false);
                return resp;
            }
            catch
            {
                CloseSocket();
                SetState(NetState.Offline);
                throw;
            }
        }

        /// <summary>主动断开，不会自动重连</summary>
        public void Disconnect()
        {
            _autoReconnect = false;
            _reconnectLoopId++;
            CloseSocket();
            FailAllPending("连接已关闭");
            SetState(NetState.Offline);
        }

        /// <summary>发送请求并等待同一 ReqId 的响应</summary>
        public UniTask<TResp> RequestAsync<TReq, TResp>(TReq request, CancellationToken ct = default, float timeoutSeconds = 0)
        {
            if (State != NetState.Online)
                return UniTask.FromException<TResp>(new NetDisconnectedException($"未连接服务器，无法发送 {typeof(TReq).Name}"));
            return RequestInternalAsync<TReq, TResp>(request, ct, timeoutSeconds);
        }

        /// <summary>只发送，不等响应（响应若到达会当作推送派发）。未连接时返回 0</summary>
        public uint Send<T>(T message)
        {
            if (State != NetState.Online) return 0;
            return SendFrame(message);
        }

        /// <summary>订阅某类推送消息（无 ReqId 或没有对应请求的消息）。返回值 Dispose 即取消订阅</summary>
        public IDisposable On<T>(Action<T> handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (!_handlers.TryGetValue(typeof(T), out var list))
                _handlers[typeof(T)] = list = new List<Action<object>>();
            Action<object> wrapper = o => handler((T)o);
            list.Add(wrapper);
            return new Subscription(() => list.Remove(wrapper));
        }

        // ================= 连接与登录 =================

        private async UniTask<LoginResp> OpenAndLoginAsync(string url, LoginReq login, CancellationToken ct)
        {
            var conn = await OpenSocketAsync(url, ct);
            if (State == NetState.Connecting) SetState(NetState.LoggingIn);
            LoginResp resp;
            try
            {
                resp = await RequestInternalAsync<LoginReq, LoginResp>(login, ct, 0);
            }
            catch
            {
                CloseSocket(conn);
                throw;
            }
            if (resp.Error != ErrorCode.Ok)
            {
                CloseSocket(conn);
                throw new NetException(resp.Error, "登录被拒绝");
            }
            Clock.SetRough(resp.ServerTimeMs, ServerClock.LocalNowMs);
            Login = resp;
            // 登录后立即对一次时
            SendHeartbeat();
            return resp;
        }

        private async UniTask<Connection> OpenSocketAsync(string url, CancellationToken ct)
        {
            CloseSocket();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Now < _debugOutageUntil)
                throw new NetDisconnectedException($"调试：模拟断网中（还剩 {_debugOutageUntil - Now:0} 秒）");
#endif
            WebSocket socket;
            try
            {
                socket = new WebSocket(url);
            }
            catch (Exception ex)
            {
                throw new NetDisconnectedException($"服务器地址无效：{url}（{ex.Message}）");
            }

            var conn = new Connection { Id = ++_nextConnId, Socket = socket };
            _conn = conn;
            socket.OnOpen += () =>
            {
                conn.IsOpen = true;
                conn.Opened.TrySetResult(true);
            };
            socket.OnError += e => conn.LastError = e;
            socket.OnMessage += bytes => OnFrame(conn, bytes);
            socket.OnClose += code => OnSocketClosed(conn, code);
            // Connect() 返回的 Task 要到连接关闭才完成；内部已捕获所有异常
            ObserveTask(socket.Connect());

            bool opened;
            try
            {
                opened = await conn.Opened.Task
                    .Timeout(TimeSpan.FromSeconds(Options.ConnectTimeout), DelayType.Realtime)
                    .AttachExternalCancellation(ct);
            }
            catch (TimeoutException)
            {
                CloseSocket(conn);
                throw new NetTimeoutException($"连接 {url} 超时");
            }
            catch (OperationCanceledException)
            {
                CloseSocket(conn);
                throw;
            }
            if (!opened)
                throw new NetDisconnectedException($"无法连接 {url}：{conn.LastError ?? "连接被关闭"}");
            _lastReceiveTime = Now;
            _lastHeartbeatTime = Now;
            return conn;
        }

        private void OnSocketClosed(Connection conn, WebSocketCloseCode code)
        {
            if (conn.Closed) return;
            conn.Closed = true;
            conn.Opened.TrySetResult(false);
            if (conn != _conn) return;
            _conn = null;
            Debug.Log($"[Net] 连接关闭：{code} {conn.LastError}");
            FailAllPending("连接已断开");
            if (State == NetState.Online && _autoReconnect)
                StartReconnect();
        }

        private void StartReconnect()
        {
            SetState(NetState.Reconnecting);
            ReconnectLoopAsync(++_reconnectLoopId).Forget();
        }

        private async UniTaskVoid ReconnectLoopAsync(int loopId)
        {
            ReconnectAttempts = 0;
            var token = _lifetime.Token;
            while (_autoReconnect && loopId == _reconnectLoopId && !token.IsCancellationRequested)
            {
                var delay = Backoff.GetDelay(ReconnectAttempts, Options.BackoffBase, Options.BackoffMax, UnityEngine.Random.value);
                ReconnectAttempts++;
                try
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(delay), DelayType.Realtime, cancellationToken: token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                if (!_autoReconnect || loopId != _reconnectLoopId) return;

                Debug.Log($"[Net] 第 {ReconnectAttempts} 次重连（等待了 {delay:0.0}s）");
                try
                {
                    var resp = await OpenAndLoginAsync(ServerUrl, _loginReq, token);
                    if (!_autoReconnect || loopId != _reconnectLoopId)
                    {
                        CloseSocket();
                        return;
                    }
                    SetState(NetState.Online);
                    RaiseLoggedIn(resp, true);
                    return;
                }
                catch (NetException ex)
                {
                    // 登录被拒（例如账号被封）：重试没有意义
                    Debug.LogWarning($"[Net] 重连时登录被拒：{ex.Error}");
                    _autoReconnect = false;
                    SetState(NetState.Offline);
                    ReconnectRejected?.Invoke(ex.Error);
                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Debug.Log($"[Net] 重连失败：{ex.Message}");
                }
            }
        }

        private void CloseSocket(Connection conn = null)
        {
            conn = conn ?? _conn;
            if (conn == null) return;
            if (conn == _conn) _conn = null;
            conn.Opened.TrySetResult(false);
            conn.Closed = true;
            try
            {
                // CancelConnection 立即中断收发（网络已断时 Close 握手可能一直等不到）
                conn.Socket.CancelConnection();
            }
            catch (Exception)
            {
                // 已经关闭
            }
        }

        // ================= 收发 =================

        private async UniTask<TResp> RequestInternalAsync<TReq, TResp>(TReq request, CancellationToken ct, float timeoutSeconds)
        {
            if (_conn == null) throw new NetDisconnectedException($"未连接服务器，无法发送 {typeof(TReq).Name}");
            var pending = new PendingRequest { Source = new UniTaskCompletionSource<object>(), Name = typeof(TReq).Name };
            var reqId = SendFrame(request);
            if (reqId == 0) throw new NetDisconnectedException($"发送 {typeof(TReq).Name} 失败");
            _pending[reqId] = pending;

            var timeout = timeoutSeconds > 0 ? timeoutSeconds : Options.RequestTimeout;
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token))
            {
                // 计时器要先于 cts 释放：否则响应先到、cts 已释放后，计时器到点再 Cancel 会抛 ObjectDisposedException
                using (cts.CancelAfterSlim(TimeSpan.FromSeconds(timeout), DelayType.Realtime))
                using (cts.Token.Register(() =>
                {
                    if (!_pending.Remove(reqId)) return;
                    if (ct.IsCancellationRequested) pending.Source.TrySetCanceled(ct);
                    else pending.Source.TrySetException(new NetTimeoutException($"{typeof(TReq).Name} 在 {timeout:0} 秒内没有响应"));
                }))
                {
                    var body = await pending.Source.Task;
                    if (body is TResp resp) return resp;
                    throw new NetException(ErrorCode.Unknown, $"{typeof(TReq).Name} 收到了意外的响应 {body?.GetType().Name}");
                }
            }
        }

        private uint SendFrame<T>(T message)
        {
            var conn = _conn;
            if (conn == null || conn.Closed) return 0;
            var reqId = ++_nextReqId;
            if (reqId == 0) reqId = ++_nextReqId;
            byte[] frame;
            try
            {
                frame = ProtocolSerializer.Pack(message, reqId);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return 0;
            }
            try
            {
                if (conn.Socket.State != WebSocketState.Open) return 0;
                ObserveTask(conn.Socket.Send(frame));
                return reqId;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Net] 发送 {typeof(T).Name} 失败：{ex.Message}");
                return 0;
            }
        }

        private void OnFrame(Connection conn, byte[] frame)
        {
            if (conn != _conn) return;
            _lastReceiveTime = Now;

            object body;
            Envelope env;
            try
            {
                body = ProtocolSerializer.Unpack(frame, out env);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[Net] 无法解析消息：{ex.Message}");
                return;
            }

            if (body is HeartbeatResp hb)
            {
                Clock.AddSample(hb.ClientTimeMs, hb.ServerTimeMs, ServerClock.LocalNowMs);
                return;
            }

            if (env.ReqId != 0 && _pending.TryGetValue(env.ReqId, out var pending))
            {
                _pending.Remove(env.ReqId);
                if (body is ErrorPush err) pending.Source.TrySetException(new NetException(err.Error, err.Message));
                else pending.Source.TrySetResult(body);
                return;
            }

            if (body is KickedPush kicked)
            {
                Debug.LogWarning($"[Net] 被踢下线：{kicked.Reason}");
                _autoReconnect = false;
                Disconnect();
                Kicked?.Invoke(kicked);
            }
            else if (body is ErrorPush e)
            {
                Debug.LogWarning($"[Net] 服务器错误：{e.Error} {e.Message}");
            }
            Dispatch(body);
        }

        private void Dispatch(object body)
        {
            if (!_handlers.TryGetValue(body.GetType(), out var list) || list.Count == 0) return;
            // 处理过程中可能有人取消订阅，先复制
            foreach (var d in list.ToArray())
            {
                try
                {
                    d(body);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        private void FailAllPending(string reason)
        {
            if (_pending.Count == 0) return;
            var all = new List<PendingRequest>(_pending.Values);
            _pending.Clear();
            foreach (var p in all) p.Source.TrySetException(new NetDisconnectedException($"{p.Name}：{reason}"));
        }

        private void SendHeartbeat()
        {
            _lastHeartbeatTime = Now;
            SendFrame(new HeartbeatReq { ClientTimeMs = ServerClock.LocalNowMs });
        }

        // ================= 帧循环 =================

        private void Update()
        {
            var conn = _conn;
            if (conn == null) return;
#if !UNITY_WEBGL || UNITY_EDITOR
            conn.Socket.DispatchMessageQueue();
#endif
            if (_conn == null || conn.Closed || !conn.IsOpen) return;

            var now = Now;
            if (now - _lastReceiveTime > Options.DeadTimeout)
            {
                if (conn.Killing) return;
                conn.Killing = true;
                Debug.LogWarning($"[Net] {Options.DeadTimeout:0} 秒没有收到任何消息，断开重连");
                conn.LastError = "心跳超时";
                // CancelConnection 会让接收循环退出并触发 OnClose
                try { conn.Socket.CancelConnection(); } catch (Exception) { }
                return;
            }
            if (now - _lastHeartbeatTime >= Options.HeartbeatInterval)
                SendHeartbeat();
        }

        private double _pausedAt = -1;

        /// <summary>
        /// 切后台 / 回前台（提示词 ⑫）：后台期间系统可能冻结进程，服务器收不到心跳会判掉线并托管。
        /// 回来时如果离开超过 ResumeReconnectAfter 秒，直接断开重连（重新登录 → ReconnectReq 拿最新场面）；
        /// 时间较短就立刻发一次心跳，连接若已失效会尽快被发现。
        /// </summary>
        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                _pausedAt = Now;
                return;
            }
            var away = _pausedAt >= 0 ? Now - _pausedAt : 0;
            _pausedAt = -1;
            var conn = _conn;
            if (conn == null || conn.Closed) return;
            if (away >= Options.ResumeReconnectAfter && State == NetState.Online && !conn.Killing)
            {
                Debug.Log($"[Net] 在后台 {away:0} 秒，回来后重新连接");
                conn.Killing = true;
                conn.LastError = "从后台恢复";
                try { conn.Socket.CancelConnection(); } catch (Exception) { }
                return;
            }
            SendHeartbeat();
        }

        private void OnDestroy()
        {
            _autoReconnect = false;
            _lifetime.Cancel();
            CloseSocket();
            FailAllPending("客户端已关闭");
        }

        private void SetState(NetState state)
        {
            if (State == state) return;
            State = state;
            StateChanged?.Invoke(state);
        }

        private void RaiseLoggedIn(LoginResp resp, bool isReconnect)
        {
            try
            {
                LoggedIn?.Invoke(resp, isReconnect);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private static void ObserveTask(Task task)
        {
            task.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        }

        private sealed class Subscription : IDisposable
        {
            private Action _dispose;
            public Subscription(Action dispose) { _dispose = dispose; }
            public void Dispose()
            {
                _dispose?.Invoke();
                _dispose = null;
            }
        }
    }
}
