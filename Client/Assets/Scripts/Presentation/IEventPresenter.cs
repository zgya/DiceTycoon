using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Client.Presentation
{
    /// <summary>
    /// 一类事件的表现。PresentAsync 被调用时，model 还是事件发生“之前”的场面；
    /// 播放结束后 EventPlayer 才把事件应用到 model，并通知界面按新场面刷新。
    /// 表现只负责动画，最终状态由刷新保证，所以被取消（收到快照）也不会留下错误画面。
    /// </summary>
    public interface IEventPresenter
    {
        Type EventType { get; }
        UniTask PresentAsync(GameEvent e, ClientGame model, CancellationToken ct);
    }

    /// <summary>强类型的表现基类</summary>
    public abstract class EventPresenter<T> : IEventPresenter where T : GameEvent
    {
        public Type EventType => typeof(T);

        public UniTask PresentAsync(GameEvent e, ClientGame model, CancellationToken ct) => Present((T)e, model, ct);

        protected abstract UniTask Present(T e, ClientGame model, CancellationToken ct);
    }

    /// <summary>用委托写的简单表现</summary>
    public sealed class DelegatePresenter<T> : EventPresenter<T> where T : GameEvent
    {
        private readonly Func<T, ClientGame, CancellationToken, UniTask> _present;

        public DelegatePresenter(Func<T, ClientGame, CancellationToken, UniTask> present)
        {
            _present = present;
        }

        protected override UniTask Present(T e, ClientGame model, CancellationToken ct) => _present(e, model, ct);
    }

    /// <summary>事件类型 → 表现。没有登记的事件不播放动画，直接应用</summary>
    public sealed class PresenterSet
    {
        private readonly Dictionary<Type, IEventPresenter> _map = new Dictionary<Type, IEventPresenter>();

        public PresenterSet Add(IEventPresenter presenter)
        {
            _map[presenter.EventType] = presenter;
            return this;
        }

        public PresenterSet Add<T>(Func<T, ClientGame, CancellationToken, UniTask> present) where T : GameEvent
            => Add(new DelegatePresenter<T>(present));

        public IEventPresenter Find(Type eventType) => _map.TryGetValue(eventType, out var p) ? p : null;
    }
}
