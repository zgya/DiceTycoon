using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.Presentation
{
    /// <summary>
    /// 事件播放器（Architecture §7）：GameEvent 按 seq 入队，逐个交给对应的 IEventPresenter 播放。
    /// - 维护一份“已播放到哪里”的场面模型 Presented（ClientGame，只应用事件、不运行规则），界面一律按它显示；
    /// - 播放期间（或队列非空）锁定输入；
    /// - 积压时加速，严重积压时跳过动画；
    /// - 收到快照：取消当前动画、清空队列，直接按快照重建场面；
    /// - 发现 seq 断档：向 ResyncSource 要最新快照重建（正常情况下 GameSession 已保证连续）。
    /// 不依赖场景：切场景期间事件留在队列里，Attach 之后再播放。
    /// </summary>
    public sealed class EventPlayer
    {
        /// <summary>积压超过这个数开始加速</summary>
        public int SpeedUpBacklog = 3;
        /// <summary>积压超过这个数直接跳过动画</summary>
        public int SkipBacklog = 40;
        /// <summary>最高播放速度</summary>
        public float MaxSpeed = 4f;
        /// <summary>单个事件表现的最长时间（秒），防止某个动画卡住整个队列</summary>
        public float PresenterTimeout = 10f;

        private readonly Tables _tables;
        private readonly Queue<GameEvent> _queue = new Queue<GameEvent>();
        private long _lastQueuedSeq;
        private PresenterSet _presenters;
        private CancellationTokenSource _loopCts;
        private CancellationTokenSource _presentCts;

        /// <summary>出现断档时获取最新快照（返回的对象会被修改，调用方需给副本）</summary>
        public Func<GameSnapshot> ResyncSource;

        public EventPlayer(Tables tables)
        {
            _tables = tables;
        }

        /// <summary>已播放到的场面；对局开始前为 null</summary>
        public ClientGame Presented { get; private set; }
        /// <summary>正在播放的事件</summary>
        public GameEvent Current { get; private set; }
        public int Backlog => _queue.Count;
        public bool IsAttached => _presenters != null;
        /// <summary>播放中或还有事件没播：界面不接受玩家操作</summary>
        public bool InputLocked => Presented == null || !Presented.Started || Current != null || _queue.Count > 0;
        public float Speed => Tween.Speed;

        /// <summary>一个事件开始播放（跳过动画的追赶阶段不触发）：音效按事件类名在这里触发</summary>
        public event Action<GameEvent> EventStarted;
        /// <summary>一个事件播放完并已应用到 Presented</summary>
        public event Action<GameEvent> EventFinished;
        /// <summary>场面整体重建（开局、快照）：界面应按 Presented 全量刷新</summary>
        public event Action Rebuilt;

        // ================= 输入 =================

        /// <summary>新对局：从空场面开始，等待 GameStarted</summary>
        public void Reset(int viewerSeat)
        {
            CancelCurrent();
            _queue.Clear();
            Presented = new ClientGame(_tables, viewerSeat);
            _lastQueuedSeq = 0;
            Rebuilt?.Invoke();
        }

        /// <summary>按快照重建（调用方传入副本：ClientGame 会继续修改它）</summary>
        public void Resync(GameSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            CancelCurrent();
            _queue.Clear();
            Presented = ClientGame.FromSnapshot(_tables, snapshot);
            _lastQueuedSeq = snapshot.Seq;
            Rebuilt?.Invoke();
        }

        /// <summary>离开对局</summary>
        public void Clear()
        {
            CancelCurrent();
            _queue.Clear();
            Presented = null;
            _lastQueuedSeq = 0;
        }

        public void Enqueue(IEnumerable<GameEvent> events)
        {
            if (Presented == null)
            {
                Debug.LogWarning("[EventPlayer] 还没有对局，忽略事件");
                return;
            }
            foreach (var e in events)
            {
                if (e.Seq <= _lastQueuedSeq) continue; // 重连补发的重叠部分
                if (e.Seq != _lastQueuedSeq + 1)
                {
                    Debug.LogWarning($"[EventPlayer] seq 断档：已入队 {_lastQueuedSeq}，收到 {e.Seq}，按快照重建");
                    var snap = ResyncSource?.Invoke();
                    if (snap != null && snap.Seq >= e.Seq) Resync(snap);
                    return;
                }
                _queue.Enqueue(e);
                _lastQueuedSeq = e.Seq;
            }
        }

        // ================= 播放 =================

        /// <summary>场景就绪后挂上表现并开始播放</summary>
        public void Attach(PresenterSet presenters)
        {
            Detach();
            _presenters = presenters ?? throw new ArgumentNullException(nameof(presenters));
            _loopCts = new CancellationTokenSource();
            LoopAsync(_loopCts.Token).Forget();
        }

        /// <summary>场景卸载时调用：停止播放，队列保留</summary>
        public void Detach()
        {
            _loopCts?.Cancel();
            _loopCts = null;
            CancelCurrent();
            _presenters = null;
            Tween.Speed = 1;
            Tween.Instant = false;
        }

        private void CancelCurrent()
        {
            _presentCts?.Cancel();
            _presentCts = null;
        }

        private async UniTaskVoid LoopAsync(CancellationToken loopCt)
        {
            while (!loopCt.IsCancellationRequested)
            {
                if (_queue.Count == 0 || Presented == null)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, loopCt).SuppressCancellationThrow();
                    continue;
                }
                await PlayNextAsync(loopCt);
            }
        }

        /// <summary>播放并应用队首的一个事件</summary>
        private async UniTask PlayNextAsync(CancellationToken loopCt)
        {
            var e = _queue.Dequeue();
            var model = Presented;
            UpdateSpeed();

            if (!Tween.Instant)
            {
                try
                {
                    EventStarted?.Invoke(e);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }

            var presenter = _presenters?.Find(e.GetType());
            if (presenter != null && !Tween.Instant)
            {
                Current = e;
                _presentCts = CancellationTokenSource.CreateLinkedTokenSource(loopCt);
                var presentCts = _presentCts;
                // 超时用单独的取消源，以便区分“超时”和“被快照/离开取消”
                var timeoutCts = new CancellationTokenSource();
                timeoutCts.CancelAfterSlim(TimeSpan.FromSeconds(PresenterTimeout), DelayType.Realtime);
                var linked = CancellationTokenSource.CreateLinkedTokenSource(presentCts.Token, timeoutCts.Token);
                try
                {
                    await presenter.PresentAsync(e, model, linked.Token);
                }
                catch (OperationCanceledException)
                {
                    if (timeoutCts.IsCancellationRequested && !presentCts.IsCancellationRequested)
                        Debug.LogWarning($"[EventPlayer] {e.GetType().Name}（seq {e.Seq}）表现超过 {PresenterTimeout:0} 秒，跳过");
                }
                catch (Exception ex)
                {
                    // 表现出错不能卡住队列：记录后照常应用事件
                    Debug.LogException(ex);
                }
                finally
                {
                    // 不 Dispose：表现里“发出去不等”的小动画（例如落地闪光）可能还在用这个令牌
                    Current = null;
                }
                // 播放期间被快照重建或离开对局：这个事件已经包含在新场面里（或不再需要）。
                // 其他情况（超时、场景卸载打断动画）照常应用，场面模型不能漏事件
                if (model != Presented) return;
            }

            try
            {
                Presented.Apply(e);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[EventPlayer] 应用事件 {e.Seq} {e.GetType().Name} 失败：{ex.Message}，按快照重建");
                var snap = ResyncSource?.Invoke();
                if (snap != null) Resync(snap);
                return;
            }
            try
            {
                EventFinished?.Invoke(e);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private void UpdateSpeed()
        {
            Tween.Speed = SpeedFor(_queue.Count, out var instant);
            Tween.Instant = instant;
        }

        /// <summary>按积压数量计算播放速度；instant 表示直接跳过动画</summary>
        public float SpeedFor(int backlog, out bool instant)
        {
            instant = backlog >= SkipBacklog;
            return backlog <= SpeedUpBacklog ? 1f : Mathf.Min(MaxSpeed, 1f + (backlog - SpeedUpBacklog) * 0.35f);
        }
    }
}
