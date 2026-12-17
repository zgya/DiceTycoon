using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Config;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 屏幕中央的大卡：
    /// - 抽卡：卡背弹出 → 翻面 → 停留 → 淡出（别人抽到的手牌只看卡背）；
    /// - 使用卡牌：正面弹出展示；
    /// - 详情：点手牌打开，带“使用 / 关闭”按钮（不阻塞事件播放）。
    /// </summary>
    public sealed class CardRevealView : MonoBehaviour
    {
        public CanvasGroup group;
        public RectTransform cardRoot;
        public CardFaceView face;
        public Text captionText;
        public GameObject buttons;
        public Button useButton;
        public Text useLabel;
        public Button closeButton;
        public Text hintText;

        private Action _onUse;
        private bool _detail;

        public bool DetailOpen => _detail;

        private void Awake()
        {
            useButton.onClick.AddListener(() =>
            {
                var onUse = _onUse;
                CloseDetail();
                onUse?.Invoke();
            });
            closeButton.onClick.AddListener(CloseDetail);
            HideImmediate();
        }

        private void HideImmediate()
        {
            group.alpha = 0;
            group.blocksRaycasts = false;
            buttons.SetActive(false);
            _detail = false;
            _onUse = null;
        }

        /// <summary>抽卡翻转：cardId 为空表示别人抽到的手牌（只看卡背）</summary>
        public async UniTask RevealAsync(DeckType deck, CardDef card, string caption, CancellationToken ct)
        {
            CloseDetail();
            captionText.text = caption;
            face.ShowBack(deck);
            cardRoot.localScale = Vector3.one * 0.6f;
            group.blocksRaycasts = false;
            try
            {
                await UniTask.WhenAll(Tween.Fade(group, 1, 0.15f, ct), Tween.Scale(cardRoot, Vector3.one, 0.2f, Ease.OutBack, ct));
                if (card != null)
                {
                    // 翻面：横向压扁 → 换正面 → 展开
                    await Tween.Scale(cardRoot, new Vector3(0, 1, 1), 0.14f, Ease.InQuad, ct);
                    face.ShowFront(card);
                    await Tween.Scale(cardRoot, Vector3.one, 0.16f, Ease.OutQuad, ct);
                    await Tween.Wait(0.75f, ct);
                }
                else
                {
                    await Tween.Wait(0.5f, ct);
                }
                await Tween.Fade(group, 0, 0.2f, ct);
            }
            finally
            {
                if (this != null && !_detail) HideImmediate();
                if (cardRoot != null) cardRoot.localScale = Vector3.one;
            }
        }

        /// <summary>有人用了卡：正面弹出展示一下</summary>
        public async UniTask ShowUsedAsync(CardDef card, string caption, CancellationToken ct)
        {
            if (card == null) return;
            CloseDetail();
            captionText.text = caption;
            face.ShowFront(card);
            cardRoot.localScale = Vector3.one * 0.7f;
            try
            {
                await UniTask.WhenAll(Tween.Fade(group, 1, 0.12f, ct), Tween.Scale(cardRoot, Vector3.one, 0.2f, Ease.OutBack, ct));
                await Tween.Wait(0.5f, ct);
                await Tween.Fade(group, 0, 0.15f, ct);
            }
            finally
            {
                if (this != null && !_detail) HideImmediate();
                if (cardRoot != null) cardRoot.localScale = Vector3.one;
            }
        }

        /// <summary>手牌详情：canUse 时显示“使用”按钮</summary>
        public void ShowDetail(CardDef card, bool canUse, string hint, Action onUse)
        {
            if (card == null) return;
            _detail = true;
            _onUse = onUse;
            face.ShowFront(card);
            captionText.text = "";
            cardRoot.localScale = Vector3.one;
            buttons.SetActive(true);
            useButton.gameObject.SetActive(canUse);
            useLabel.text = "使用";
            hintText.text = hint ?? "";
            group.alpha = 1;
            group.blocksRaycasts = true;
        }

        public void CloseDetail()
        {
            if (!_detail) return;
            HideImmediate();
        }
    }
}
