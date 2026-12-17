using System;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 飘字（金额变化、经过起点等）：跟随一个世界坐标，向上飘并淡出。
    /// 不受事件播放取消影响（已经飘出来的字让它飘完）。
    /// </summary>
    public sealed class FloatTextLayer : MonoBehaviour
    {
        public Text template;
        /// <summary>模板里文字左侧的图标（可选，例如技能/Buff 图标）</summary>
        public ArtImage templateIcon;
        public Camera worldCamera;

        public float Duration = 1.3f;
        public float Rise = 90f;

        private RectTransform _rect;
        private Canvas _canvas;

        private void Awake()
        {
            _rect = (RectTransform)transform;
            _canvas = GetComponentInParent<Canvas>();
            template.gameObject.SetActive(false);
        }

        public void Show(string text, Color color, Vector3 worldPos, float delay = 0, string icon = null)
        {
            if (this == null || !isActiveAndEnabled) return;
            var t = Instantiate(template, transform);
            t.gameObject.SetActive(true);
            t.text = text;
            t.color = color;
            if (templateIcon != null)
            {
                var iconImage = t.transform.Find(templateIcon.name)?.GetComponent<ArtImage>();
                if (iconImage != null)
                {
                    iconImage.gameObject.SetActive(!string.IsNullOrEmpty(icon));
                    if (!string.IsNullOrEmpty(icon)) iconImage.SetArt(icon);
                }
            }
            AnimateAsync(t, worldPos, delay).Forget();
        }

        private async UniTaskVoid AnimateAsync(Text t, Vector3 worldPos, float delay)
        {
            var ct = this.GetCancellationTokenOnDestroy();
            var rt = t.rectTransform;
            var baseColor = t.color;
            try
            {
                if (delay > 0)
                {
                    t.enabled = false;
                    await UniTask.Delay(TimeSpan.FromSeconds(delay), DelayType.Realtime, cancellationToken: ct);
                    t.enabled = true;
                }
                for (var e = 0f; e < Duration; e += Time.unscaledDeltaTime)
                {
                    var p = e / Duration;
                    rt.anchoredPosition = WorldToLocal(worldPos) + new Vector2(0, Rise * (1 - (1 - p) * (1 - p)));
                    t.color = new Color(baseColor.r, baseColor.g, baseColor.b, p < 0.7f ? 1 : 1 - (p - 0.7f) / 0.3f);
                    var s = p < 0.15f ? Mathf.Lerp(0.6f, 1.15f, p / 0.15f) : Mathf.Lerp(1.15f, 1f, Mathf.Min(1, (p - 0.15f) / 0.15f));
                    rt.localScale = new Vector3(s, s, 1);
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                }
            }
            catch (OperationCanceledException)
            {
            }
            if (t != null) Destroy(t.gameObject);
        }

        private Vector2 WorldToLocal(Vector3 world)
        {
            var cam = worldCamera != null ? worldCamera : Camera.main;
            if (cam == null) return Vector2.zero;
            var screen = cam.WorldToScreenPoint(world);
            var uiCam = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay ? _canvas.worldCamera : null;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, screen, uiCam, out var local);
            return local;
        }
    }
}
