using System;
using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 左下角的手牌区（本人，最多 3 张）。可用的牌（服务器 AwaitOptions.UsableCardInstanceIds）发光；
    /// 点击一张牌打开详情，从详情里使用（需要选目标的进入选择模式）。
    /// </summary>
    public sealed class HandBar : MonoBehaviour
    {
        public CardSlotView[] slots = new CardSlotView[3];
        public Text emptyText;
        public Text titleText;

        /// <summary>点了某张牌（实例 ID）</summary>
        public Action<int> CardClicked;

        private string _key;

        private void Awake()
        {
            foreach (var slot in slots)
            {
                var s = slot;
                s.button.onClick.AddListener(() =>
                {
                    if (s.InstanceId >= 0) CardClicked?.Invoke(s.InstanceId);
                });
            }
        }

        public void Bind(Tables tables, List<HandCard> hand, ICollection<int> usable)
        {
            var key = (hand == null ? "" : string.Join(",", hand.ConvertAll(h => h.InstanceId + h.CardId))) + "|" +
                      (usable == null ? "" : string.Join(",", usable));
            if (key == _key) return;
            _key = key;

            var count = hand?.Count ?? 0;
            for (var i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                var show = i < count;
                slot.gameObject.SetActive(show);
                if (!show)
                {
                    slot.InstanceId = -1;
                    continue;
                }
                var h = hand[i];
                var def = tables.TbCard.GetOrDefault(h.CardId);
                slot.InstanceId = h.InstanceId;
                slot.CardId = h.CardId;
                slot.face.ShowFront(def);
                var canUse = usable != null && usable.Contains(h.InstanceId);
                slot.usableGlow.SetActive(canUse);
                slot.tagText.text = def == null ? "" : def.UseMode == CardUseMode.HandAuto ? "自动" : canUse ? "可使用" : "";
                ((RectTransform)slot.face.transform).anchoredPosition = new Vector2(0, canUse ? 16 : 0);
            }
            emptyText.gameObject.SetActive(count == 0);
            titleText.text = $"手牌 {count}/{tables.TbConstant.HandLimit}";
        }
    }
}
