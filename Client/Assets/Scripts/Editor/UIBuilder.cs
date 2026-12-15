using System.IO;
using System.Linq;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Board;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Scenes;
using DiceTycoon.Client.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using F = DiceTycoon.Client.UI.UIFactory;

namespace DiceTycoon.Client.Editor
{
    /// <summary>
    /// Tools/Build UI：用代码生成全部 UI Prefab 和 Boot/Lobby/Game 场景，并生成 ConfigBundle、设置 Build Settings。
    /// 生成物会被覆盖，不要手改；要改布局就改这里再重新生成。
    /// 所有图片都挂 ArtImage（资源名 + 纯色占位），换正式图只需放入同名资源（见 AssetService）。
    /// </summary>
    public static class UIBuilder
    {
        private const string PrefabDir = "Assets/Prefabs/UI";
        private const string BoardPrefabDir = "Assets/Prefabs/Board";
        private const string SceneDir = "Assets/Scenes";
        private const string ResourcesDir = "Assets/Resources";

        [MenuItem("Tools/Build UI", priority = 0)]
        public static void BuildAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Build UI", "运行中不能生成场景，请先停止 Play 再执行。", "好");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            try
            {
                EditorUtility.DisplayProgressBar("Build UI", "ConfigBundle", 0.1f);
                BuildConfigBundle();
                EditorUtility.DisplayProgressBar("Build UI", "Prefabs", 0.3f);
                var prefabs = BuildPrefabs();
                EditorUtility.DisplayProgressBar("Build UI", "Scenes", 0.6f);
                BuildScenes(prefabs);
                EditorUtility.DisplayProgressBar("Build UI", "Player Settings", 0.9f);
                ConfigurePlayerSettings();
                AssetDatabase.SaveAssets();
                EditorSceneManager.OpenScene($"{SceneDir}/{SceneNames.Boot}.unity");
                Debug.Log("[Build UI] 完成：Prefab 在 " + PrefabDir + "，场景 Boot/Lobby/Game 已加入 Build Settings");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        [MenuItem("Tools/Rebuild Config Bundle", priority = 1)]
        public static void BuildConfigBundle()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("[Build UI] 运行中不能生成 ConfigBundle，请先停止 Play");
                return;
            }
            EnsureFolder(ResourcesDir);
            var path = $"{ResourcesDir}/{ConfigBundle.ResourcePath}.asset";
            var bundle = AssetDatabase.LoadAssetAtPath<ConfigBundle>(path);
            if (bundle == null)
            {
                bundle = ScriptableObject.CreateInstance<ConfigBundle>();
                AssetDatabase.CreateAsset(bundle, path);
            }
            var tables = AssetDatabase.FindAssets("t:TextAsset", new[] { ConfigBundle.SharedDataFolder })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.EndsWith(".bytes"))
                .OrderBy(p => p)
                .Select(AssetDatabase.LoadAssetAtPath<TextAsset>)
                .ToArray();
            if (tables.Length == 0)
                Debug.LogError($"[Build UI] {ConfigBundle.SharedDataFolder} 下没有配表，请先运行 Tables/gen.bat");
            bundle.TablesAssets = tables;
            EditorUtility.SetDirty(bundle);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Build UI] ConfigBundle：{tables.Length} 张表");
        }

        // ================= Prefab =================

        private sealed class Prefabs
        {
            public GameObject Boot, Lobby, Settings, Matching, CharSelect, Toast, Banner, GameHud, Tile, Pawn;
        }

        private static Prefabs BuildPrefabs()
        {
            EnsureFolder(PrefabDir);
            return new Prefabs
            {
                Boot = Save(BuildBootView(), "BootView"),
                Lobby = Save(BuildLobbyPanel(), "LobbyPanel"),
                Settings = Save(BuildSettingsPanel(), "SettingsPanel"),
                Matching = Save(BuildMatchingPanel(), "MatchingPanel"),
                CharSelect = Save(BuildCharSelectPanel(), "CharSelectPanel"),
                Toast = Save(BuildToast(), "Toast"),
                Banner = Save(BuildConnectionBanner(), "ConnectionBanner"),
                GameHud = Save(BuildGameHud(), "GameHud"),
                Tile = SaveWorld(BuildTile(), "Tile"),
                Pawn = SaveWorld(BuildPawn(), "Pawn"),
            };
        }

        private static GameObject Save(GameObject root, string name)
        {
            var path = $"{PrefabDir}/{name}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        /// <summary>一个铺满全屏的根节点（不挂在 Canvas 下，存成 Prefab 后再放进场景）</summary>
        private static RectTransform Root(string name)
        {
            var rt = F.CreateRect(name, null);
            F.Stretch(rt);
            return rt;
        }

        private static RectTransform Fill(Graphic g, float l = 0, float t = 0, float r = 0, float b = 0) => F.Stretch(g.rectTransform, l, t, r, b);

        private static T At<T>(T c, Vector2 anchor, float x, float y, float w, float h) where T : Component
        {
            F.Place((RectTransform)c.transform, anchor, new Vector2(x, y), new Vector2(w, h));
            return c;
        }

        private static GameObject BuildBootView()
        {
            var root = Root("BootView");
            Fill(F.CreateImage("Background", root, "ui_boot_bg_01", UITheme.Background));
            At(F.CreateText("Title", root, "掷骰大亨", 120, UITheme.Highlight, TextAnchor.MiddleCenter, FontStyle.Bold), F.Center, 0, 80, 1200, 160);
            At(F.CreateText("Status", root, "加载中…", UITheme.FontNormal, UITheme.TextDim), F.Center, 0, -80, 1200, 60);
            return root.gameObject;
        }

        private static GameObject BuildLobbyPanel()
        {
            var root = Root("LobbyPanel");
            var panel = root.gameObject.AddComponent<LobbyPanel>();
            Fill(F.CreateImage("Background", root, "ui_lobby_bg_01", UITheme.Background));

            At(F.CreateText("Title", root, "掷骰大亨", UITheme.FontTitle, UITheme.Highlight, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -50, 1000, 140);
            panel.playerText = At(F.CreateText("Player", root, "游客（未登录）", UITheme.FontNormal, UITheme.Text, TextAnchor.MiddleLeft, FontStyle.Bold), F.TopLeft, 40, -36, 640, 56);
            panel.statusText = At(F.CreateText("Status", root, "未连接", UITheme.FontSmall, UITheme.TextDim, TextAnchor.MiddleLeft), F.TopLeft, 40, -96, 640, 80);
            panel.settingsButton = At(F.CreateButton("SettingsButton", root, "设置", "ui_common_button_02", UITheme.Secondary), F.TopRight, -40, -40, 200, 90);

            At(F.CreateText("MapLabel", root, "选择地图", UITheme.FontLarge, UITheme.Text), F.Center, 0, 250, 600, 70);
            var list = F.CreateRect("MapList", root);
            F.Place(list, F.Center, new Vector2(0, 20), new Vector2(1600, 360));
            F.AddHorizontal(list.gameObject, 40);
            panel.mapList = list;
            panel.mapItemTemplate = BuildMapItem(list);

            panel.loginButton = At(F.CreateButton("LoginButton", root, "游客登录", "ui_common_button_01", UITheme.Secondary, UITheme.FontLarge), F.Bottom, -300, 70, 480, 130);
            panel.startButton = At(F.CreateButton("StartButton", root, "开始匹配", "ui_common_button_01", UITheme.Primary, UITheme.FontLarge), F.Bottom, 300, 70, 480, 130);
            panel.versionText = At(F.CreateText("Version", root, "v1.0", 24, UITheme.TextDim, TextAnchor.LowerRight), F.BottomRight, -30, 20, 300, 40);
            return root.gameObject;
        }

        private static MapItemView BuildMapItem(Transform parent)
        {
            var item = F.CreateRect("MapItemTemplate", parent);
            item.sizeDelta = new Vector2(420, 340);
            var view = item.gameObject.AddComponent<MapItemView>();
            var frame = F.CreateImage("SelectedFrame", item, "ui_lobby_mapselected_01", UITheme.Highlight);
            Fill(frame, -8, -8, -8, -8);
            view.selectedFrame = frame.gameObject;
            view.button = F.CreateButton("Card", item, "", "ui_lobby_mapcard_01", UITheme.Panel);
            F.Stretch((RectTransform)view.button.transform);
            Object.DestroyImmediate(view.button.transform.Find("Label").gameObject);
            var card = view.button.transform;
            view.thumb = At(F.CreateImage("Thumb", card, "map_default_thumb_01", UITheme.Disabled), F.Top, 0, -20, 380, 200).GetComponent<ArtImage>();
            view.nameText = At(F.CreateText("Name", card, "地图", 40, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -228, 380, 50);
            view.descText = At(F.CreateText("Desc", card, "", 24, UITheme.TextDim), F.Top, 0, -280, 380, 50);
            return view;
        }

        private static GameObject BuildSettingsPanel()
        {
            var root = Root("SettingsPanel");
            var panel = root.gameObject.AddComponent<SettingsPanel>();
            Fill(F.CreateImage("Mask", root, null, UITheme.Mask, raycast: true));
            var dialog = At(F.CreateImage("Dialog", root, "ui_common_dialog_01", UITheme.Panel, raycast: true), F.Center, 0, 0, 1100, 640).transform;

            At(F.CreateText("Title", dialog, "设置", UITheme.FontLarge, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -30, 1000, 70);
            At(F.CreateText("ServerLabel", dialog, "服务器地址", UITheme.FontNormal, UITheme.Text, TextAnchor.MiddleLeft), F.TopLeft, 50, -130, 300, 80);
            panel.serverInput = At(F.CreateInput("ServerInput", dialog, "192.168.1.5"), F.TopLeft, 360, -130, 690, 80);
            panel.serverInput.contentType = InputField.ContentType.Standard;
            At(F.CreateText("NicknameLabel", dialog, "昵称", UITheme.FontNormal, UITheme.Text, TextAnchor.MiddleLeft), F.TopLeft, 50, -240, 300, 80);
            panel.nicknameInput = At(F.CreateInput("NicknameInput", dialog, "首次登录时使用，可不填"), F.TopLeft, 360, -240, 690, 80);
            panel.nicknameInput.characterLimit = 12;
            panel.hintText = At(F.CreateText("Hint", dialog, "", 26, UITheme.TextDim, TextAnchor.UpperLeft), F.TopLeft, 50, -350, 1000, 100);

            panel.resetButton = At(F.CreateButton("ResetButton", dialog, "恢复默认", "ui_common_button_02", UITheme.Secondary), F.Bottom, -340, 40, 280, 100);
            panel.cancelButton = At(F.CreateButton("CancelButton", dialog, "取消", "ui_common_button_03", UITheme.Disabled), F.Bottom, 0, 40, 280, 100);
            panel.saveButton = At(F.CreateButton("SaveButton", dialog, "保存", "ui_common_button_01", UITheme.Primary), F.Bottom, 340, 40, 280, 100);
            return root.gameObject;
        }

        private static GameObject BuildMatchingPanel()
        {
            var root = Root("MatchingPanel");
            var panel = root.gameObject.AddComponent<MatchingPanel>();
            Fill(F.CreateImage("Background", root, "ui_match_bg_01", UITheme.Background));
            var card = At(F.CreateImage("Card", root, "ui_common_dialog_01", UITheme.Panel), F.Center, 0, 0, 900, 620).transform;
            panel.titleText = At(F.CreateText("Title", card, "正在匹配...", 64, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -40, 800, 90);
            panel.mapText = At(F.CreateText("Map", card, "", 32, UITheme.TextDim), F.Top, 0, -140, 800, 50);
            panel.waitedText = At(F.CreateText("Waited", card, "已等待 0 秒", UITheme.FontLarge, UITheme.Text), F.Top, 0, -220, 800, 70);
            panel.countText = At(F.CreateText("Count", card, "已匹配 1/3", UITheme.FontLarge, UITheme.Highlight, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -300, 800, 70);
            panel.aiHintText = At(F.CreateText("AiHint", card, "AI 已加入，即将开始", UITheme.FontNormal, UITheme.AiBadge, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -385, 800, 60);
            panel.aiHintText.gameObject.SetActive(false);
            panel.cancelButton = At(F.CreateButton("CancelButton", card, "取消匹配", "ui_common_button_03", UITheme.Danger, UITheme.FontLarge), F.Bottom, 0, 40, 380, 110);
            return root.gameObject;
        }

        private static GameObject BuildCharSelectPanel()
        {
            var root = Root("CharSelectPanel");
            var panel = root.gameObject.AddComponent<CharSelectPanel>();
            Fill(F.CreateImage("Background", root, "ui_charselect_bg_01", UITheme.Background));
            At(F.CreateText("Title", root, "选择角色", 56, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -24, 800, 80);
            panel.countdownText = At(F.CreateText("Countdown", root, "10", UITheme.FontTitle, UITheme.Highlight, TextAnchor.MiddleCenter, FontStyle.Bold), F.TopRight, -50, -20, 260, 130);
            panel.hintText = At(F.CreateText("Hint", root, "请选择角色", 30, UITheme.TextDim), F.Top, 0, -106, 1200, 46);
            panel.noticeText = At(F.CreateText("Notice", root, "", 28, UITheme.AiBadge, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -152, 1200, 42);

            var list = F.CreateRect("CharList", root);
            F.Place(list, F.Top, new Vector2(0, -210), new Vector2(1800, 560));
            F.AddGrid(list.gameObject, new Vector2(320, 260), new Vector2(30, 30), 5);
            panel.charList = list;
            panel.charTemplate = BuildCharItem(list);

            var players = F.CreateRect("Players", root);
            F.Place(players, F.Bottom, new Vector2(0, 24), new Vector2(1800, 190));
            F.AddHorizontal(players.gameObject, 40);
            panel.playerSlots = new PlayerSlotView[3];
            for (var i = 0; i < 3; i++) panel.playerSlots[i] = BuildPlayerSlot(players, i);
            return root.gameObject;
        }

        private static CharItemView BuildCharItem(Transform parent)
        {
            var item = F.CreateRect("CharTemplate", parent);
            var view = item.gameObject.AddComponent<CharItemView>();
            var frame = F.CreateImage("MineFrame", item, "ui_charselect_selected_01", UITheme.Highlight);
            Fill(frame, -8, -8, -8, -8);
            frame.gameObject.SetActive(false);
            view.mineFrame = frame.gameObject;
            view.button = F.CreateButton("Card", item, "", "ui_charselect_card_01", UITheme.Panel);
            F.Stretch((RectTransform)view.button.transform);
            Object.DestroyImmediate(view.button.transform.Find("Label").gameObject);
            var card = view.button.transform;
            view.portrait = At(F.CreateImage("Portrait", card, "char_default_portrait_01", UITheme.Disabled), F.Top, 0, -12, 296, 150).GetComponent<ArtImage>();
            view.nameText = At(F.CreateText("Name", card, "角色", UITheme.FontNormal, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -166, 296, 46);
            view.titleText = At(F.CreateText("Title", card, "", 24, UITheme.TextDim), F.Top, 0, -210, 296, 36);
            var mask = F.CreateImage("TakenMask", item, null, UITheme.Mask);
            Fill(mask);
            view.takenText = F.CreateText("TakenText", mask.transform, "已被选择", UITheme.FontNormal, UITheme.TextDim, TextAnchor.MiddleCenter, FontStyle.Bold);
            Fill(view.takenText);
            mask.gameObject.SetActive(false);
            view.takenMask = mask.gameObject;
            return view;
        }

        private static PlayerSlotView BuildPlayerSlot(Transform parent, int seat)
        {
            var slot = F.CreateRect("Player" + seat, parent);
            slot.sizeDelta = new Vector2(560, 180);
            var view = slot.gameObject.AddComponent<PlayerSlotView>();
            var frame = F.CreateImage("MeFrame", slot, "ui_charselect_meframe_01", UITheme.Highlight);
            Fill(frame, -6, -6, -6, -6);
            frame.gameObject.SetActive(false);
            view.meFrame = frame.gameObject;
            Fill(F.CreateImage("Background", slot, "ui_charselect_playerslot_01", UITheme.Panel));
            view.avatar = At(F.CreateImage("Avatar", slot, null, UITheme.Disabled), F.Left, 20, 0, 140, 140).gameObject.AddComponent<ArtImage>();
            view.nameText = At(F.CreateText("Name", slot, "玩家", UITheme.FontNormal, UITheme.Text, TextAnchor.MiddleLeft, FontStyle.Bold), F.Left, 180, 32, 360, 56);
            view.charText = At(F.CreateText("Character", slot, "选择中…", 30, UITheme.TextDim, TextAnchor.MiddleLeft), F.Left, 180, -34, 360, 50);
            var badge = At(F.CreateImage("AiBadge", slot, "ui_common_aibadge_01", UITheme.AiBadge), F.TopRight, -12, -12, 90, 50);
            Fill(F.CreateText("Label", badge.transform, "AI", 30, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold));
            badge.gameObject.SetActive(false);
            view.aiBadge = badge.gameObject;
            return view;
        }

        private static GameObject BuildToast()
        {
            var root = F.CreateRect("Toast", null);
            F.Place(root, F.Bottom, new Vector2(0, 190), new Vector2(1100, 90));
            var view = root.gameObject.AddComponent<ToastView>();
            view.group = root.gameObject.AddComponent<CanvasGroup>();
            view.group.alpha = 0;
            view.group.blocksRaycasts = false;
            view.group.interactable = false;
            Fill(F.CreateImage("Background", root, "ui_common_toast_01", UITheme.PanelDark));
            view.text = F.CreateText("Text", root, "", UITheme.FontNormal, UITheme.Text);
            Fill(view.text, 24, 6, 24, 6);
            return root.gameObject;
        }

        private static GameObject BuildConnectionBanner()
        {
            var root = Root("ConnectionBanner");
            var view = root.gameObject.AddComponent<ConnectionBanner>();
            var bar = F.CreateImage("Bar", root, "ui_common_banner_01", UITheme.Danger);
            var rt = bar.rectTransform;
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(1, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(0, 64);
            view.text = F.CreateText("Text", bar.transform, "网络中断，正在重连…", 30, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            Fill(view.text);
            bar.gameObject.SetActive(false);
            view.root = bar.gameObject;
            return root.gameObject;
        }

        private static GameObject BuildGameHud()
        {
            var root = Root("GameHud");
            var hud = root.gameObject.AddComponent<GameHud>();

            // 顶部：玩家卡
            var cards = F.CreateRect("PlayerCards", root);
            F.Place(cards, F.Top, new Vector2(0, -14), new Vector2(1400, 130));
            F.AddHorizontal(cards.gameObject, 30);
            hud.playerCards = new PlayerCardView[3];
            for (var i = 0; i < 3; i++) hud.playerCards[i] = BuildPlayerCard(cards, i);

            hud.roundText = At(F.CreateText("Round", root, "", 30, UITheme.Text, TextAnchor.MiddleLeft, FontStyle.Bold), F.TopLeft, 24, -158, 600, 48);
            hud.roundText.gameObject.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.7f);
            hud.overviewButton = At(F.CreateButton("OverviewButton", root, "全图", "ui_common_button_02", UITheme.Secondary, 32), F.TopRight, -24, -24, 200, 84);
            hud.speedText = At(F.CreateText("Speed", root, "", 24, UITheme.Highlight, TextAnchor.MiddleRight), F.TopRight, -24, -116, 360, 40);

            // 底部状态行
            var infoBar = At(F.CreateImage("InfoBar", root, "ui_game_infobar_01", UITheme.PanelDark), F.Bottom, 0, 20, 1500, 70);
            hud.infoText = F.CreateText("Info", infoBar.transform, "", 30, UITheme.Text);
            Fill(hud.infoText, 20, 4, 20, 4);

            // 骰子
            hud.dice = BuildDice(root);

            // 横幅
            var banner = At(F.CreateImage("Banner", root, "ui_game_banner_01", UITheme.PanelDark), F.Center, 0, 140, 900, 140);
            hud.banner = banner.gameObject.AddComponent<CanvasGroup>();
            hud.banner.blocksRaycasts = false;
            hud.bannerText = F.CreateText("Text", banner.transform, "", 64, UITheme.Highlight, TextAnchor.MiddleCenter, FontStyle.Bold);
            Fill(hud.bannerText);

            // 飘字层
            var floatRoot = F.CreateRect("FloatText", root);
            F.Stretch(floatRoot);
            var layer = floatRoot.gameObject.AddComponent<FloatTextLayer>();
            var tpl = F.CreateText("Template", floatRoot, "+1000", 40, UITheme.Highlight, TextAnchor.MiddleCenter, FontStyle.Bold);
            F.Place(tpl.rectTransform, F.Center, Vector2.zero, new Vector2(600, 60));
            var outline = tpl.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.8f);
            outline.effectDistance = new Vector2(2, -2);
            layer.template = tpl;
            hud.floatText = layer;

            hud.backButton = At(F.CreateButton("BackButton", root, "返回大厅", "ui_common_button_01", UITheme.Primary, UITheme.FontNormal), F.BottomRight, -30, 110, 320, 100);
            hud.backButton.gameObject.SetActive(false);
            return root.gameObject;
        }

        private static PlayerCardView BuildPlayerCard(Transform parent, int seat)
        {
            var card = F.CreateRect("Player" + seat, parent);
            card.sizeDelta = new Vector2(440, 130);
            var view = card.gameObject.AddComponent<PlayerCardView>();
            var frame = F.CreateImage("TurnFrame", card, "ui_game_turnframe_01", UITheme.Highlight);
            Fill(frame, -6, -6, -6, -6);
            frame.gameObject.SetActive(false);
            view.turnFrame = frame.gameObject;
            Fill(F.CreateImage("Background", card, "ui_game_playercard_01", UITheme.PanelDark));
            view.colorBar = F.CreateImage("ColorBar", card, null, UITheme.Primary);
            var bar = view.colorBar.rectTransform;
            bar.anchorMin = new Vector2(0, 0);
            bar.anchorMax = new Vector2(0, 1);
            bar.pivot = new Vector2(0, 0.5f);
            bar.anchoredPosition = Vector2.zero;
            bar.sizeDelta = new Vector2(12, 0);
            view.avatar = At(F.CreateImage("Avatar", card, null, UITheme.Disabled), F.Left, 24, 0, 96, 96).gameObject.AddComponent<ArtImage>();
            view.nameText = At(F.CreateText("Name", card, "玩家", 28, UITheme.Text, TextAnchor.MiddleLeft, FontStyle.Bold), F.Left, 134, 38, 290, 40);
            view.cashText = At(F.CreateText("Cash", card, "¥ 0", 36, UITheme.Highlight, TextAnchor.MiddleLeft, FontStyle.Bold), F.Left, 134, 0, 290, 44);
            view.statusText = At(F.CreateText("Status", card, "", 22, UITheme.TextDim, TextAnchor.MiddleLeft), F.Left, 134, -38, 290, 34);
            var badge = At(F.CreateImage("AiBadge", card, "ui_common_aibadge_01", UITheme.AiBadge), F.TopRight, -10, -10, 70, 40);
            Fill(F.CreateText("Label", badge.transform, "AI", 24, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold));
            badge.gameObject.SetActive(false);
            view.aiBadge = badge.gameObject;
            var mask = F.CreateImage("BankruptMask", card, null, UITheme.Mask);
            Fill(mask);
            Fill(F.CreateText("Label", mask.transform, "破产", 40, UITheme.Danger, TextAnchor.MiddleCenter, FontStyle.Bold));
            mask.gameObject.SetActive(false);
            view.bankruptMask = mask.gameObject;
            return view;
        }

        private static DiceView BuildDice(Transform parent)
        {
            var root = F.CreateRect("Dice", parent);
            F.Place(root, F.Bottom, new Vector2(0, 104), new Vector2(560, 190));
            var view = root.gameObject.AddComponent<DiceView>();
            view.group = root.gameObject.AddComponent<CanvasGroup>();
            view.group.blocksRaycasts = false;
            var row = F.CreateRect("Row", root);
            F.Place(row, F.Top, Vector2.zero, new Vector2(560, 130));
            F.AddHorizontal(row.gameObject, 30);
            view.dice = new RectTransform[3];
            view.faces = new Text[3];
            for (var i = 0; i < 3; i++)
            {
                var die = F.CreateImage("Die" + i, row, "ui_game_dice_01", new Color32(0xFF, 0xFC, 0xF5, 0xFF));
                die.rectTransform.sizeDelta = new Vector2(120, 120);
                view.dice[i] = die.rectTransform;
                view.faces[i] = F.CreateText("Face", die.transform, "6", 76, new Color32(0x33, 0x33, 0x33, 0xFF), TextAnchor.MiddleCenter, FontStyle.Bold);
                Fill(view.faces[i]);
            }
            view.totalText = At(F.CreateText("Total", root, "", 30, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold), F.Bottom, 0, 6, 560, 46);
            var outline = view.totalText.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.8f);
            return view;
        }

        // ================= 棋盘物体（世界空间） =================

        private static GameObject SaveWorld(GameObject root, string name)
        {
            EnsureFolder(BoardPrefabDir);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{BoardPrefabDir}/{name}.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static T WorldChild<T>(string name, Transform parent, Vector3 localPos) where T : Component
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            return go.AddComponent<T>();
        }

        private static ArtSprite WorldArt(string name, Transform parent, Vector3 localPos)
        {
            WorldChild<SpriteRenderer>(name, parent, localPos);
            return parent.Find(name).gameObject.AddComponent<ArtSprite>();
        }

        private static TextMesh WorldText(string name, Transform parent, Vector3 localPos, string text, float charSize, Color color, FontStyle style)
        {
            var tm = WorldChild<TextMesh>(name, parent, localPos);
            tm.font = F.DefaultFont;
            tm.GetComponent<MeshRenderer>().sharedMaterial = F.DefaultFont.material;
            tm.text = text;
            tm.fontSize = 48;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = style;
            tm.color = color;
            return tm;
        }

        private static GameObject BuildTile()
        {
            var root = new GameObject("Tile");
            var view = root.AddComponent<TileView>();
            view.highlight = WorldChild<SpriteRenderer>("Highlight", root.transform, Vector3.zero);
            view.baseSprite = WorldArt("Base", root.transform, Vector3.zero);
            view.groupBand = WorldArt("GroupBand", root.transform, new Vector3(0, 0.26f, 0));
            view.ownerMark = WorldArt("OwnerMark", root.transform, new Vector3(0.55f, 0.02f, 0));
            view.building = WorldArt("Building", root.transform, new Vector3(-0.55f, -0.02f, 0));
            view.label = WorldText("Label", root.transform, new Vector3(0, -0.26f, 0), "格子", 0.035f, new Color32(0x3A, 0x30, 0x28, 0xFF), FontStyle.Bold);
            return root;
        }

        private static GameObject BuildPawn()
        {
            var root = new GameObject("Pawn");
            var view = root.AddComponent<PawnView>();
            view.shadow = WorldChild<SpriteRenderer>("Shadow", root.transform, Vector3.zero);
            var bodyRoot = new GameObject("BodyRoot").transform;
            bodyRoot.SetParent(root.transform, false);
            view.bodyRoot = bodyRoot;
            view.body = WorldArt("Body", bodyRoot, new Vector3(0, 0.32f, 0));
            view.label = WorldText("Label", bodyRoot, new Vector3(0, 0.32f, 0), "棋", 0.06f, Color.white, FontStyle.Bold);
            return root;
        }

        // ================= 场景 =================

        private static void BuildScenes(Prefabs p)
        {
            EnsureFolder(SceneDir);

            // Boot
            {
                var (scene, canvas) = NewUIScene();
                var view = Place(p.Boot, canvas);
                var ctrl = new GameObject("BootController").AddComponent<BootController>();
                ctrl.statusText = view.transform.Find("Status").GetComponent<Text>();
                SaveScene(scene, SceneNames.Boot);
            }

            // Lobby
            {
                var (scene, canvas) = NewUIScene();
                var ctrl = new GameObject("LobbyController").AddComponent<LobbyController>();
                ctrl.lobbyPanel = Place(p.Lobby, canvas).GetComponent<LobbyPanel>();
                ctrl.matchingPanel = Place(p.Matching, canvas).GetComponent<MatchingPanel>();
                ctrl.charSelectPanel = Place(p.CharSelect, canvas).GetComponent<CharSelectPanel>();
                ctrl.settingsPanel = Place(p.Settings, canvas).GetComponent<SettingsPanel>();
                Place(p.Banner, canvas);
                ctrl.toast = Place(p.Toast, canvas).GetComponent<ToastView>();
                ctrl.matchingPanel.gameObject.SetActive(false);
                ctrl.charSelectPanel.gameObject.SetActive(false);
                ctrl.settingsPanel.gameObject.SetActive(false);
                SaveScene(scene, SceneNames.Lobby);
            }

            // Game：棋盘（世界空间）+ HUD
            {
                var (scene, canvas) = NewUIScene();
                var cam = Object.FindObjectOfType<Camera>();
                cam.orthographicSize = 5.5f;
                cam.backgroundColor = new Color32(0x9C, 0xC9, 0xE8, 0xFF);
                var boardCamera = cam.gameObject.AddComponent<BoardCamera>();

                var boardGo = new GameObject("Board");
                var board = boardGo.AddComponent<BoardView>();
                board.background = WorldArt("Background", boardGo.transform, Vector3.zero);
                board.tilesRoot = new GameObject("Tiles").transform;
                board.tilesRoot.SetParent(boardGo.transform, false);
                board.pawnsRoot = new GameObject("Pawns").transform;
                board.pawnsRoot.SetParent(boardGo.transform, false);
                board.tilePrefab = p.Tile.GetComponent<TileView>();
                board.pawnPrefab = p.Pawn.GetComponent<PawnView>();

                var hud = Place(p.GameHud, canvas).GetComponent<GameHud>();
                hud.floatText.worldCamera = cam;
                Place(p.Banner, canvas);
                var toast = Place(p.Toast, canvas).GetComponent<ToastView>();

                var ctrl = new GameObject("GameController").AddComponent<GameController>();
                ctrl.board = board;
                ctrl.boardCamera = boardCamera;
                ctrl.hud = hud;
                ctrl.toast = toast;
                SaveScene(scene, SceneNames.Game);
            }

            EditorBuildSettings.scenes = new[] { SceneNames.Boot, SceneNames.Lobby, SceneNames.Game }
                .Select(n => new EditorBuildSettingsScene($"{SceneDir}/{n}.unity", true))
                .ToArray();
        }

        private static (Scene scene, Canvas canvas) NewUIScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
            cam.tag = "MainCamera";
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = UITheme.Background;
            cam.transform.position = new Vector3(0, 0, -10);
            F.CreateEventSystem();
            var canvas = F.CreateCanvas("Canvas");
            return (scene, canvas);
        }

        private static GameObject Place(GameObject prefab, Canvas canvas)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, canvas.transform);
            return go;
        }

        private static void SaveScene(Scene scene, string name)
        {
            EditorSceneManager.SaveScene(scene, $"{SceneDir}/{name}.unity");
        }

        // ================= 工程设置 =================

        private static void ConfigurePlayerSettings()
        {
            if (PlayerSettings.productName == "Client") PlayerSettings.productName = "掷骰大亨";
            if (PlayerSettings.companyName == "DefaultCompany") PlayerSettings.companyName = "DiceTycoon";
            // 局域网联调用 ws://（明文），Android 9+ 需要允许明文流量
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.runInBackground = true;
            // 横屏：只允许左右横屏自动旋转
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
