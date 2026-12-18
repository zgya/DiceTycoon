using System;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 进场加载遮罩：运行时创建的全屏遮罩（最上层），盖住还在加载图片的画面；
    /// 场景里所有已启动的 ArtImage / ArtSprite 加载完（或超时）后淡出并销毁。
    /// </summary>
    public sealed class LoadingCover : MonoBehaviour
    {
        /// <summary>最多盖这么久，超时就直接揭开（剩下的图照常边显示边加载）</summary>
        private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(8);
        private const float FadeSeconds = 0.25f;

        private CanvasGroup _group;

        /// <summary>创建遮罩并开始等待；在场景控制器的 Awake 里调用，第一帧就能盖住</summary>
        public static LoadingCover Show()
        {
            var go = new GameObject("LoadingCover");
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(UIFactory.ReferenceWidth, UIFactory.ReferenceHeight);
            scaler.matchWidthOrHeight = 1f;
            // 挡住点击，避免在遮罩下误触
            go.AddComponent<GraphicRaycaster>();
            var cover = go.AddComponent<LoadingCover>();
            cover._group = go.AddComponent<CanvasGroup>();

            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(go.transform, false);
            Stretch((RectTransform)bg.transform);
            bg.GetComponent<Image>().color = UITheme.Background;

            var label = new GameObject("Text", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(go.transform, false);
            Stretch((RectTransform)label.transform);
            var text = label.GetComponent<Text>();
            text.font = UIFactory.DefaultFont;
            text.fontSize = 40;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = new Color(1, 1, 1, 0.85f);
            text.text = "正在进入对局…";

            cover.RunAsync().Forget();
            return cover;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private async UniTaskVoid RunAsync()
        {
            var token = this.GetCancellationTokenOnDestroy();
            var deadline = Time.realtimeSinceStartup + (float)MaxWait.TotalSeconds;
            try
            {
                // 等场景里的组件都执行过 Start（开始加载），再看计数
                await UniTask.DelayFrame(2, cancellationToken: token);
                // 连续两帧没有加载中的图片才算完（有的图加载完才会触发别的图加载）
                var idleFrames = 0;
                while (idleFrames < 2 && Time.realtimeSinceStartup < deadline)
                {
                    idleFrames = ArtLoadTracker.Pending == 0 ? idleFrames + 1 : 0;
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
                if (ArtLoadTracker.Pending > 0)
                    Debug.LogWarning($"[Asset] 进场加载超时，还有 {ArtLoadTracker.Pending} 张图在加载");

                for (var t = 0f; t < FadeSeconds; t += Time.unscaledDeltaTime)
                {
                    _group.alpha = 1 - t / FadeSeconds;
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            Destroy(gameObject);
        }
    }
}
