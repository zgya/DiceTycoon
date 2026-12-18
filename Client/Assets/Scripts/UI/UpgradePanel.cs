using System;
using System.Collections.Generic;
using DiceTycoon.Client.Board;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 升级面板（Manage）：列出服务器给的可升级地产（AwaitOptions.Upgrades），每块可升 1 级；结束回合。
    /// 也可以直接点棋盘上高亮的格子升级。
    /// </summary>
    public sealed class UpgradePanel : UIPanel
    {
        public RectTransform listRoot;
        public UpgradeItemView itemTemplate;
        public Text titleText;
        public Text emptyText;
        public Button endTurnButton;
        public Image countdownFill;
        public Text countdownText;

        /// <summary>点了某块地产的“升级”</summary>
        public Action<int> UpgradeRequested;

        private readonly List<UpgradeItemView> _items = new List<UpgradeItemView>();
        private string _boundKey;

        private void Awake()
        {
            itemTemplate.gameObject.SetActive(false);
        }

        /// <summary>按选项刷新列表（同样的选项不重复生成）</summary>
        public void Bind(Tables tables, ClientLookup lookup, List<UpgradeOption> options, int myCash)
        {
            var key = myCash + ":" + string.Join(",", options.ConvertAll(o => o.TileIndex + "/" + o.Cost + "/" + lookup.Level(o.TileIndex)));
            if (key == _boundKey) return;
            _boundKey = key;

            foreach (var item in _items) Destroy(item.gameObject);
            _items.Clear();
            var maxLevel = tables.TbConstant.MaxLevel;
            foreach (var o in options)
            {
                var prop = lookup.Property(o.TileIndex);
                var level = lookup.Level(o.TileIndex);
                var item = Instantiate(itemTemplate, listRoot);
                item.gameObject.SetActive(true);
                item.TileIndex = o.TileIndex;
                var group = prop?.ColorGroupId != null ? tables.TbColorGroup.GetOrDefault(prop.ColorGroupId.Value) : null;
                item.groupChip.color = GameColors.Parse(group?.Color, UITheme.Disabled);
                item.nameText.text = prop?.Name ?? ("格子 " + o.TileIndex);
                item.levelText.text = $"{level} 级 → {level + 1} 级";
                item.costText.text = "¥ " + o.Cost.ToString("N0");
                var nextRent = prop != null && level + 1 < prop.Rents.Count && level + 1 <= maxLevel ? prop.Rents[level + 1] : 0;
                item.rentText.text = nextRent > 0 ? $"租金 {prop.Rents[Mathf.Min(level, prop.Rents.Count - 1)]:N0} → {nextRent:N0}" : "";
                item.button.interactable = myCash >= o.Cost;
                var tile = o.TileIndex;
                item.button.onClick.AddListener(() => UpgradeRequested?.Invoke(tile));
                _items.Add(item);
            }
            emptyText.gameObject.SetActive(options.Count == 0);
            titleText.text = options.Count > 0 ? "升级地产（每块每回合 1 级）" : "经营";
        }

        /// <summary>只更新进度条（每帧调用，不分配内存）</summary>
        public void SetCountdownFill(float remain01) => countdownFill.fillAmount = Mathf.Clamp01(remain01);

        public void SetCountdown(float remain01, long remainSec)
        {
            countdownFill.fillAmount = Mathf.Clamp01(remain01);
            countdownText.text = remainSec > 0 ? remainSec + " 秒" : "";
        }

        public void SetBusy(bool busy)
        {
            endTurnButton.interactable = !busy;
            foreach (var item in _items) item.button.interactable = !busy && item.button.interactable;
            if (!busy) _boundKey = null; // 下次 Bind 时恢复按钮状态
        }

        public override void Hide()
        {
            base.Hide();
            _boundKey = null;
        }
    }
}
