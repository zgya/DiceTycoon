using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DiceTycoon.Launcher
{
    /// <summary>
    /// 启动器界面：全部用代码创建（不依赖任何资源包里的东西，热更新失败时也能显示）。
    /// 进度条 + 状态文字；出错时弹出面板：服务器地址输入框、“重试”和“离线进入”。
    /// </summary>
    public sealed class LauncherView
    {
        private static readonly Color Background = new Color32(0x1E, 0x23, 0x30, 0xFF);
        private static readonly Color Accent = new Color32(0xF2, 0xB8, 0x3C, 0xFF);

        private readonly Text _status;
        private readonly Image _barFill;
        private readonly GameObject _errorPanel;
        private readonly Text _errorText;
        private readonly InputField _serverInput;
        private readonly GameObject _offlineButton;
        private readonly GameObject _retryButton;

        public event Action<string> RetryClicked;
        public event Action OfflineClicked;

        public LauncherView(Transform parent)
        {
            var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var canvasGo = new GameObject("LauncherCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(parent, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            if (UnityEngine.Object.FindObjectOfType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                es.transform.SetParent(parent, false);
            }

            var root = canvasGo.transform;
            Stretch(NewImage("Background", root, Background).rectTransform);

            var title = NewText("Title", root, font, "掷骰大亨", 96, Accent);
            Place(title.rectTransform, new Vector2(0, 160), new Vector2(1200, 140));

            // 进度条
            var bar = NewImage("Bar", root, new Color(1, 1, 1, 0.15f));
            Place(bar.rectTransform, new Vector2(0, -180), new Vector2(1000, 24));
            _barFill = NewImage("Fill", bar.transform, Accent);
            var fillRt = _barFill.rectTransform;
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = new Vector2(0, 1);
            fillRt.pivot = new Vector2(0, 0.5f);
            fillRt.offsetMin = fillRt.offsetMax = Vector2.zero;

            _status = NewText("Status", root, font, "", 36, Color.white);
            Place(_status.rectTransform, new Vector2(0, -240), new Vector2(1600, 60));

            // 错误面板
            var mask = NewImage("Mask", root, new Color(0, 0, 0, 0.6f));
            Stretch(mask.rectTransform);
            _errorPanel = mask.gameObject;
            var panel = NewImage("Panel", mask.transform, Background);
            Place(panel.rectTransform, Vector2.zero, new Vector2(1200, 640));

            _errorText = NewText("Message", panel.transform, font, "", 34, Color.white);
            Place(_errorText.rectTransform, new Vector2(0, 150), new Vector2(1080, 280));

            var label = NewText("Label", panel.transform, font, "服务器地址", 30, new Color(1, 1, 1, 0.7f));
            label.alignment = TextAnchor.MiddleLeft;
            Place(label.rectTransform, new Vector2(-330, -30), new Vector2(400, 50));
            _serverInput = NewInput(panel.transform, font);
            Place(((RectTransform)_serverInput.transform), new Vector2(0, -90), new Vector2(1060, 72));

            _retryButton = NewButton("Retry", panel.transform, font, "重试", Accent, () => RetryClicked?.Invoke(_serverInput.text)).gameObject;
            Place((RectTransform)_retryButton.transform, new Vector2(220, -230), new Vector2(360, 96));
            _offlineButton = NewButton("Offline", panel.transform, font, "离线进入", new Color(1, 1, 1, 0.25f), () => OfflineClicked?.Invoke()).gameObject;
            Place((RectTransform)_offlineButton.transform, new Vector2(-220, -230), new Vector2(360, 96));

            _errorPanel.SetActive(false);
            SetStatus("", 0);
        }

        public void SetStatus(string text, float progress)
        {
            _status.text = text;
            _barFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(progress), 1);
        }

        public void ShowError(string message, string serverUrl, bool allowOffline)
        {
            _errorText.text = message;
            _serverInput.text = serverUrl;
            _serverInput.transform.parent.Find("Label").gameObject.SetActive(true);
            _serverInput.gameObject.SetActive(true);
            _retryButton.SetActive(true);
            _offlineButton.SetActive(allowOffline);
            _errorPanel.SetActive(true);
        }

        public void HideError() => _errorPanel.SetActive(false);

        /// <summary>无法继续：只显示错误，不提供按钮</summary>
        public void ShowFatal(string message)
        {
            _errorText.text = message + "\n\n请重启游戏，或安装最新版本。";
            _serverInput.transform.parent.Find("Label").gameObject.SetActive(false);
            _serverInput.gameObject.SetActive(false);
            _retryButton.SetActive(false);
            _offlineButton.SetActive(false);
            _errorPanel.SetActive(true);
        }

        // ---------- 构建辅助 ----------

        private static Image NewImage(string name, Transform parent, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = color;
            return img;
        }

        private static Text NewText(string name, Transform parent, Font font, string text, int size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAnchor.MiddleCenter;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        private static Button NewButton(string name, Transform parent, Font font, string text, Color color, Action onClick)
        {
            var img = NewImage(name, parent, color);
            var btn = img.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick());
            var label = NewText("Text", img.transform, font, text, 40, Color.white);
            Stretch(label.rectTransform);
            return btn;
        }

        private static InputField NewInput(Transform parent, Font font)
        {
            var bg = NewImage("ServerInput", parent, new Color(1, 1, 1, 0.12f));
            var input = bg.gameObject.AddComponent<InputField>();
            var text = NewText("Text", bg.transform, font, "", 32, Color.white);
            text.alignment = TextAnchor.MiddleLeft;
            text.supportRichText = false;
            var rt = text.rectTransform;
            Stretch(rt);
            rt.offsetMin = new Vector2(24, 0);
            rt.offsetMax = new Vector2(-24, 0);
            input.textComponent = text;
            input.lineType = InputField.LineType.SingleLine;
            input.contentType = InputField.ContentType.Standard;
            return input;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        private static void Place(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }
    }
}
