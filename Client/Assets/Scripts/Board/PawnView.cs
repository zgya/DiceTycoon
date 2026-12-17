using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Config;
using UnityEngine;

namespace DiceTycoon.Client.Board
{
    /// <summary>
    /// 棋子：根节点负责移动和挤压，Body（ArtSprite）负责外观，Shadow 贴地；待机呼吸和表情动作在 PawnAnimator。
    /// 由 Tools/Build UI 生成 Prefab（Pawn.prefab）。
    /// </summary>
    public sealed class PawnView : MonoBehaviour
    {
        public Transform bodyRoot;
        public ArtSprite body;
        public SpriteRenderer shadow;
        public TextMesh label;

        public int Seat { get; private set; }
        /// <summary>正在播放移动动画：BoardView 同步时不要改它的位置</summary>
        public bool Animating { get; private set; }

        /// <summary>每跳一格的时长（秒）；服务器的预算是 250ms/格</summary>
        public float HopDuration = 0.2f;
        public float HopHeight = 0.55f;

        private Vector3 _bodyScale = Vector3.one;

        /// <summary>bodyRoot 的原始缩放（动作都以它为基准）</summary>
        public Vector3 BodyScale => _bodyScale;
        /// <summary>待机呼吸和表情动作</summary>
        public PawnAnimator Animator { get; private set; }

        public void Setup(int seat, CharacterDef character)
        {
            Seat = seat;
            name = $"Pawn_{seat}";
            var color = GameColors.Seat(seat);
            body.Setup(character?.PawnArt, PlaceholderShape.Circle, color, new Vector2(0.55f, 0.55f));
            shadow.sprite = Placeholder.Circle;
            shadow.color = new Color(0, 0, 0, 0.3f);
            shadow.transform.localScale = new Vector3(0.5f, 0.2f, 1);
            label.text = character != null && !string.IsNullOrEmpty(character.Name) ? character.Name.Substring(0, 1) : (seat + 1).ToString();
            _bodyScale = bodyRoot.localScale;
            Animator = GetComponent<PawnAnimator>();
            if (Animator == null) Animator = gameObject.AddComponent<PawnAnimator>();
            UpdateSorting();
        }

        public void SetPosition(Vector3 world)
        {
            transform.position = world;
            UpdateSorting();
        }

        public void SetBankrupt(bool bankrupt)
        {
            body.SetColor(bankrupt ? new Color(0.45f, 0.45f, 0.45f, 0.6f) : GameColors.Seat(Seat));
            if (Animator != null)
            {
                Animator.Bankrupt = bankrupt;
                if (bankrupt && bodyRoot != null) bodyRoot.localScale = _bodyScale;
            }
        }

        private void LateUpdate()
        {
            if (Animating) UpdateSorting();
        }

        private void UpdateSorting()
        {
            // 用棋子所在格子的“地面”位置排序（跳起来时 y 会变大，但不应被后面的建筑挡住）
            var order = BoardLayout.SortingOrderFor(_groundPos ?? transform.position) + 50 + Seat;
            shadow.sortingOrder = order - 1;
            body.Renderer.sortingOrder = order;
            label.GetComponent<MeshRenderer>().sortingOrder = order + 1;
        }

        private Vector3? _groundPos;

        /// <summary>沿路径逐格跳跃，每格落地挤压一下；onStep 在每次落地时回调（格子下标）</summary>
        public async UniTask HopAlongAsync(IReadOnlyList<int> path, System.Func<int, Vector3> positionOf, System.Action<int> onStep, CancellationToken ct)
        {
            Animator?.StopEmote();
            Animating = true;
            try
            {
                foreach (var index in path)
                {
                    var target = positionOf(index);
                    _groundPos = Vector3.Lerp(transform.position, target, 0.5f);
                    await Tween.Jump(transform, target, HopHeight, HopDuration * 0.8f, ct);
                    _groundPos = target;
                    onStep?.Invoke(index);
                    await Tween.Squash(bodyRoot, _bodyScale, 0.22f, HopDuration * 0.35f, ct);
                }
            }
            finally
            {
                _groundPos = null;
                if (bodyRoot != null) bodyRoot.localScale = _bodyScale;
                Animating = false;
                if (this != null) UpdateSorting();
            }
        }

        /// <summary>传送：缩小消失 → 换位置 → 弹出</summary>
        public async UniTask TeleportAsync(Vector3 target, CancellationToken ct)
        {
            Animator?.StopEmote();
            Animating = true;
            try
            {
                await Tween.Scale(bodyRoot, Vector3.zero, 0.2f, Ease.InQuad, ct);
                transform.position = target;
                UpdateSorting();
                await Tween.Scale(bodyRoot, _bodyScale, 0.3f, Ease.OutBack, ct);
            }
            finally
            {
                if (bodyRoot != null) bodyRoot.localScale = _bodyScale;
                Animating = false;
            }
        }
    }
}
