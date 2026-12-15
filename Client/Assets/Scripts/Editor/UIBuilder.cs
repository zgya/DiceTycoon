using System.IO;
using System.Linq;
using DiceTycoon.Client.AssetLoading;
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
        private const string SceneDir = "Assets/Scenes";
        private const string ResourcesDir = "Assets/Resources";

        [MenuItem("Tools/Build UI", priority = 0)]
        public static void BuildAll()
        {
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
            public GameObject Boot, Lobby, Settings, Matching, CharSelect, Toast, Banner, GameHud;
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
            Fill(F.CreateImage("Background", root, "ui_game_bg_01", UITheme.Background));
            At(F.CreateText("Title", root, "等待对局开始…", 56, UITheme.Highlight, TextAnchor.MiddleCenter, FontStyle.Bold), F.Top, 0, -40, 1600, 80);
            At(F.CreateText("Info", root, "", UITheme.FontNormal, UITheme.Text, TextAnchor.UpperLeft), F.Center, 0, 0, 1600, 700);
            var back = At(F.CreateButton("BackButton", root, "返回大厅", "ui_common_button_01", UITheme.Primary, UITheme.FontLarge), F.Bottom, 0, 60, 420, 120);
            back.gameObject.SetActive(false);
            return root.gameObject;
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

            // Game（占位，提示词⑧加入棋盘）
            {
                var (scene, canvas) = NewUIScene();
                var hud = Place(p.GameHud, canvas);
                var ctrl = new GameObject("GameController").AddComponent<GameController>();
                ctrl.titleText = hud.transform.Find("Title").GetComponent<Text>();
                ctrl.infoText = hud.transform.Find("Info").GetComponent<Text>();
                ctrl.backButton = hud.transform.Find("BackButton").GetComponent<Button>();
                Place(p.Banner, canvas);
                ctrl.toast = Place(p.Toast, canvas).GetComponent<ToastView>();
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
