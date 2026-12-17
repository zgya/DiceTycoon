using System.Collections.Generic;
using System.Text;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Board;
using DiceTycoon.Config;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>点击玩家栏：该玩家的角色、技能、现金、总资产、地产清单、手牌、Buff</summary>
    public sealed class PlayerInfoPopup : UIPanel
    {
        public Button maskButton;
        public Button closeButton;
        public ArtImage portrait;
        public Image colorBar;
        public Text nameText;
        public Text characterText;
        public Text moneyText;
        public Text skillsText;
        public Text propertiesText;
        public Text handText;
        public Text statusText;

        public int Seat { get; private set; } = -1;

        private void Awake()
        {
            maskButton.onClick.AddListener(Hide);
            closeButton.onClick.AddListener(Hide);
        }

        public void Open(ClientLookup lookup, int seat, int[] assets)
        {
            Seat = seat;
            Refresh(lookup, assets);
            Show();
        }

        public void Refresh(ClientLookup lookup, int[] assets)
        {
            var tables = lookup.Tables;
            var p = lookup.Player(Seat);
            if (p == null) return;
            var character = tables.TbCharacter.GetOrDefault(p.CharacterId);
            portrait.SetArt(character?.PortraitArt, GameColors.Seat(Seat));
            colorBar.color = GameColors.Seat(Seat);
            var me = lookup.Model != null && Seat == lookup.Model.ViewerSeat;
            nameText.text = p.Nickname + (me ? "（我）" : "") + (p.IsAI ? "  [AI]" : "");
            characterText.text = character != null ? $"{character.Name} · {character.Title}" : "";
            var total = assets != null && Seat < assets.Length ? assets[Seat] : p.Cash;
            moneyText.text = $"现金 {p.Cash:N0}　总资产 {total:N0}";

            var sb = new StringBuilder();
            var passive = character != null ? tables.TbSkill.GetOrDefault(character.PassiveSkillId) : null;
            var active = character != null ? tables.TbSkill.GetOrDefault(character.ActiveSkillId) : null;
            if (passive != null) sb.Append("<b>被动·").Append(passive.Name).Append("</b>：").Append(passive.Desc).Append('\n');
            if (active != null)
                sb.Append("<b>主动·").Append(active.Name).Append("</b>").Append(p.ActiveSkillUsed ? "（已使用）" : "（可用 1 次）")
                    .Append("：").Append(active.Desc);
            skillsText.text = sb.ToString();

            // 地产按色组列出
            sb.Clear();
            var groups = new SortedDictionary<string, List<string>>();
            var count = 0;
            foreach (var prop in lookup.Snapshot.Properties)
            {
                if (prop.OwnerSeat != Seat) continue;
                count++;
                var def = lookup.Property(prop.TileIndex);
                var group = def?.ColorGroupId != null ? tables.TbColorGroup.GetOrDefault(def.ColorGroupId.Value) : null;
                var key = def != null && def.Kind == PropertyKind.Station ? "车站" : group?.Name ?? "其他";
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<string>();
                list.Add(def?.Kind == PropertyKind.Land ? $"{def.Name} {prop.Level}级" : def?.Name);
            }
            foreach (var kv in groups) sb.Append(kv.Key).Append("：").Append(string.Join("、", kv.Value)).Append('\n');
            propertiesText.text = count == 0 ? "地产：暂无" : $"地产 {count} 块\n" + sb.ToString().TrimEnd();

            // 手牌：自己的看得到内容，别人的只有张数
            if (me && p.Hand != null && p.Hand.Count > 0)
                handText.text = "手牌：" + string.Join("、", p.Hand.ConvertAll(h => tables.TbCard.GetOrDefault(h.CardId)?.Name ?? h.CardId));
            else
                handText.text = $"手牌 {p.HandCount} 张";

            sb.Clear();
            if (p.Bankrupt) sb.Append("已破产").Append(p.Rank.HasValue ? $"（第 {p.Rank} 名）" : "").Append('　');
            if (p.JailTurns > 0) sb.Append($"拘留中（还要跳过 {p.JailTurns} 回合）　");
            if (p.Hosted) sb.Append("托管中　");
            if (!p.Online) sb.Append("离线　");
            if (p.Buffs != null)
                foreach (var b in p.Buffs)
                {
                    var def = tables.TbBuff.GetOrDefault(b.BuffId);
                    sb.Append(def?.Name ?? b.BuffId).Append(TileInfoPopup.RoundsText(b.RemainingRounds)).Append('　');
                }
            statusText.text = sb.ToString().TrimEnd();
        }
    }
}
