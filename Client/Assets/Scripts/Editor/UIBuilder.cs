using System.Collections.Generic;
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
                Debug.Log("[Build UI] 完成：Prefab 在 " + PrefabDir + "，场景 Boot/Lobby/Game 在资源包里，Build Settings 只有 Launch");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        /// <summary>batchmode 入口：Unity -batchmode -quit -projectPath Client -executeMethod DiceTycoon.Client.Editor.UIBuilder.BuildAllBatch</summary>
        public static void BuildAllBatch()
        {
            BuildAll();
            AssetDatabase.SaveAssets();
        }

        [MenuItem("Tools/Rebuild Config Bundle", priority = 1)]
        public static void BuildConfigBundle()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogWarning("[Build UI] 运行中不能生成 ConfigBundle，请先停止 Play");
                return;
            }
            EnsureFolder(AssetPaths.GameDataDir);
            var path = ConfigBundle.AssetPath;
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
            RegisterFullScreen(root);
            var path = $"{PrefabDir}/{name}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        /// <summary>一个铺满全屏的根节点（不挂在 Canvas 下，存成 Prefab 后再放进场景）；运行时由 SafeAreaFitter 缩进安全区</summary>
        private static RectTransform Root(string name)
        {
            var rt = F.CreateRect(name, null);
            F.Stretch(rt);
            rt.gameObject.AddComponent<SafeAreaFitter>();
            return rt;
        }

        /// <summary>名字是这些的全屏拉伸节点视为背景 / 遮罩：不受安全区限制，铺满整屏</summary>
        private static readonly string[] FullScreenNames = { "Background", "Mask", "Dim" };

        /// <summary>给根节点上的 SafeAreaFitter 登记全屏背景（自身和所有父节点都是零边距的全屏拉伸）</summary>
        private static void RegisterFullScreen(GameObject root)
        {
            var fitter = root.GetComponent<SafeAreaFitter>();
            if (fitter == null) return;
            var list = new List<RectTransform>();
            foreach (var rt in root.GetComponentsInChildren<RectTransform>(true))
            {
                if (rt.gameObject == root || !FullScreenNames.Contains(rt.name)) continue;
                var ok = true;
                for (var t = rt; t != null && t.gameObject != root; t = t.parent as RectTransform)
                    if (!IsFullStretch(t))
                    {
                        ok = false;
                        break;
                    }
                if (ok) list.Add(rt);
            }
            fitter.fullScreen = list.ToArray();
        }

        private static bool IsFullStretch(RectTransform t) =>
            t.anchorMin == Vector2.zero && t.anchorMax == Vector2.one && t.offsetMin == Vector2.zero && t.offsetMax == Vector2.zero;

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
            item.sizeDelta = new Vector2(420, 360);
            var view = item.gameObject.AddComponent<MapItemView>();
            // 选中框：同一张面板图染成高亮色，比卡片大一圈，看起来是一道金边
            var frame = F.CreateImage("SelectedFrame", item, ArtNames.Panel, UITheme.Highlight);
            frame.pixelsPerUnitMultiplier = 2f;
            frame.fillCenter = false;   // 只画一圈边框，不要整块黄底
            frame.raycastTarget = false;
            Fill(frame, -12, -12, -12, -12);
            view.selectedFrame = frame.gameObject;
            view.button = F.CreateButton("Card", item, "", ArtNames.Panel, UITheme.Paper);
            // 面板图九宫格边框约 55px：缩小一半，卡片里留出放缩略图的空间
            view.button.image.pixelsPerUnitMultiplier = 2f;
            F.Stretch((RectTransform)view.button.transform);
            Object.DestroyImmediate(view.button.transform.Find("Label").gameObject);
            var card = view.button.transform;
            // 缩略图按配表 thumbArt 运行时设置；放在边框里面，保持 16:9
            var thumb = At(F.CreateImage("Thumb", card, null, UITheme.Disabled), F.Top, 0, -34, 352, 198);
            thumb.preserveAspect = true;
            view.thumb = thumb.gameObject.AddComponent<ArtImage>();
            view.nameText = At(Ink("Name", card, "地图", 40, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -240, 380, 50);
            view.descText = At(Ink("Desc", card, "", 22, TextAnchor.MiddleCenter, FontStyle.Normal, UITheme.InkDim), F.Top, 0, -290, 360, 40);
            return view;
        }

        private static GameObject BuildSettingsPanel()
        {
            var root = Root("SettingsPanel");
            var panel = root.gameObject.AddComponent<SettingsPanel>();
            Fill(F.CreateImage("Mask", root, null, UITheme.Mask, raycast: true));
            var dialog = At(F.CreateImage("Dialog", root, "ui_common_dialog_01", UITheme.Panel, raycast: true), F.Center, 0, 0, 1100, 840).transform;

            At(F.CreateText("Title", dialog, "设置", UITheme.FontLarge, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -30, 1000, 70);
            At(F.CreateText("ServerLabel", dialog, "服务器地址", UITheme.FontNormal, UITheme.Text, TextAnchor.MiddleLeft), F.TopLeft, 50, -130, 300, 80);
            panel.serverInput = At(F.CreateInput("ServerInput", dialog, "192.168.1.5"), F.TopLeft, 360, -130, 690, 80);
            panel.serverInput.contentType = InputField.ContentType.Standard;
            At(F.CreateText("NicknameLabel", dialog, "昵称", UITheme.FontNormal, UITheme.Text, TextAnchor.MiddleLeft), F.TopLeft, 50, -240, 300, 80);
            panel.nicknameInput = At(F.CreateInput("NicknameInput", dialog, "首次登录时使用，可不填"), F.TopLeft, 360, -240, 690, 80);
            panel.nicknameInput.characterLimit = 12;
            At(F.CreateText("BgmLabel", dialog, "音乐", UITheme.FontNormal, UITheme.Text, TextAnchor.MiddleLeft), F.TopLeft, 50, -350, 300, 80);
            panel.bgmSlider = At(F.CreateSlider("BgmSlider", dialog, UITheme.Primary), F.TopLeft, 360, -350, 690, 80);
            At(F.CreateText("SfxLabel", dialog, "音效", UITheme.FontNormal, UITheme.Text, TextAnchor.MiddleLeft), F.TopLeft, 50, -450, 300, 80);
            panel.sfxSlider = At(F.CreateSlider("SfxSlider", dialog, UITheme.Secondary), F.TopLeft, 360, -450, 690, 80);
            panel.hintText = At(F.CreateText("Hint", dialog, "", 26, UITheme.TextDim, TextAnchor.UpperLeft), F.TopLeft, 50, -555, 1000, 100);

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
            // 标题、“即将开始”是美术字图（ui_charselect_title_01 / ui_charselect_starting_01），比程序字体精致
            var title = At(F.CreateImage("Title", root, "ui_charselect_title_01", Color.clear), F.Top, 0, -6, 450, 160);
            title.preserveAspect = true;
            title.raycastTarget = false;
            // 倒计时：圆章底板 + 数字；选角结束后换成“即将开始”
            var badge = At(F.CreateImage("CountdownBadge", root, "ui_common_badge_01", Color.clear), F.TopRight, -48, -20, 150, 150);
            badge.preserveAspect = true;
            badge.raycastTarget = false;
            panel.countdownBadge = badge.gameObject;
            panel.countdownText = Ink("Countdown", badge.transform, "10", 72, TextAnchor.MiddleCenter, FontStyle.Bold);
            Fill(panel.countdownText, 0, 8, 0, 0);
            var starting = At(F.CreateImage("Starting", root, "ui_charselect_starting_01", Color.clear), F.TopRight, -30, -36, 340, 110);
            starting.preserveAspect = true;
            starting.raycastTarget = false;
            starting.gameObject.SetActive(false);
            panel.startingImage = starting.gameObject;
            // 提示垫在深棕色提示条上；AI 补位提示在提示条下面
            var hintBar = At(Plate("HintBar", root, "ui_common_toast_01", UITheme.PanelDark, 2f), F.Top, 0, -170, 820, 56);
            panel.hintText = F.CreateText("Hint", hintBar.transform, "请选择角色", 28, UITheme.Text);
            Fill(panel.hintText, 30, 0, 30, 0);
            panel.noticeText = At(F.CreateText("Notice", root, "", 26, UITheme.AiBadge, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -228, 1200, 34);

            var list = F.CreateRect("CharList", root);
            F.Place(list, F.Top, new Vector2(0, -266), new Vector2(1800, 560));
            F.AddGrid(list.gameObject, new Vector2(340, 500), new Vector2(30, 30), 5);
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
            // 自己选的角色：同一张面板图染成高亮色、只画边框，比卡片大一圈，看起来是一道金边（同大厅地图卡片）
            var frame = F.CreateImage("MineFrame", item, ArtNames.Panel, UITheme.Highlight);
            frame.pixelsPerUnitMultiplier = 2f;
            frame.fillCenter = false;
            frame.raycastTarget = false;
            frame.GetComponent<ArtImage>().TintArt = true;
            Fill(frame, -12, -12, -12, -12);
            frame.gameObject.SetActive(false);
            view.mineFrame = frame.gameObject;
            view.button = F.CreateButton("Card", item, "", ArtNames.Panel, UITheme.Paper);
            F.Stretch((RectTransform)view.button.transform);
            // 面板图九宫格边框约 55px：缩小一半，卡片里留出放立绘的空间
            view.button.image.pixelsPerUnitMultiplier = 2f;
            Object.DestroyImmediate(view.button.transform.Find("Label").gameObject);
            var card = view.button.transform;
            // 立绘按配表 portraitArt 运行时设置：放在边框里面，竖图按原比例铺满立绘框，多出的部分从底部裁掉（保留头部）
            var portraitFrame = F.CreateRect("PortraitFrame", card);
            F.Place(portraitFrame, F.Top, new Vector2(0, -30), new Vector2(290, 360));
            portraitFrame.gameObject.AddComponent<RectMask2D>();
            var portraitImage = F.CreateImage("Portrait", portraitFrame, null, UITheme.Disabled);
            var portraitRect = (RectTransform)portraitImage.transform;
            portraitRect.pivot = new Vector2(0.5f, 1f);
            var fitter = portraitImage.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fitter.aspectRatio = 316f / 380f;
            view.portrait = portraitImage.gameObject.AddComponent<ArtImage>();
            view.portrait.CoverParent = true;
            view.nameText = At(Ink("Name", card, "角色", UITheme.FontNormal, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -398, 290, 46);
            view.titleText = At(Ink("Title", card, "", 24, TextAnchor.MiddleCenter, FontStyle.Normal, UITheme.InkDim), F.Top, 0, -444, 290, 34);
            // 已被别人选：同一张面板图染成半透明深色盖在卡片上，形状和卡片一致（不是一整块方块）
            var mask = F.CreateImage("TakenMask", item, ArtNames.Panel, UITheme.Mask);
            mask.pixelsPerUnitMultiplier = 2f;
            mask.GetComponent<ArtImage>().TintArt = true;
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
            // 自己：同一张面板图染成高亮色、只画边框，看起来是一道金边（不是整块黄底）
            var frame = F.CreateImage("MeFrame", slot, ArtNames.Panel, UITheme.Highlight);
            frame.pixelsPerUnitMultiplier = 1.5f;
            frame.fillCenter = false;
            frame.raycastTarget = false;
            frame.GetComponent<ArtImage>().TintArt = true;
            Fill(frame, -10, -10, -10, -10);
            frame.gameObject.SetActive(false);
            view.meFrame = frame.gameObject;
            Fill(Plate("Background", slot, ArtNames.Panel, UITheme.Paper, 1.5f));
            view.avatar = At(F.CreateImage("Avatar", slot, null, UITheme.Disabled), F.Left, 20, 0, 140, 140).gameObject.AddComponent<ArtImage>();
            view.nameText = At(Ink("Name", slot, "玩家", UITheme.FontNormal, TextAnchor.MiddleLeft, FontStyle.Bold), F.Left, 180, 32, 360, 56);
            view.charText = At(Ink("Character", slot, "选择中…", 30, TextAnchor.MiddleLeft, FontStyle.Normal, UITheme.InkDim), F.Left, 180, -34, 360, 50);
            var badge = At(F.CreateImage("AiBadge", slot, ArtNames.Ai, UITheme.AiBadge), F.TopRight, -16, -16, 56, 56);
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

        // ================= 对局 HUD（提示词⑩） =================

        private static readonly Color Copper = new Color32(0xB5, 0x65, 0x1D, 0xFF);
        private static readonly Color PaperDark = new Color32(0xEA, 0xDF, 0xC8, 0xFF);

        /// <summary>按比例放置：在父节点里占 (minX,minY)–(maxX,maxY) 的区域</summary>
        private static T Box<T>(T c, float minX, float minY, float maxX, float maxY) where T : Component
        {
            var rt = (RectTransform)c.transform;
            rt.anchorMin = new Vector2(minX, minY);
            rt.anchorMax = new Vector2(maxX, maxY);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return c;
        }

        /// <summary>浅色面板上的文字</summary>
        private static Text Ink(string name, Transform parent, string text, int size, TextAnchor align = TextAnchor.MiddleCenter, FontStyle style = FontStyle.Normal, Color? color = null)
            => F.CreateText(name, parent, text, size, color ?? UITheme.Ink, align, style);

        /// <summary>棋盘上（无底板）的白字，带描边</summary>
        private static Text Light(string name, Transform parent, string text, int size, TextAnchor align = TextAnchor.MiddleCenter, FontStyle style = FontStyle.Bold)
            => F.Outlined(F.CreateText(name, parent, text, size, UITheme.Text, align, style));

        private static Button Btn(string name, Transform parent, string label, string art, Color color, int fontSize = UITheme.FontNormal)
        {
            var b = F.CreateButton(name, parent, label, art, color, fontSize);
            F.Outlined(b.transform.Find("Label").GetComponent<Text>(), 0.55f);
            return b;
        }

        /// <summary>九宫格底板：multiplier 越大边框越细（正式图的边框按 1920 宽的界面算偏粗）</summary>
        private static Image Plate(string name, Transform parent, string art, Color color, float multiplier = 1f, bool raycast = false)
        {
            var image = F.CreateImage(name, parent, art, color, raycast);
            image.pixelsPerUnitMultiplier = multiplier;
            return image;
        }

        /// <summary>倒计时条：底 + 填充（Filled 横向）</summary>
        private static Image ProgressBar(string name, Transform parent, Vector2 anchor, float x, float y, float w, float h)
        {
            var bg = At(F.CreateImage(name, parent, ArtNames.ProgressBg, new Color32(0xC8, 0xC8, 0xD0, 0xFF)), anchor, x, y, w, h);
            var fill = F.CreateImage("Fill", bg.transform, ArtNames.Progress, UITheme.Good);
            Fill(fill);
            return F.MakeFilled(fill, Image.FillMethod.Horizontal);
        }

        /// <summary>全屏半透明遮罩，点击触发按钮（关闭弹窗）</summary>
        private static Button MaskButton(Transform parent)
        {
            var mask = F.CreateImage("Mask", parent, null, UITheme.Mask, raycast: true);
            Fill(mask);
            var b = mask.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            return b;
        }

        private static Button CloseButton(Transform parent)
        {
            var b = At(Btn("CloseButton", parent, "", ArtNames.Close, UITheme.Danger), F.TopRight, -24, -24, 72, 72);
            b.transform.Find("Label").GetComponent<Text>().text = ""; // 关闭图标本身就是 ×
            return b;
        }

        private static GameObject BuildGameHud()
        {
            var root = Root("GameHud");
            var hud = root.gameObject.AddComponent<GameHud>();

            // ---------- 顶部：玩家栏、轮数、牌堆 ----------
            var cards = F.CreateRect("PlayerCards", root);
            F.Place(cards, F.Top, new Vector2(0, -10), new Vector2(1428, 165));
            F.AddHorizontal(cards.gameObject, 24);
            hud.playerCards = new PlayerCardView[3];
            for (var i = 0; i < 3; i++) hud.playerCards[i] = BuildPlayerCard(cards, i);

            hud.roundText = At(Light("Round", root, "", 26, TextAnchor.UpperLeft), F.TopLeft, 20, -16, 224, 70);
            hud.deckText = At(Light("Deck", root, "", 22, TextAnchor.UpperLeft, FontStyle.Normal), F.TopLeft, 20, -92, 224, 34);
            hud.overviewButton = At(Btn("OverviewButton", root, "全图", "ui_common_button_02", UITheme.Secondary, 30), F.TopRight, -20, -16, 150, 72);
            hud.speedText = At(Light("Speed", root, "", 22, TextAnchor.MiddleRight, FontStyle.Normal), F.TopRight, -20, -96, 220, 34);

            // ---------- 底部：状态行、骰子、手牌、操作 ----------
            var infoBar = At(Plate("InfoBar", root, "ui_common_toast_01", UITheme.PanelDark, 2f), F.Bottom, 86, 12, 820, 58);
            hud.infoText = F.CreateText("Info", infoBar.transform, "", 28, UITheme.Text);
            Fill(hud.infoText, 24, 4, 24, 4);
            hud.dice = BuildDice(root);
            hud.hand = BuildHandBar(root);
            hud.actions = BuildActionPanel(root);

            // ---------- 操作面板 ----------
            hud.buyPanel = BuildBuyPanel(root);
            hud.upgradePanel = BuildUpgradePanel(root);
            hud.targetBar = BuildTargetBar(root);
            hud.hostingBar = BuildHostingBar(root);

            // ---------- 表现层 ----------
            // 横幅放在屏幕上部、紧贴顶部玩家栏下方（玩家栏约占顶部 200）
            var banner = At(Plate("Banner", root, "ui_common_banner_01", UITheme.Paper), F.Center, 0, 235, 1000, 220);
            hud.banner = banner.gameObject.AddComponent<CanvasGroup>();
            hud.banner.blocksRaycasts = false;
            hud.bannerText = Ink("Text", banner.transform, "", 50, TextAnchor.MiddleCenter, FontStyle.Bold);
            // 彩带图的米色字底偏上（下面是两条折回的燕尾），九宫格上边 49、下边 116：
            // 220 高时字底大约在距顶 50–115 的位置，文字放在这一段的正中
            // Fill 参数顺序是 左、上、右、下：字框距顶 41、距底 113，中心约在距顶 74（字底中心 82，中文字形偏下，再上提 8）
            Fill(hud.bannerText, 150, 41, 150, 113);
            hud.bannerText.verticalOverflow = VerticalWrapMode.Overflow;

            hud.floatText = BuildFloatText(root);
            hud.coins = BuildCoinLayer(root);
            hud.cardReveal = BuildCardReveal(root);

            hud.backButton = At(Btn("BackButton", root, "返回大厅", "ui_common_button_01", UITheme.Primary, UITheme.FontNormal), F.BottomRight, -24, 350, 300, 96);
            hud.backButton.gameObject.SetActive(false);

            // ---------- 弹窗（越靠后越在上层） ----------
            hud.tileInfo = BuildTileInfo(root);
            hud.playerInfo = BuildPlayerInfo(root);
            hud.result = BuildResult(root);
            hud.dialog = BuildDialog(root);
            hud.reconnect = BuildReconnect(root);
            return root.gameObject;
        }

        private static PlayerCardView BuildPlayerCard(Transform parent, int seat)
        {
            // 底图 ui_game_playercard_01：左边有一个放头像的圆，九宫格 ×3 后高度 165 时圆不变形
            var card = F.CreateRect("Player" + seat, parent);
            card.sizeDelta = new Vector2(460, 165);
            var view = card.gameObject.AddComponent<PlayerCardView>();

            var select = F.CreateImage("SelectGlow", card, null, new Color32(0x7C, 0xF0, 0x9A, 0xC0));
            Fill(select, -12, -12, -12, -12);
            select.gameObject.SetActive(false);
            view.selectGlow = select.gameObject;
            var frame = F.CreateImage("TurnFrame", card, null, new Color32(0xFF, 0xE0, 0x66, 0xD0));
            Fill(frame, -7, -7, -7, -7);
            frame.gameObject.SetActive(false);
            view.turnFrame = frame.gameObject;

            var bg = Plate("Background", card, "ui_game_playercard_01", UITheme.Paper, 3f, raycast: true);
            Fill(bg);
            view.button = bg.gameObject.AddComponent<Button>();
            view.button.targetGraphic = bg;

            view.ring = F.MakeFilled(At(F.CreateImage("Ring", card, ArtNames.Ring, UITheme.Highlight), F.Left, -9, 0, 100, 100), Image.FillMethod.Radial360, 2, clockwise: false);
            view.ring.GetComponent<ArtImage>().TintArt = true;
            view.ring.gameObject.SetActive(false);
            view.avatar = At(F.CreateImage("Avatar", card, null, UITheme.Disabled), F.Left, 2, 0, 78, 78).gameObject.AddComponent<ArtImage>();
            view.colorBar = At(F.CreateImage("ColorBar", card, null, UITheme.Primary), F.Left, 92, 0, 7, 100);

            view.nameText = At(Ink("Name", card, "玩家", 25, TextAnchor.MiddleLeft, FontStyle.Bold), F.Left, 108, 38, 220, 34);
            view.cashText = At(Ink("Cash", card, "¥ 0", 31, TextAnchor.MiddleLeft, FontStyle.Bold, Copper), F.Left, 108, 4, 240, 38);
            view.assetsText = At(Ink("Assets", card, "", 20, TextAnchor.MiddleLeft, FontStyle.Normal, UITheme.InkDim), F.Left, 108, -28, 210, 28);
            view.handText = At(Ink("Hand", card, "", 20, TextAnchor.MiddleRight, FontStyle.Normal, UITheme.InkDim), F.Right, -22, -28, 110, 28);
            view.statusText = At(Ink("Status", card, "", 19, TextAnchor.MiddleRight, FontStyle.Normal, UITheme.InkDim), F.Right, -22, 4, 130, 30);

            view.aiBadge = At(F.CreateImage("AiBadge", card, ArtNames.Ai, UITheme.AiBadge), F.TopRight, -16, -16, 46, 46).gameObject;
            view.aiBadge.SetActive(false);
            view.hostedIcon = At(F.CreateImage("HostedIcon", card, ArtNames.Trustee, UITheme.Secondary), F.TopRight, -66, -16, 40, 40).gameObject;
            view.hostedIcon.SetActive(false);
            view.offlineIcon = At(F.CreateImage("OfflineIcon", card, ArtNames.Offline, UITheme.Danger), F.TopRight, -110, -16, 40, 40).gameObject;
            view.offlineIcon.SetActive(false);

            // Buff 图标挂在栏下方
            var buffs = F.CreateRect("Buffs", card);
            F.Place(buffs, F.BottomLeft, new Vector2(108, -40), new Vector2(200, 36));
            F.AddHorizontal(buffs.gameObject, 6, TextAnchor.MiddleLeft);
            view.buffIcons = new ArtImage[4];
            for (var i = 0; i < 4; i++)
            {
                var icon = F.CreateImage("Buff" + i, buffs, null, new Color32(0xB0, 0x7C, 0xE8, 0xFF));
                icon.rectTransform.sizeDelta = new Vector2(36, 36);
                view.buffIcons[i] = icon.gameObject.AddComponent<ArtImage>();
                icon.gameObject.SetActive(false);
            }

            var mask = F.CreateImage("BankruptMask", card, null, new Color32(0x30, 0x30, 0x30, 0xB0));
            Fill(mask);
            Fill(F.Outlined(F.CreateText("Label", mask.transform, "破产", 44, UITheme.Danger, TextAnchor.MiddleCenter, FontStyle.Bold)), 0, 0, 0, 40);
            view.rankText = F.Outlined(F.CreateText("Rank", mask.transform, "", 26, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold));
            Fill(view.rankText, 0, 90, 0, 6);
            mask.gameObject.SetActive(false);
            view.bankruptMask = mask.gameObject;
            return view;
        }

        private static HandBar BuildHandBar(Transform parent)
        {
            var root = F.CreateRect("Hand", parent);
            F.Place(root, F.BottomLeft, new Vector2(16, 12), new Vector2(600, 310));
            var bar = root.gameObject.AddComponent<HandBar>();
            bar.titleText = At(Light("Title", root, "手牌 0/3", 24, TextAnchor.MiddleLeft), F.TopLeft, 4, 0, 300, 34);
            bar.emptyText = At(Light("Empty", root, "暂无手牌", 24, TextAnchor.MiddleLeft, FontStyle.Normal), F.BottomLeft, 4, 110, 400, 40);
            var row = F.CreateRect("Slots", root);
            F.Place(row, F.BottomLeft, Vector2.zero, new Vector2(600, 258));
            F.AddHorizontal(row.gameObject, 12, TextAnchor.LowerLeft);
            bar.slots = new CardSlotView[3];
            for (var i = 0; i < 3; i++)
            {
                var slotRt = F.CreateRect("Slot" + i, row);
                slotRt.sizeDelta = new Vector2(184, 258);
                var slot = slotRt.gameObject.AddComponent<CardSlotView>();
                var glow = F.CreateImage("UsableGlow", slotRt, null, new Color32(0x7C, 0xF0, 0x9A, 0xE0));
                Fill(glow, -6, -22, -6, 10);
                slot.usableGlow = glow.gameObject;
                var hit = F.CreateImage("Hit", slotRt, null, new Color(1, 1, 1, 0), raycast: true);
                Fill(hit);
                slot.button = hit.gameObject.AddComponent<Button>();
                slot.button.targetGraphic = hit;
                slot.face = BuildCardFace(slotRt, small: true);
                slot.tagText = At(Light("Tag", slotRt, "", 20, TextAnchor.MiddleCenter), F.Top, 0, 30, 184, 28);
                slotRt.gameObject.SetActive(false);
                bar.slots[i] = slot;
            }
            return bar;
        }

        /// <summary>卡面：铺满父节点，按卡框比例摆放插图、名字、效果（卡框 ~2:3）</summary>
        private static CardFaceView BuildCardFace(Transform parent, bool small)
        {
            var root = F.CreateRect("Face", parent);
            F.Stretch(root);
            var view = root.gameObject.AddComponent<CardFaceView>();
            var front = F.CreateRect("Front", root);
            F.Stretch(front);
            view.front = front.gameObject;
            view.frame = Fill(F.CreateImage("Frame", front, "card_chance_frame_01", new Color32(0xF5, 0xC3, 0x42, 0xFF))).GetComponent<ArtImage>();
            view.art = Box(F.CreateImage("Art", front, null, PaperDark), 0.11f, 0.41f, 0.89f, 0.9f).gameObject.AddComponent<ArtImage>();
            view.nameText = Box(Ink("Name", front, "卡牌", small ? 20 : 34, TextAnchor.MiddleCenter, FontStyle.Bold), 0.08f, 0.29f, 0.92f, 0.39f);
            if (small)
            {
                view.effectText = Box(Ink("Effect", front, "", 15), 0.1f, 0.04f, 0.9f, 0.26f);
            }
            else
            {
                view.effectText = Box(Ink("Effect", front, "", 26, TextAnchor.MiddleCenter, FontStyle.Bold, Copper), 0.1f, 0.13f, 0.9f, 0.27f);
                view.flavorText = Box(Ink("Flavor", front, "", 19, TextAnchor.MiddleCenter, FontStyle.Italic, UITheme.InkDim), 0.1f, 0.035f, 0.9f, 0.13f);
            }
            // CreateImage 有资源名时已经挂了 ArtImage
            view.back = Fill(F.CreateImage("Back", root, "card_chance_back_01", new Color32(0x8E, 0x6C, 0xD9, 0xFF))).GetComponent<ArtImage>();
            view.backText = Light("BackText", view.back.transform, "机会", small ? 26 : 48);
            Fill(view.backText);
            view.back.gameObject.SetActive(false);
            return view;
        }

        private static ActionPanel BuildActionPanel(Transform parent)
        {
            var root = F.CreateRect("Actions", parent);
            F.Place(root, F.BottomRight, new Vector2(-20, 14), new Vector2(440, 320));
            var panel = root.gameObject.AddComponent<ActionPanel>();

            // 掷骰：骰子图做按钮，外圈是倒计时
            panel.rollRing = F.MakeFilled(At(F.CreateImage("RollRing", root, ArtNames.Ring, UITheme.Highlight), F.BottomRight, -8, 8, 250, 250), Image.FillMethod.Radial360, 2);
            panel.rollRing.GetComponent<ArtImage>().TintArt = true;
            panel.rollButton = At(Btn("RollButton", root, "掷骰", "ui_game_dice_01", new Color32(0xFF, 0xFC, 0xF5, 0xFF), 46), F.BottomRight, -48, 48, 170, 170);
            var rollLabel = panel.rollButton.transform.Find("Label").GetComponent<Text>();
            rollLabel.color = UITheme.Ink;
            Object.DestroyImmediate(rollLabel.GetComponent<Outline>());
            panel.rollCountdown = At(Light("Countdown", root, "", 30), F.BottomRight, -8, 262, 250, 40);

            // 技能
            var skillRoot = F.CreateRect("Skill", root);
            F.Place(skillRoot, F.BottomRight, new Vector2(-280, 40), new Vector2(150, 190));
            var icon = At(F.CreateImage("Icon", skillRoot, null, UITheme.AiBadge, raycast: true), F.Top, 0, 0, 150, 150);
            panel.skillIcon = icon.gameObject.AddComponent<ArtImage>();
            panel.skillButton = icon.gameObject.AddComponent<Button>();
            panel.skillButton.targetGraphic = icon;
            panel.skillName = At(Light("Name", skillRoot, "技能", 24), F.Bottom, 0, 0, 200, 34);
            var used = F.CreateImage("UsedMask", icon.transform, null, new Color32(0x20, 0x20, 0x20, 0xB0));
            Fill(used);
            Fill(Light("Label", used.transform, "已使用", 30));
            used.gameObject.SetActive(false);
            panel.skillUsedMask = used.gameObject;
            return panel;
        }

        private static BuyPanel BuildBuyPanel(Transform parent)
        {
            var root = At(Plate("BuyPanel", parent, ArtNames.Panel, UITheme.Paper, 1.5f, raycast: true), F.Right, -24, 90, 560, 600).transform;
            var panel = root.gameObject.AddComponent<BuyPanel>();
            panel.tileArt = At(F.CreateImage("TileArt", root, null, PaperDark), F.TopLeft, 34, -30, 112, 82).gameObject.AddComponent<ArtImage>();
            panel.titleText = At(Ink("Title", root, "地产", 38, TextAnchor.MiddleLeft, FontStyle.Bold), F.TopLeft, 160, -28, 360, 48);
            panel.groupChip = At(F.CreateImage("GroupChip", root, null, UITheme.Disabled), F.TopLeft, 162, -84, 24, 24);
            panel.groupText = At(Ink("Group", root, "", 24, TextAnchor.MiddleLeft, FontStyle.Normal, UITheme.InkDim), F.TopLeft, 194, -80, 320, 32);
            panel.priceText = At(Ink("Price", root, "¥ 0", 46, TextAnchor.MiddleCenter, FontStyle.Bold, Copper), F.Top, 0, -124, 480, 54);
            panel.priceNoteText = At(Ink("PriceNote", root, "", 22, TextAnchor.MiddleCenter, FontStyle.Normal, UITheme.Good), F.Top, 0, -176, 480, 28);
            At(Ink("RentTitle", root, "租金表", 22, TextAnchor.MiddleLeft, FontStyle.Bold, UITheme.InkDim), F.TopLeft, 70, -208, 200, 28);
            panel.rentLabels = new Text[5];
            panel.rentValues = new Text[5];
            for (var i = 0; i < 5; i++)
            {
                var y = -240 - i * 30;
                panel.rentLabels[i] = At(Ink("RentLabel" + i, root, "", 24, TextAnchor.MiddleLeft), F.TopLeft, 70, y, 240, 30);
                panel.rentValues[i] = At(Ink("RentValue" + i, root, "", 24, TextAnchor.MiddleRight, FontStyle.Bold), F.TopRight, -70, y, 200, 30);
            }
            panel.cashHintText = At(Ink("CashHint", root, "", 22, TextAnchor.MiddleCenter, FontStyle.Normal, UITheme.InkDim), F.Bottom, 0, 172, 480, 30);
            panel.countdownFill = ProgressBar("Countdown", root, F.Bottom, 0, 136, 480, 26);
            panel.countdownText = At(Ink("CountdownText", panel.countdownFill.transform.parent, "", 20, TextAnchor.MiddleCenter, FontStyle.Bold), F.Center, 0, 0, 200, 26);
            panel.skipButton = At(Btn("SkipButton", root, "放弃", "ui_common_button_03", UITheme.Danger), F.Bottom, -120, 34, 210, 88);
            panel.buyButton = At(Btn("BuyButton", root, "购买", "ui_common_button_01", UITheme.Good, UITheme.FontLarge), F.Bottom, 120, 34, 230, 88);
            root.gameObject.SetActive(false);
            return panel;
        }

        private static UpgradePanel BuildUpgradePanel(Transform parent)
        {
            var root = At(Plate("UpgradePanel", parent, ArtNames.Panel, UITheme.Paper, 1.5f, raycast: true), F.Right, -24, 90, 560, 600).transform;
            var panel = root.gameObject.AddComponent<UpgradePanel>();
            panel.titleText = At(Ink("Title", root, "升级地产", 32, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -30, 480, 44);
            var list = F.CreateRect("List", root);
            F.Place(list, F.Top, new Vector2(0, -84), new Vector2(500, 330));
            F.AddVertical(list.gameObject, 8);
            panel.listRoot = list;
            panel.emptyText = At(Ink("Empty", root, "没有可以升级的地产", 26, TextAnchor.MiddleCenter, FontStyle.Normal, UITheme.InkDim), F.Center, 0, 60, 460, 40);

            var item = F.CreateRect("ItemTemplate", list);
            item.sizeDelta = new Vector2(500, 76);
            var view = item.gameObject.AddComponent<UpgradeItemView>();
            Fill(F.CreateImage("Background", item, null, PaperDark));
            view.groupChip = At(F.CreateImage("GroupChip", item, null, UITheme.Disabled), F.Left, 10, 0, 12, 56);
            view.nameText = At(Ink("Name", item, "地产", 25, TextAnchor.MiddleLeft, FontStyle.Bold), F.Left, 32, 15, 200, 32);
            view.levelText = At(Ink("Level", item, "", 20, TextAnchor.MiddleLeft, FontStyle.Normal, UITheme.InkDim), F.Left, 32, -18, 200, 26);
            view.costText = At(Ink("Cost", item, "", 24, TextAnchor.MiddleRight, FontStyle.Bold, Copper), F.Right, -146, 15, 130, 32);
            view.rentText = At(Ink("Rent", item, "", 18, TextAnchor.MiddleRight, FontStyle.Normal, UITheme.InkDim), F.Right, -146, -18, 190, 26);
            view.button = At(Btn("UpgradeButton", item, "升级", "ui_common_button_01", UITheme.Good, 28), F.Right, -8, 0, 126, 62);
            panel.itemTemplate = view;

            panel.countdownFill = ProgressBar("Countdown", root, F.Bottom, 0, 136, 480, 26);
            panel.countdownText = At(Ink("CountdownText", panel.countdownFill.transform.parent, "", 20, TextAnchor.MiddleCenter, FontStyle.Bold), F.Center, 0, 0, 200, 26);
            panel.endTurnButton = At(Btn("EndTurnButton", root, "结束回合", "ui_common_button_02", UITheme.Secondary, UITheme.FontLarge), F.Bottom, 0, 34, 300, 88);
            root.gameObject.SetActive(false);
            return panel;
        }

        private static TargetSelectBar BuildTargetBar(Transform parent)
        {
            var root = At(Plate("TargetBar", parent, ArtNames.Panel, UITheme.Paper, 2f, raycast: true), F.Top, 0, -190, 1300, 250).transform;
            var bar = root.gameObject.AddComponent<TargetSelectBar>();
            bar.titleText = At(Ink("Title", root, "选择目标", 30, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -22, 1000, 40);
            bar.hintText = At(Ink("Hint", root, "", 22, TextAnchor.MiddleCenter, FontStyle.Normal, UITheme.InkDim), F.Top, 0, -62, 1000, 30);
            var options = F.CreateRect("Options", root);
            F.Place(options, F.Top, new Vector2(0, -100), new Vector2(1240, 130));
            var grid = F.AddGrid(options.gameObject, new Vector2(196, 58), new Vector2(10, 10), 6);
            grid.childAlignment = TextAnchor.UpperCenter;
            bar.optionsRoot = options;
            bar.optionTemplate = Btn("OptionTemplate", options, "目标", "ui_common_button_02", UITheme.Secondary, 24);
            bar.cancelButton = At(Btn("CancelButton", root, "取消", "ui_common_button_03", UITheme.Danger, 28), F.TopRight, -24, -20, 140, 64);
            root.gameObject.SetActive(false);
            return bar;
        }

        private static HostingBar BuildHostingBar(Transform parent)
        {
            var holder = F.CreateRect("HostingBar", parent);
            F.Stretch(holder);
            var bar = holder.gameObject.AddComponent<HostingBar>();
            bar.button = At(Btn("Button", holder, "", "ui_common_button_02", UITheme.Secondary, 28), F.Top, 0, -190, 900, 70);
            bar.text = bar.button.transform.Find("Label").GetComponent<Text>();
            bar.root = bar.button.gameObject;
            bar.root.SetActive(false);
            return bar;
        }

        private static FloatTextLayer BuildFloatText(Transform parent)
        {
            var floatRoot = F.CreateRect("FloatText", parent);
            F.Stretch(floatRoot);
            var layer = floatRoot.gameObject.AddComponent<FloatTextLayer>();
            var tpl = F.CreateText("Template", floatRoot, "+1000", 38, UITheme.Highlight, TextAnchor.MiddleCenter, FontStyle.Bold);
            F.Place(tpl.rectTransform, F.Center, Vector2.zero, new Vector2(700, 56));
            var outline = tpl.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.85f);
            outline.effectDistance = new Vector2(2, -2);
            var icon = At(F.CreateImage("Icon", tpl.transform, null, new Color(1, 1, 1, 0)), F.Top, 0, 58, 60, 60);
            layer.templateIcon = icon.gameObject.AddComponent<ArtImage>();
            icon.gameObject.SetActive(false);
            layer.template = tpl;
            return layer;
        }

        private static CoinFlyLayer BuildCoinLayer(Transform parent)
        {
            var rt = F.CreateRect("Coins", parent);
            F.Stretch(rt);
            var layer = rt.gameObject.AddComponent<CoinFlyLayer>();
            layer.coinTemplate = At(F.CreateImage("Coin", rt, ArtNames.Coin, UITheme.Highlight), F.Center, 0, 0, 56, 56);
            return layer;
        }

        private static CardRevealView BuildCardReveal(Transform parent)
        {
            var root = F.CreateRect("CardReveal", parent);
            F.Stretch(root);
            var view = root.gameObject.AddComponent<CardRevealView>();
            view.group = root.gameObject.AddComponent<CanvasGroup>();
            view.group.alpha = 0;
            view.group.blocksRaycasts = false;
            Fill(F.CreateImage("Dim", root, null, new Color(0, 0, 0, 0.45f), raycast: true));
            view.cardRoot = F.CreateRect("Card", root);
            F.Place(view.cardRoot, F.Center, new Vector2(0, 30), new Vector2(380, 570));
            view.cardRoot.pivot = new Vector2(0.5f, 0.5f);
            view.face = BuildCardFace(view.cardRoot, small: false);
            view.captionText = At(Light("Caption", root, "", 38), F.Center, 0, 356, 1400, 56);
            view.hintText = At(Light("Hint", root, "", 26, TextAnchor.MiddleCenter, FontStyle.Normal), F.Center, 0, -280, 1000, 36);
            var buttons = F.CreateRect("Buttons", root);
            F.Place(buttons, F.Center, new Vector2(0, -352), new Vector2(600, 96));
            view.buttons = buttons.gameObject;
            view.useButton = At(Btn("UseButton", buttons, "使用", "ui_common_button_01", UITheme.Good, UITheme.FontLarge), F.Center, -150, 0, 250, 90);
            view.useLabel = view.useButton.transform.Find("Label").GetComponent<Text>();
            view.closeButton = At(Btn("CloseButton", buttons, "关闭", "ui_common_button_02", UITheme.Secondary, UITheme.FontLarge), F.Center, 150, 0, 250, 90);
            buttons.gameObject.SetActive(false);
            return view;
        }

        private static TileInfoPopup BuildTileInfo(Transform parent)
        {
            var root = F.CreateRect("TileInfo", parent);
            F.Stretch(root);
            var popup = root.gameObject.AddComponent<TileInfoPopup>();
            popup.maskButton = MaskButton(root);
            var d = At(Plate("Dialog", root, ArtNames.Dialog, UITheme.Paper, 2f, raycast: true), F.Center, 0, 0, 1000, 760).transform;
            popup.closeButton = CloseButton(d);
            popup.tileArt = At(F.CreateImage("TileArt", d, null, PaperDark), F.TopLeft, 60, -70, 200, 147).gameObject.AddComponent<ArtImage>();
            popup.titleText = At(Ink("Title", d, "", 42, TextAnchor.MiddleLeft, FontStyle.Bold), F.TopLeft, 290, -76, 600, 56);
            popup.groupChip = At(F.CreateImage("GroupChip", d, null, UITheme.Disabled), F.TopLeft, 292, -146, 26, 26);
            popup.typeText = At(Ink("Type", d, "", 26, TextAnchor.MiddleLeft, FontStyle.Normal, UITheme.InkDim), F.TopLeft, 330, -140, 560, 38);
            popup.ownerText = At(Ink("Owner", d, "", 26, TextAnchor.MiddleLeft), F.TopLeft, 290, -184, 640, 38);
            popup.priceText = At(Ink("Price", d, "", 26, TextAnchor.MiddleLeft, FontStyle.Bold), F.TopLeft, 60, -244, 880, 38);
            popup.rentLabels = new Text[5];
            popup.rentValues = new Text[5];
            for (var i = 0; i < 5; i++)
            {
                var y = -292 - i * 38;
                popup.rentLabels[i] = At(Ink("RentLabel" + i, d, "", 26, TextAnchor.MiddleLeft), F.TopLeft, 100, y, 300, 36);
                popup.rentValues[i] = At(Ink("RentValue" + i, d, "", 26, TextAnchor.MiddleRight, FontStyle.Bold), F.TopLeft, 400, y, 220, 36);
            }
            popup.currentRentText = At(Ink("CurrentRent", d, "", 24, TextAnchor.MiddleLeft, FontStyle.Bold, Copper), F.TopLeft, 60, -490, 880, 36);
            popup.buffText = At(Ink("Buffs", d, "", 22, TextAnchor.UpperLeft, FontStyle.Normal, UITheme.AiBadge), F.TopLeft, 60, -532, 880, 60);
            popup.descText = At(Ink("Desc", d, "", 22, TextAnchor.UpperLeft, FontStyle.Italic, UITheme.InkDim), F.TopLeft, 60, -600, 880, 56);
            root.gameObject.SetActive(false);
            return popup;
        }

        private static PlayerInfoPopup BuildPlayerInfo(Transform parent)
        {
            var root = F.CreateRect("PlayerInfo", parent);
            F.Stretch(root);
            var popup = root.gameObject.AddComponent<PlayerInfoPopup>();
            popup.maskButton = MaskButton(root);
            var d = At(Plate("Dialog", root, ArtNames.Dialog, UITheme.Paper, 2f, raycast: true), F.Center, 0, 0, 1160, 780).transform;
            popup.closeButton = CloseButton(d);
            popup.portrait = At(F.CreateImage("Portrait", d, null, PaperDark), F.TopLeft, 50, -60, 270, 405).gameObject.AddComponent<ArtImage>();
            popup.colorBar = At(F.CreateImage("ColorBar", d, null, UITheme.Primary), F.TopLeft, 344, -70, 10, 96);
            popup.nameText = At(Ink("Name", d, "", 38, TextAnchor.MiddleLeft, FontStyle.Bold), F.TopLeft, 370, -64, 700, 50);
            popup.characterText = At(Ink("Character", d, "", 26, TextAnchor.MiddleLeft, FontStyle.Normal, UITheme.InkDim), F.TopLeft, 370, -118, 700, 36);
            popup.moneyText = At(Ink("Money", d, "", 28, TextAnchor.MiddleLeft, FontStyle.Bold, Copper), F.TopLeft, 344, -170, 740, 40);
            popup.skillsText = At(Ink("Skills", d, "", 22, TextAnchor.UpperLeft), F.TopLeft, 344, -222, 760, 150);
            popup.propertiesText = At(Ink("Properties", d, "", 22, TextAnchor.UpperLeft), F.TopLeft, 344, -380, 760, 200);
            popup.handText = At(Ink("Hand", d, "", 22, TextAnchor.UpperLeft), F.TopLeft, 50, -480, 280, 100);
            popup.statusText = At(Ink("Status", d, "", 22, TextAnchor.UpperLeft, FontStyle.Normal, UITheme.InkDim), F.TopLeft, 50, -596, 1040, 70);
            root.gameObject.SetActive(false);
            return popup;
        }

        private static ResultPanel BuildResult(Transform parent)
        {
            var root = F.CreateRect("Result", parent);
            F.Stretch(root);
            var panel = root.gameObject.AddComponent<ResultPanel>();
            var groupRt = F.CreateRect("Group", root);
            F.Stretch(groupRt);
            panel.group = groupRt.gameObject.AddComponent<CanvasGroup>();
            Fill(F.CreateImage("Background", groupRt, ArtNames.ResultBg, UITheme.Background, raycast: true));
            var card = At(Plate("Card", groupRt, ArtNames.Panel, UITheme.Paper, 1.2f), F.Center, 0, -20, 1500, 900).transform;
            panel.card = (RectTransform)card;
            panel.titleText = At(Ink("Title", card, "对局结束", 64, TextAnchor.MiddleCenter, FontStyle.Bold, Copper), F.Top, 0, -40, 1200, 80);
            panel.subtitleText = At(Ink("Subtitle", card, "", 28, TextAnchor.MiddleCenter, FontStyle.Normal, UITheme.InkDim), F.Top, 0, -122, 1200, 40);
            panel.rows = new ResultRowView[3];
            for (var i = 0; i < 3; i++)
            {
                var row = F.CreateRect("Row" + i, card);
                F.Place(row, F.Top, new Vector2(0, -176 - i * 172), new Vector2(1380, 158));
                var view = row.gameObject.AddComponent<ResultRowView>();
                var me = F.CreateImage("MeFrame", row, null, new Color32(0xFF, 0xE0, 0x66, 0xFF));
                Fill(me, -5, -5, -5, -5);
                view.meFrame = me.gameObject;
                Fill(F.CreateImage("Background", row, null, PaperDark));
                view.medal = At(F.CreateImage("Medal", row, null, UITheme.Highlight), F.Left, 20, 0, 96, 96).gameObject.AddComponent<ArtImage>();
                view.rankText = At(Ink("Rank", row, "1", 40, TextAnchor.MiddleCenter, FontStyle.Bold), F.Left, 20, 0, 96, 96);
                view.avatar = At(F.CreateImage("Avatar", row, null, UITheme.Disabled), F.Left, 132, 0, 122, 122).gameObject.AddComponent<ArtImage>();
                view.colorBar = At(F.CreateImage("ColorBar", row, null, UITheme.Primary), F.Left, 268, 0, 8, 110);
                view.nameText = At(Ink("Name", row, "", 32, TextAnchor.MiddleLeft, FontStyle.Bold), F.Left, 292, 40, 560, 44);
                view.assetsText = At(Ink("Assets", row, "", 30, TextAnchor.MiddleLeft, FontStyle.Bold, Copper), F.Left, 292, 0, 330, 38);
                view.cashText = At(Ink("Cash", row, "", 24, TextAnchor.MiddleLeft), F.Left, 640, 0, 260, 38);
                view.noteText = At(Ink("Note", row, "", 24, TextAnchor.MiddleLeft, FontStyle.Bold, UITheme.Danger), F.Left, 920, 0, 300, 38);
                view.statsText = At(Ink("Stats", row, "", 20, TextAnchor.MiddleLeft, FontStyle.Normal, UITheme.InkDim), F.Left, 292, -44, 1070, 30);
            }
            panel.noteText = At(Ink("Note", card, "", 22, TextAnchor.MiddleCenter, FontStyle.Normal, UITheme.InkDim), F.Bottom, 0, 150, 1200, 30);
            panel.viewBoardButton = At(Btn("ViewBoardButton", card, "看棋盘", "ui_common_button_02", UITheme.Secondary), F.Bottom, -440, 44, 260, 92);
            panel.replayButton = At(Btn("ReplayButton", card, "再来一局", "ui_common_button_01", UITheme.Good, UITheme.FontLarge), F.Bottom, 0, 44, 320, 100);
            panel.lobbyButton = At(Btn("LobbyButton", card, "返回大厅", "ui_common_button_02", UITheme.Secondary), F.Bottom, 440, 44, 260, 92);
            panel.reopenButton = At(Btn("ReopenButton", root, "查看结算", "ui_common_button_01", UITheme.Good), F.Bottom, 0, 110, 300, 92);
            panel.reopenButton.gameObject.SetActive(false);
            root.gameObject.SetActive(false);
            return panel;
        }

        private static MessageDialog BuildDialog(Transform parent)
        {
            var root = F.CreateRect("MessageDialog", parent);
            F.Stretch(root);
            var dialog = root.gameObject.AddComponent<MessageDialog>();
            Fill(F.CreateImage("Mask", root, null, UITheme.Mask, raycast: true));
            var d = At(Plate("Dialog", root, ArtNames.Dialog, UITheme.Paper, 2f, raycast: true), F.Center, 0, 0, 900, 520).transform;
            dialog.titleText = At(Ink("Title", d, "提示", 40, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -58, 800, 56);
            dialog.messageText = At(Ink("Message", d, "", 30), F.Center, 0, 20, 760, 200);
            dialog.okButton = At(Btn("OkButton", d, "确定", "ui_common_button_01", UITheme.Good), F.Bottom, 140, 56, 260, 90);
            dialog.okLabel = dialog.okButton.transform.Find("Label").GetComponent<Text>();
            dialog.secondButton = At(Btn("SecondButton", d, "取消", "ui_common_button_02", UITheme.Secondary), F.Bottom, -140, 56, 260, 90);
            dialog.secondLabel = dialog.secondButton.transform.Find("Label").GetComponent<Text>();
            root.gameObject.SetActive(false);
            return dialog;
        }

        private static ReconnectOverlay BuildReconnect(Transform parent)
        {
            var holder = F.CreateRect("Reconnect", parent);
            F.Stretch(holder);
            var view = holder.gameObject.AddComponent<ReconnectOverlay>();
            var mask = F.CreateImage("Overlay", holder, null, new Color(0, 0, 0, 0.7f), raycast: true);
            Fill(mask);
            view.root = mask.gameObject;
            var spinner = F.MakeFilled(At(F.CreateImage("Spinner", mask.transform, ArtNames.Ring, UITheme.Highlight), F.Center, 0, 50, 130, 130), Image.FillMethod.Radial360, 2);
            spinner.fillAmount = 0.75f;
            view.spinner = spinner.rectTransform;
            view.spinner.pivot = new Vector2(0.5f, 0.5f);
            view.text = At(Light("Text", mask.transform, "网络中断，正在重连…", 36), F.Center, 0, -70, 1200, 60);
            mask.gameObject.SetActive(false);
            return view;
        }

        private static DiceView BuildDice(Transform parent)
        {
            var root = F.CreateRect("Dice", parent);
            F.Place(root, F.Bottom, new Vector2(86, 84), new Vector2(560, 190));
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
            // 名字底衬（色组色），运行时按字数定尺寸并对齐到名字下方
            view.groupBand = WorldArt("GroupBand", root.transform, new Vector3(0, -0.26f, 0));
            // 旗杆和旗面是同尺寸、对齐的两张图（旗面按座位染色）
            view.ownerPole = WorldArt("OwnerPole", root.transform, new Vector3(0.5f, -0.02f, 0));
            view.ownerMark = WorldArt("OwnerMark", root.transform, new Vector3(0.5f, -0.02f, 0));
            view.building = WorldArt("Building", root.transform, new Vector3(-0.42f, -0.1f, 0));
            view.buffMark = WorldArt("BuffMark", root.transform, new Vector3(0, 0.12f, 0));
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
            // 待机呼吸、开心 / 沮丧等小动作
            root.AddComponent<PawnAnimator>();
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

            // 这三个场景都在热更新资源包里；Build Settings 只放 Launch 场景（HotUpdateBuilder）
            HotUpdateBuilder.Setup();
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
