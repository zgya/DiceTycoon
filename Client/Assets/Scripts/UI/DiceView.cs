using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 骰子（屏幕上方的 UI）：滚动一阵后停在服务器给的点数。最多 3 颗（弹簧鞋可以掷 3 颗）。
    /// 滚动时的随机面只是装饰，用 UnityEngine.Random，与规则无关。
    /// </summary>
    public sealed class DiceView : MonoBehaviour
    {
        public CanvasGroup group;
        public RectTransform[] dice = new RectTransform[3];
        public Text[] faces = new Text[3];
        public Text totalText;

        /// <summary>滚动时长（秒）；服务器预算 1200ms</summary>
        public float RollDuration = 0.75f;

        private void Awake()
        {
            group.alpha = 0;
        }

        public async UniTask RollAsync(int[] values, bool fixedValue, CancellationToken ct)
        {
            var count = Mathf.Clamp(values?.Length ?? 0, 1, dice.Length);
            for (var i = 0; i < dice.Length; i++)
            {
                dice[i].gameObject.SetActive(i < count);
                dice[i].localRotation = Quaternion.identity;
                dice[i].localScale = Vector3.one;
            }
            totalText.text = "";
            group.alpha = 1;

            // 滚动：随机换面 + 摇晃
            if (!fixedValue)
            {
                var elapsed = 0f;
                var nextFace = 0f;
                while (elapsed < RollDuration && !Tween.Instant)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                    elapsed += Time.unscaledDeltaTime * Tween.Speed;
                    var k = 1 - elapsed / RollDuration;
                    for (var i = 0; i < count; i++)
                        dice[i].localRotation = Quaternion.Euler(0, 0, Mathf.Sin((elapsed * 30) + i * 2) * 25 * k);
                    if (elapsed >= nextFace)
                    {
                        nextFace = elapsed + 0.06f;
                        for (var i = 0; i < count; i++) faces[i].text = Random.Range(1, 7).ToString();
                    }
                }
            }

            // 落定
            for (var i = 0; i < count; i++)
            {
                dice[i].localRotation = Quaternion.identity;
                faces[i].text = values != null && i < values.Length ? values[i].ToString() : "?";
            }
            var total = 0;
            if (values != null) foreach (var v in values) total += v;
            totalText.text = fixedValue ? $"指定点数 {total}" : count > 1 ? $"共 {total} 步" : "";
            var punches = new UniTask[count];
            for (var i = 0; i < count; i++) punches[i] = Tween.Punch(dice[i], 0.25f, 0.25f, ct);
            await UniTask.WhenAll(punches);
            await Tween.Wait(0.2f, ct);
        }

        public UniTask HideAsync(CancellationToken ct)
        {
            if (group.alpha <= 0) return UniTask.CompletedTask;
            return Tween.Fade(group, 0, 0.2f, ct);
        }

        public void HideImmediate() => group.alpha = 0;
    }
}
