using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Presentation;
using UnityEngine;

namespace DiceTycoon.Client.Board
{
    /// <summary>
    /// 棋子的小动作（提示词 ⑪）：待机呼吸、开心（原地蹦两下）、惊讶（一跳）、沮丧（压扁歪头）。
    /// 只改 PawnView.bodyRoot 的缩放 / 位置 / 旋转，移动和落地挤压由 PawnView 负责：
    /// 棋子在跳格子（PawnView.Animating）时不做表情，表情会被新的移动打断。
    /// 用项目统一的 Tween（受 EventPlayer 的加速 / 跳过控制）；没有接入 DOTween，见 Tween.cs 的说明。
    /// 立绘是单张图，不需要 2D Animation 绑骨。
    /// </summary>
    [RequireComponent(typeof(PawnView))]
    public sealed class PawnAnimator : MonoBehaviour
    {
        [Tooltip("呼吸幅度（缩放比例）")]
        public float breathAmount = 0.035f;
        [Tooltip("呼吸频率（每秒次数）")]
        public float breathRate = 0.55f;

        private PawnView _pawn;
        private CancellationTokenSource _emoteCts;
        private bool _emoting;
        private float _phase;

        /// <summary>破产后不再呼吸</summary>
        public bool Bankrupt { get; set; }

        private void Awake()
        {
            _pawn = GetComponent<PawnView>();
            // 三个棋子错开呼吸节奏，看起来不像同一个
            _phase = Random.value * Mathf.PI * 2;
        }

        private void LateUpdate()
        {
            if (_pawn == null || _pawn.bodyRoot == null || _pawn.Animating || _emoting || Bankrupt) return;
            var s = Mathf.Sin((Time.time * breathRate * Mathf.PI * 2) + _phase) * breathAmount;
            var b = _pawn.BodyScale;
            _pawn.bodyRoot.localScale = new Vector3(b.x * (1 - s * 0.5f), b.y * (1 + s), b.z);
        }

        /// <summary>按头像表情做对应的动作（不等待）</summary>
        public void Play(AvatarMood mood)
        {
            switch (mood)
            {
                case AvatarMood.Happy:
                case AvatarMood.Smug:
                    Begin(HappyAsync);
                    break;
                case AvatarMood.Surprised:
                    Begin(SurprisedAsync);
                    break;
                case AvatarMood.Crying:
                    Begin(SadAsync);
                    break;
            }
        }

        /// <summary>打断当前表情并复位（移动开始前调用）</summary>
        public void StopEmote()
        {
            _emoteCts?.Cancel();
            _emoteCts = null;
        }

        private void Begin(System.Func<Transform, Vector3, CancellationToken, UniTask> emote)
        {
            if (_pawn == null || _pawn.bodyRoot == null || _pawn.Animating || Tween.Instant || !isActiveAndEnabled) return;
            StopEmote();
            _emoteCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            RunAsync(emote, _emoteCts.Token).Forget();
        }

        private async UniTaskVoid RunAsync(System.Func<Transform, Vector3, CancellationToken, UniTask> emote, CancellationToken ct)
        {
            var body = _pawn.bodyRoot;
            var basePos = body.localPosition;
            var baseScale = _pawn.BodyScale;
            var baseRot = body.localRotation;
            _emoting = true;
            try
            {
                await emote(body, baseScale, ct);
            }
            catch (System.OperationCanceledException)
            {
            }
            finally
            {
                if (body != null)
                {
                    body.localPosition = basePos;
                    body.localScale = baseScale;
                    body.localRotation = baseRot;
                }
                _emoting = false;
            }
        }

        /// <summary>开心：原地蹦两下，落地挤压</summary>
        private static async UniTask HappyAsync(Transform body, Vector3 scale, CancellationToken ct)
        {
            var basePos = body.localPosition;
            for (var i = 0; i < 2; i++)
            {
                var h = i == 0 ? 0.22f : 0.14f;
                await Tween.Run(0.22f, p =>
                {
                    body.localPosition = basePos + Vector3.up * (Mathf.Sin(p * Mathf.PI) * h);
                    var st = 1 + Mathf.Sin(p * Mathf.PI) * 0.08f;
                    body.localScale = new Vector3(scale.x / st, scale.y * st, scale.z);
                }, Ease.Linear, ct);
                await Tween.Squash(body, scale, 0.14f, 0.12f, ct);
            }
        }

        /// <summary>惊讶：猛地拉长一下再弹回</summary>
        private static async UniTask SurprisedAsync(Transform body, Vector3 scale, CancellationToken ct)
        {
            var basePos = body.localPosition;
            await Tween.Run(0.16f, p =>
            {
                body.localPosition = basePos + Vector3.up * (p * 0.12f);
                body.localScale = new Vector3(scale.x * (1 - 0.12f * p), scale.y * (1 + 0.2f * p), scale.z);
            }, Ease.OutQuad, ct);
            await Tween.Run(0.25f, p =>
            {
                body.localPosition = basePos + Vector3.up * ((1 - p) * 0.12f);
                body.localScale = Vector3.LerpUnclamped(new Vector3(scale.x * 0.88f, scale.y * 1.2f, scale.z), scale, p);
            }, Ease.OutBack, ct);
        }

        /// <summary>沮丧：压扁、歪头、慢慢恢复</summary>
        private static async UniTask SadAsync(Transform body, Vector3 scale, CancellationToken ct)
        {
            var sad = new Vector3(scale.x * 1.1f, scale.y * 0.84f, scale.z);
            await Tween.Run(0.3f, p =>
            {
                body.localScale = Vector3.LerpUnclamped(scale, sad, p);
                body.localRotation = Quaternion.Euler(0, 0, -9f * p);
            }, Ease.OutQuad, ct);
            // 低头时轻轻抽泣两下
            await Tween.Run(0.8f, p =>
            {
                var sob = Mathf.Abs(Mathf.Sin(p * Mathf.PI * 3)) * 0.03f;
                body.localScale = new Vector3(sad.x, sad.y * (1 + sob), sad.z);
            }, Ease.Linear, ct);
            await Tween.Run(0.4f, p =>
            {
                body.localScale = Vector3.LerpUnclamped(sad, scale, p);
                body.localRotation = Quaternion.Euler(0, 0, -9f * (1 - p));
            }, Ease.InOutQuad, ct);
        }
    }
}
