using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>屏幕中下方的提示条，几秒后自动消失</summary>
    public sealed class ToastView : MonoBehaviour
    {
        public Text text;
        public CanvasGroup group;

        private CancellationTokenSource _cts;

        private void Awake()
        {
            group.alpha = 0;
            group.blocksRaycasts = false;
        }

        public void Show(string message, float seconds = 2.5f)
        {
            if (this == null) return;
            Debug.Log("[Toast] " + message);
            text.text = message;
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            ShowAsync(seconds, _cts.Token).Forget();
        }

        private async UniTaskVoid ShowAsync(float seconds, CancellationToken ct)
        {
            group.alpha = 1;
            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(seconds), DelayType.Realtime, cancellationToken: ct);
                // 淡出（不依赖 DOTween）
                for (var t = 0f; t < 0.3f; t += Time.unscaledDeltaTime)
                {
                    group.alpha = 1 - t / 0.3f;
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                }
                group.alpha = 0;
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void OnDestroy() => _cts?.Cancel();
    }
}
