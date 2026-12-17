using System.Text;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Board;
using DiceTycoon.Config;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>点击格子：显示格子详情（地产的价格、升级费、租金表、地主、等级、当前租金、格子上的 Buff）</summary>
    public sealed class TileInfoPopup : UIPanel
    {
        public Button maskButton;
        public Button closeButton;
        public ArtImage tileArt;
        public Text titleText;
        public Image groupChip;
        public Text typeText;
        public Text ownerText;
        public Text priceText;
        public Text[] rentLabels = new Text[5];
        public Text[] rentValues = new Text[5];
        public Text currentRentText;
        public Text buffText;
        public Text descText;

        public int TileIndex { get; private set; } = -1;

        private void Awake()
        {
            maskButton.onClick.AddListener(Hide);
            closeButton.onClick.AddListener(Hide);
        }

        public void Open(ClientLookup lookup, int index)
        {
            TileIndex = index;
            Refresh(lookup);
            Show();
        }

        /// <summary>场面变化时（打开期间）刷新</summary>
        public void Refresh(ClientLookup lookup)
        {
            var index = TileIndex;
            var tables = lookup.Tables;
            var tile = lookup.Tile(index);
            if (tile == null) return;
            var prop = lookup.Property(index);
            titleText.text = lookup.TileName(index);
            tileArt.SetArt(!string.IsNullOrEmpty(tile.Art) ? tile.Art : prop?.Art);

            var group = prop?.ColorGroupId != null ? tables.TbColorGroup.GetOrDefault(prop.ColorGroupId.Value) : null;
            groupChip.gameObject.SetActive(group != null);
            if (group != null) groupChip.color = GameColors.Parse(group.Color, UITheme.Disabled);
            typeText.text = GameText.TileTypeName(tile.Type) + (group != null ? " · " + group.Name + "色组" : "");

            var hasProp = prop != null;
            var owner = lookup.Owner(index);
            var level = lookup.Level(index);
            if (hasProp)
            {
                ownerText.text = owner.HasValue
                    ? $"地主：<color=#{ColorUtility.ToHtmlStringRGB(GameColors.Seat(owner.Value))}>{lookup.Nickname(owner.Value)}</color>" +
                      (prop.Kind == PropertyKind.Land ? $"　等级 {level}" : "")
                    : "无主，可购买";
                priceText.text = prop.Kind == PropertyKind.Land
                    ? $"地价 {prop.Price:N0}　升级 {prop.UpgradeCost:N0}/级"
                    : $"地价 {prop.Price:N0}（车站不能升级）";
            }
            else
            {
                ownerText.text = "";
                priceText.text = "";
            }

            var rows = GameText.RentRows(prop, tables.TbConstant.MaxLevel);
            // 当前所在的行：普通地产按等级；车站按地主拥有的车站数
            var current = -1;
            if (owner.HasValue && hasProp)
            {
                if (prop.Kind == PropertyKind.Land) current = level;
                else
                {
                    var stations = 0;
                    foreach (var p in lookup.Snapshot.Properties)
                        if (p.OwnerSeat == owner && lookup.Property(p.TileIndex)?.Kind == PropertyKind.Station) stations++;
                    current = stations - 1;
                }
            }
            for (var i = 0; i < rentLabels.Length; i++)
            {
                var show = i < rows.Count;
                rentLabels[i].gameObject.SetActive(show);
                rentValues[i].gameObject.SetActive(show);
                if (!show) continue;
                var color = i == current ? UITheme.Highlight : UITheme.Text;
                rentLabels[i].text = rows[i].label;
                rentValues[i].text = rows[i].rent.ToString("N0");
                rentLabels[i].color = color;
                rentValues[i].color = color;
            }
            currentRentText.text = owner.HasValue ? $"当前租金 {lookup.Model.DisplayRent(index):N0}（未计技能/卡牌效果）" : "";

            var sb = new StringBuilder();
            var state = lookup.PropertyState(index);
            if (state?.Buffs != null)
                foreach (var b in state.Buffs)
                {
                    var def = tables.TbBuff.GetOrDefault(b.BuffId);
                    sb.Append(def?.Name ?? b.BuffId).Append("：").Append(def?.Desc).Append(RoundsText(b.RemainingRounds)).Append('\n');
                }
            buffText.text = sb.ToString().TrimEnd();
            descText.text = prop?.Desc ?? "";
        }

        public static string RoundsText(int remaining) => remaining > 0 ? $"（剩 {remaining} 轮）" : "（本回合）";
    }
}
