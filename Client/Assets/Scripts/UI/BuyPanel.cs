using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Board;
using DiceTycoon.Config;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 购买面板（AwaitBuy）：地名、色组、价格（含折扣说明）、租金表、倒计时条，购买 / 放弃。
    /// 价格来自服务器的 AwaitOptions.BuyPrice（已经过技能折扣等修正），租金表来自配表。
    /// </summary>
    public sealed class BuyPanel : UIPanel
    {
        public ArtImage tileArt;
        public Text titleText;
        public Image groupChip;
        public Text groupText;
        public Text priceText;
        public Text priceNoteText;
        public Text[] rentLabels = new Text[5];
        public Text[] rentValues = new Text[5];
        public Image countdownFill;
        public Text countdownText;
        public Button buyButton;
        public Button skipButton;
        public Text cashHintText;

        public int TileIndex { get; private set; } = -1;

        public void Bind(Tables tables, TileDef tile, PropertyDef prop, int price, int myCash)
        {
            TileIndex = tile.Index;
            titleText.text = prop?.Name ?? tile.Name;
            tileArt.SetArt(!string.IsNullOrEmpty(tile.Art) ? tile.Art : prop?.Art);

            var group = prop?.ColorGroupId != null ? tables.TbColorGroup.GetOrDefault(prop.ColorGroupId.Value) : null;
            groupChip.color = GameColors.Parse(group?.Color, UITheme.Disabled);
            groupText.text = prop != null && prop.Kind == PropertyKind.Station ? "车站" : group != null ? group.Name + "色组" : "";

            priceText.text = "¥ " + price.ToString("N0");
            var basePrice = prop?.Price ?? price;
            priceNoteText.text = price < basePrice ? $"原价 {basePrice:N0}（已优惠 {basePrice - price:N0}）"
                : price > basePrice ? $"原价 {basePrice:N0}" : "";

            var rows = GameText.RentRows(prop, tables.TbConstant.MaxLevel);
            for (var i = 0; i < rentLabels.Length; i++)
            {
                var show = i < rows.Count;
                rentLabels[i].gameObject.SetActive(show);
                rentValues[i].gameObject.SetActive(show);
                if (!show) continue;
                rentLabels[i].text = rows[i].label;
                rentValues[i].text = rows[i].rent.ToString("N0");
            }

            var affordable = myCash >= price;
            buyButton.interactable = affordable;
            cashHintText.text = affordable ? $"购买后剩余 {myCash - price:N0}" : "现金不足";
        }

        /// <summary>倒计时：remain01 为剩余比例</summary>
        /// <summary>只更新进度条（每帧调用，不分配内存）</summary>
        public void SetCountdownFill(float remain01) => countdownFill.fillAmount = Mathf.Clamp01(remain01);

        public void SetCountdown(float remain01, long remainSec)
        {
            countdownFill.fillAmount = Mathf.Clamp01(remain01);
            countdownText.text = remainSec > 0 ? remainSec + " 秒" : "";
        }

        public void SetBusy(bool busy)
        {
            skipButton.interactable = !busy;
            if (busy) buyButton.interactable = false;
        }
    }
}
