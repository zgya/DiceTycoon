using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace DiceTycoon.Client.Presentation
{
    /// <summary>缓动函数</summary>
    public static class Ease
    {
        public static float Linear(float t) => t;
        public static float OutQuad(float t) => 1 - (1 - t) * (1 - t);
        public static float InQuad(float t) => t * t;
        public static float InOutQuad(float t) => t < 0.5f ? 2 * t * t : 1 - Mathf.Pow(-2 * t + 2, 2) / 2;
        public static float OutCubic(float t) => 1 - Mathf.Pow(1 - t, 3);

        public static float OutBack(float t)
        {
            const float c1 = 1.70158f, c3 = c1 + 1;
            return 1 + c3 * Mathf.Pow(t - 1, 3) + c1 * Mathf.Pow(t - 1, 2);
        }
    }

    /// <summary>
    /// 动画补间。目前用 UniTask 实现，所有表现层动画都走这里：以后接入 DOTween 只需替换本文件的实现。
    /// Speed / Instant 由 EventPlayer 根据事件积压情况设置（积压时加速，严重积压时直接跳到结果）。
    /// </summary>
    public static class Tween
    {
        /// <summary>全局播放速度（≥1）</summary>
        public static float Speed = 1f;
        /// <summary>为 true 时所有补间立即完成</summary>
        public static bool Instant;

        /// <summary>按当前速度换算后的等待</summary>
        public static UniTask Wait(float seconds, CancellationToken ct)
        {
            if (Instant || seconds <= 0) return UniTask.CompletedTask;
            return Run(seconds, null, Ease.Linear, ct);
        }

        /// <summary>从 0 到 1 推进，每帧回调缓动后的进度；结束时保证回调 1</summary>
        public static async UniTask Run(float duration, Action<float> step, Func<float, float> ease, CancellationToken ct)
        {
            ease = ease ?? Ease.Linear;
            if (Instant || duration <= 0)
            {
                step?.Invoke(1f);
                return;
            }
            var t = 0f;
            while (t < 1f)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, ct);
                if (Instant) break;
                t += Time.unscaledDeltaTime * Mathf.Max(1f, Speed) / duration;
                step?.Invoke(ease(Mathf.Min(1f, t)));
            }
            step?.Invoke(1f);
        }

        public static UniTask Move(Transform tr, Vector3 to, float duration, Func<float, float> ease, CancellationToken ct)
        {
            var from = tr.position;
            return Run(duration, p => { if (tr != null) tr.position = Vector3.LerpUnclamped(from, to, p); }, ease, ct);
        }

        public static UniTask Scale(Transform tr, Vector3 to, float duration, Func<float, float> ease, CancellationToken ct)
        {
            var from = tr.localScale;
            return Run(duration, p => { if (tr != null) tr.localScale = Vector3.LerpUnclamped(from, to, p); }, ease, ct);
        }

        /// <summary>抛物线跳跃到目标点（水平匀速，竖直方向叠加 sin 弧线）</summary>
        public static UniTask Jump(Transform tr, Vector3 to, float height, float duration, CancellationToken ct)
        {
            var from = tr.position;
            return Run(duration, p =>
            {
                if (tr == null) return;
                var pos = Vector3.Lerp(from, to, p);
                pos.y += Mathf.Sin(p * Mathf.PI) * height;
                tr.position = pos;
            }, Ease.Linear, ct);
        }

        /// <summary>落地挤压：先压扁再弹回</summary>
        public static async UniTask Squash(Transform tr, Vector3 baseScale, float amount, float duration, CancellationToken ct)
        {
            var squashed = new Vector3(baseScale.x * (1 + amount), baseScale.y * (1 - amount), baseScale.z);
            await Scale(tr, squashed, duration * 0.4f, Ease.OutQuad, ct);
            await Scale(tr, baseScale, duration * 0.6f, Ease.OutBack, ct);
        }

        /// <summary>弹一下（放大后回到原大小）</summary>
        public static async UniTask Punch(Transform tr, float amount, float duration, CancellationToken ct)
        {
            var baseScale = tr.localScale;
            try
            {
                await Scale(tr, baseScale * (1 + amount), duration * 0.35f, Ease.OutQuad, ct);
                await Scale(tr, baseScale, duration * 0.65f, Ease.OutBack, ct);
            }
            finally
            {
                // 被取消时也要恢复原大小
                if (tr != null) tr.localScale = baseScale;
            }
        }

        public static UniTask Fade(CanvasGroup group, float to, float duration, CancellationToken ct)
        {
            var from = group.alpha;
            return Run(duration, p => { if (group != null) group.alpha = Mathf.Lerp(from, to, p); }, Ease.Linear, ct);
        }
    }
}
