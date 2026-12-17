using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 金币飞行层：一串金币沿弧线从一个界面位置飞到另一个（交租：付款人 → 收款人），身后拖一串渐隐的小金币。
    /// 金币和拖尾都用对象池（提示词 ⑪），受 Tween 的全局速度控制。
    /// HUD 是 Screen Space Overlay 画布，粒子系统画不上去，所以拖尾用池化的 Image 实现。
    /// </summary>
    public sealed class CoinFlyLayer : MonoBehaviour
    {
        public Image coinTemplate;
        [Tooltip("拖尾间隔（秒）")]
        public float trailInterval = 0.03f;
        [Tooltip("拖尾存在时间（秒）")]
        public float trailLife = 0.28f;

        private RectTransform _rect;
        private readonly Stack<Image> _coins = new Stack<Image>();
        private readonly Stack<Image> _trails = new Stack<Image>();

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

        private Image Take(Stack<Image> pool, string name)
        {
            var img = pool.Count > 0 ? pool.Pop() : Instantiate(coinTemplate, transform);
            img.name = name;
            img.transform.SetAsLastSibling();
            return img;
        }

        private static void Give(Stack<Image> pool, Image img)
        {
            if (img == null) return;
            img.gameObject.SetActive(false);
            pool.Push(img);
        }

        private async UniTask FlyOneAsync(Vector2 a, Vector2 b, float delay, float duration, CancellationToken ct)
        {
            var coin = Take(_coins, "Coin");
            var rt = coin.rectTransform;
            rt.anchoredPosition = a;
            coin.color = Color.white;
            coin.gameObject.SetActive(false);
            try
            {
                await Tween.Wait(delay, ct);
                coin.gameObject.SetActive(true);
                // 弧线：中点抬高，带一点随机偏移（装饰用，与规则无关）
                var mid = (a + b) / 2 + new Vector2(Random.Range(-60f, 60f), 160f + Random.Range(0f, 80f));
                var nextTrail = 0f;
                var elapsed = 0f;
                await Tween.Run(duration, p =>
                {
                    if (rt == null) return;
                    var q = Vector2.Lerp(a, mid, p);
                    var r = Vector2.Lerp(mid, b, p);
                    rt.anchoredPosition = Vector2.Lerp(q, r, p);
                    var s = 0.8f + Mathf.Sin(p * Mathf.PI) * 0.5f;
                    rt.localScale = new Vector3(s, s, 1);
                    elapsed += Time.unscaledDeltaTime * Mathf.Max(1f, Tween.Speed);
                    if (elapsed >= nextTrail && p < 0.95f)
                    {
                        nextTrail = elapsed + trailInterval;
                        TrailAsync(rt.anchoredPosition, s * 0.6f, ct).Forget();
                    }
                }, Ease.InOutQuad, ct);
            }
            finally
            {
                Give(_coins, coin);
            }
        }

        /// <summary>一颗拖尾：在原地缩小、变淡后回收</summary>
        private async UniTaskVoid TrailAsync(Vector2 pos, float scale, CancellationToken ct)
        {
            var img = Take(_trails, "Trail");
            var rt = img.rectTransform;
            rt.anchoredPosition = pos;
            rt.localScale = new Vector3(scale, scale, 1);
            // 拖尾放在金币下面
            rt.SetAsFirstSibling();
            img.color = new Color(1f, 0.92f, 0.55f, 0.75f);
            img.gameObject.SetActive(true);
            try
            {
                await Tween.Run(trailLife, p =>
                {
                    if (img == null) return;
                    img.color = new Color(1f, 0.92f, 0.55f, 0.75f * (1 - p));
                    var k = scale * (1 - 0.6f * p);
                    rt.localScale = new Vector3(k, k, 1);
                }, Ease.OutQuad, ct);
            }
            catch (System.OperationCanceledException)
            {
            }
            finally
            {
                Give(_trails, img);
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
