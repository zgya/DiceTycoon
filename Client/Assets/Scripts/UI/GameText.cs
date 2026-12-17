using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;

namespace DiceTycoon.Client.UI
{
    /// <summary>界面文案：地产租金表、目标选择提示、效果飘字等。只读配表，不计算规则结果</summary>
    public static class GameText
    {
        /// <summary>
        /// 租金表的行：普通地产是“空地、1–4 级”，车站是“拥有 1–4 个车站”。
        /// maxLevel 来自 TbConstant.maxLevel（和规则一致：表里多出来的等级不显示）
        /// </summary>
        public static List<(string label, int rent)> RentRows(PropertyDef def, int maxLevel)
        {
            var rows = new List<(string, int)>();
            if (def?.Rents == null) return rows;
            if (def.Kind == PropertyKind.Station)
            {
                for (var i = 0; i < def.Rents.Count; i++) rows.Add(($"拥有 {i + 1} 个车站", def.Rents[i]));
                return rows;
            }
            var count = System.Math.Min(def.Rents.Count, maxLevel + 1);
            for (var i = 0; i < count; i++) rows.Add((i == 0 ? "空地" : $"{i} 级", def.Rents[i]));
            return rows;
        }

        public static string TileTypeName(TileType type)
        {
            switch (type)
            {
                case TileType.Start: return "起点";
                case TileType.Property: return "地产";
                case TileType.Station: return "车站";
                case TileType.Chance: return "机会";
                case TileType.Fate: return "命运";
                case TileType.Tax: return "税务";
                case TileType.Jail: return "拘留所";
                case TileType.GoToJail: return "警务亭";
                case TileType.Rest: return "休息区";
                default: return type.ToString();
            }
        }

        public static string DeckName(DeckType deck) => deck == DeckType.Chance ? "机会" : "命运";

        /// <summary>选择模式的提示</summary>
        public static string TargetHint(TargetSpec spec)
        {
            switch (spec)
            {
                case ChosenOwnProperty _: return "选择自己的一块地产";
                case ChosenOpponentProperty _: return "选择对手的一块地产";
                case ChosenOpponent _: return "选择一名对手";
                case ChosenNumber n: return $"选择点数（{n.Min}–{n.Max}）";
                default: return "选择目标";
            }
        }

        /// <summary>目标参数是否需要玩家选择（全部为空表示不用选）</summary>
        public static bool NeedsChoice(TargetArgs args)
            => args != null && (args.PlayerSeat.HasValue || args.TileIndex.HasValue || args.Number.HasValue);

        /// <summary>效果来源的名字（卡牌、技能、Buff、格子）</summary>
        public static string SourceName(Tables tables, EffectSourceKind kind, string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            switch (kind)
            {
                case EffectSourceKind.Card: return tables.TbCard.GetOrDefault(id)?.Name ?? id;
                case EffectSourceKind.Skill: return tables.TbSkill.GetOrDefault(id)?.Name ?? id;
                case EffectSourceKind.Buff: return tables.TbBuff.GetOrDefault(id)?.Name ?? id;
                default: return id;
            }
        }

        /// <summary>效果来源的图标资源名</summary>
        public static string SourceIcon(Tables tables, EffectSourceKind kind, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            switch (kind)
            {
                case EffectSourceKind.Card: return tables.TbCard.GetOrDefault(id)?.Art;
                case EffectSourceKind.Skill: return tables.TbSkill.GetOrDefault(id)?.Icon;
                case EffectSourceKind.Buff: return tables.TbBuff.GetOrDefault(id)?.Icon;
                default: return null;
            }
        }

        /// <summary>EffectApplied 的飘字：来源名 + 效果（数值含义见 Shared/Rules/Effects/Effects.cs 的 EmitEffect）</summary>
        public static string Effect(Tables tables, EffectAppliedEvent e)
        {
            var source = SourceName(tables, e.SourceKind, e.SourceId);
            string what;
            switch (e.EffectType)
            {
                case "ModifyAmountPercent": what = (e.Value > 0 ? "+" : "") + e.Value + "%"; break;
                case "ModifyAmountFlat": what = (e.Value > 0 ? "+" : "") + e.Value.ToString("N0"); break;
                case "SetAmount": what = "→ " + e.Value; break;
                case "CancelAction": what = "生效"; break;
                default: what = e.Value != 0 ? e.Value.ToString() : ""; break;
            }
            return string.IsNullOrEmpty(what) ? source : $"{source} {what}";
        }

        public static string MoneyReason(MoneyReason reason)
        {
            switch (reason)
            {
                case Shared.Protocol.MoneyReason.Tax: return "缴税";
                case Shared.Protocol.MoneyReason.BuyProperty: return "购地";
                case Shared.Protocol.MoneyReason.Upgrade: return "升级";
                case Shared.Protocol.MoneyReason.SellBuilding: return "拆楼";
                case Shared.Protocol.MoneyReason.SellLand: return "卖地";
                case Shared.Protocol.MoneyReason.ForceBuy: return "收购";
                default: return "";
            }
        }
    }
}
