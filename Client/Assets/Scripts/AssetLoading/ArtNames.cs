using DiceTycoon.Config;

namespace DiceTycoon.Client.AssetLoading
{
    /// <summary>角色头像表情（docs/ArtSpec.md：配表 avatarArt 是前缀，客户端拼编号）</summary>
    public enum AvatarMood
    {
        Happy = 1,
        Surprised = 2,
        Crying = 3,
        Smug = 4,
    }

    /// <summary>
    /// 代码里拼出来的资源名集中在这里（命名规范见 CLAUDE.md 规则 9、docs/ArtSpec.md），
    /// 缺图报告（Tools/Art/Report Missing Art）会扫描这个文件里的字符串常量。
    /// </summary>
    public static class ArtNames
    {
        public const string Coin = "icon_common_coin_01";
        public const string Assets = "icon_common_assets_01";
        public const string Timer = "icon_common_timer_01";
        public const string Trustee = "icon_common_trustee_01";
        public const string Offline = "icon_common_offline_01";
        public const string Ai = "icon_common_ai_01";
        public const string Crown = "icon_common_crown_01";
        public const string Close = "icon_common_close_01";
        public const string Ring = "ui_game_ring_01";
        public const string Progress = "ui_game_progress_01";
        public const string ProgressBg = "ui_game_progressbg_01";
        public const string Panel = "ui_common_panel_01";
        public const string Dialog = "ui_common_dialog_01";
        public const string ResultBg = "ui_result_bg_01";
        public const string Flag = "building_common_flag_01";
        public const string FlagCloth = "building_common_flagcloth_01";
        public const string Smoke = "fx_common_smoke_01";
        public const string Sparkle = "fx_common_sparkle_01";
        public const string Star = "fx_common_star_01";
        public const string Confetti = "fx_common_confetti_01";

        /// <summary>头像：前缀 + 表情编号，例如 char_maimai_avatar_01</summary>
        public static string Avatar(string prefix, AvatarMood mood = AvatarMood.Happy)
            => string.IsNullOrEmpty(prefix) ? null : $"{prefix}_{(int)mood:00}";

        // 写成完整的字面量，缺图报告才能扫到
        private static readonly string[] Buildings = { "building_common_lv1_01", "building_common_lv2_01", "building_common_lv3_01", "building_common_lv4_01" };
        private static readonly string[] Medals = { "icon_common_medal_01", "icon_common_medal_02", "icon_common_medal_03" };

        /// <summary>建筑：1–4 级（超过 4 级用 4 级的图）；0 级没有建筑</summary>
        public static string Building(int level)
            => level <= 0 ? null : Buildings[System.Math.Min(level, Buildings.Length) - 1];

        /// <summary>名次奖牌：1–3 名</summary>
        public static string Medal(int rank)
            => rank >= 1 && rank <= Medals.Length ? Medals[rank - 1] : null;

        public static string CardFrame(DeckType deck) => deck == DeckType.Chance ? "card_chance_frame_01" : "card_fate_frame_01";
        public static string CardBack(DeckType deck) => deck == DeckType.Chance ? "card_chance_back_01" : "card_fate_back_01";
    }
}
