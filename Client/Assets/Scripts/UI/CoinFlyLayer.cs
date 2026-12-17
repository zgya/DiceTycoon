using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 金币飞行层：一串金币沿弧线从一个界面位置飞到另一个（交租：付款人 → 收款人）。
    /// 金币是模板的实例，飞完销毁；受 Tween 的全局速度控制。
    /// </summary>
    public sealed class CoinFlyLayer : MonoBehaviour
    {
        public Image coinTemplate;

        private RectTransform _rect;

        private void Awake()
        {
            _rect = (RectTransform)transform;
            coinTemplate.gameObject.SetActive(false);
        }

        /// <summary>从 from 飞到 to（都是界面上的 RectTransform）；全部到达后返回</summary>
        public async UniTask FlyAsync(RectTransform from, RectTransform to, int count, float duration, CancellationToken ct)
        {
            if (from == null || to == null || Tween.Instant) return;
            var a = LocalOf(from);
            var b = LocalOf(to);
            count = Mathf.Clamp(count, 1, 12);
            var tasks = new UniTask[count];
            for (var i = 0; i < count; i++)
                tasks[i] = FlyOneAsync(a, b, i * 0.06f, duration, ct);
            await UniTask.WhenAll(tasks);
        }

        private async UniTask FlyOneAsync(Vector2 a, Vector2 b, float delay, float duration, CancellationToken ct)
        {
            var coin = Instantiate(coinTemplate, transform);
            var rt = coin.rectTransform;
            rt.anchoredPosition = a;
            coin.gameObject.SetActive(false);
            try
            {
                await Tween.Wait(delay, ct);
                coin.gameObject.SetActive(true);
                // 弧线：中点抬高，带一点随机偏移（装饰用，与规则无关）
                var mid = (a + b) / 2 + new Vector2(Random.Range(-60f, 60f), 160f + Random.Range(0f, 80f));
                await Tween.Run(duration, p =>
                {
                    if (rt == null) return;
                    var q = Vector2.Lerp(a, mid, p);
                    var r = Vector2.Lerp(mid, b, p);
                    rt.anchoredPosition = Vector2.Lerp(q, r, p);
                    var s = 0.8f + Mathf.Sin(p * Mathf.PI) * 0.5f;
                    rt.localScale = new Vector3(s, s, 1);
                }, Ease.InOutQuad, ct);
            }
            finally
            {
                if (coin != null) Destroy(coin.gameObject);
            }
        }

        private Vector2 LocalOf(RectTransform target)
        {
            var world = target.TransformPoint(target.rect.center);
            var screen = RectTransformUtility.WorldToScreenPoint(null, world);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, screen, null, out var local);
            return local;
        }

        /// <summary>世界坐标（棋子）→ 本层的局部坐标</summary>
        public Vector2 LocalOfWorld(Vector3 world, Camera cam)
        {
            var screen = cam.WorldToScreenPoint(world);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, screen, null, out var local);
            return local;
        }
    }
}
