using DiceTycoon.Client.AssetLoading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>占位配色。换正式图后大多只剩文字颜色在用</summary>
    public static class UITheme
    {
        public static readonly Color Background = new Color32(0x1E, 0x2A, 0x3A, 0xFF);
        public static readonly Color Panel = new Color32(0x2C, 0x3E, 0x55, 0xFF);
        public static readonly Color PanelDark = new Color32(0x16, 0x20, 0x2C, 0xF0);
        public static readonly Color Primary = new Color32(0xF2, 0xA6, 0x3B, 0xFF);
        public static readonly Color Secondary = new Color32(0x4A, 0x90, 0xD9, 0xFF);
        public static readonly Color Danger = new Color32(0xD9, 0x53, 0x4F, 0xFF);
        public static readonly Color Disabled = new Color32(0x6B, 0x6B, 0x6B, 0xFF);
        public static readonly Color Text = new Color32(0xF5, 0xF5, 0xF5, 0xFF);
        public static readonly Color TextDim = new Color32(0xA8, 0xB3, 0xC2, 0xFF);
        public static readonly Color Highlight = new Color32(0xFF, 0xE0, 0x66, 0xFF);
        public static readonly Color AiBadge = new Color32(0x8E, 0x6C, 0xD9, 0xFF);
        public static readonly Color Mask = new Color32(0x00, 0x00, 0x00, 0xA0);
        /// <summary>奶油色面板（正式图 ui_common_panel/dialog/playercard 都是浅色底）</summary>
        public static readonly Color Paper = new Color32(0xF7, 0xEE, 0xDC, 0xFF);
        /// <summary>浅色面板上的深棕色文字</summary>
        public static readonly Color Ink = new Color32(0x4A, 0x34, 0x26, 0xFF);
        public static readonly Color InkDim = new Color32(0x8A, 0x70, 0x5C, 0xFF);
        public static readonly Color Good = new Color32(0x4C, 0xAF, 0x50, 0xFF);

        public const int FontSmall = 28;
        public const int FontNormal = 36;
        public const int FontLarge = 48;
        public const int FontTitle = 96;
    }

    /// <summary>
    /// 代码生成 UI 的工具。Editor 的 Tools/Build UI 用它生成 Prefab；运行时也可用。
    /// 文字暂用内置 LegacyRuntime 字体（动态字体，中文走系统字体回退）；以后整体换 TextMeshPro + 中文字体资源。
    /// </summary>
    public static class UIFactory
    {
        public const float ReferenceWidth = 1920;
        public const float ReferenceHeight = 1080;

        private static Font _font;
        public static Font DefaultFont => _font != null ? _font : (_font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));

        // ================= 布局 =================

        public static RectTransform CreateRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>铺满父节点（可留边距：左、上、右、下）</summary>
        public static RectTransform Stretch(RectTransform rt, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        /// <summary>按锚点放置：anchor 同时作为锚点和轴心，pos 是相对锚点的偏移</summary>
        public static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static readonly Vector2 Center = new Vector2(0.5f, 0.5f);
        public static readonly Vector2 Top = new Vector2(0.5f, 1f);
        public static readonly Vector2 Bottom = new Vector2(0.5f, 0f);
        public static readonly Vector2 TopLeft = new Vector2(0f, 1f);
        public static readonly Vector2 TopRight = new Vector2(1f, 1f);
        public static readonly Vector2 BottomLeft = new Vector2(0f, 0f);
        public static readonly Vector2 BottomRight = new Vector2(1f, 0f);
        public static readonly Vector2 Left = new Vector2(0f, 0.5f);
        public static readonly Vector2 Right = new Vector2(1f, 0.5f);

        // ================= 控件 =================

        /// <summary>纯色图片，带资源名（以后放入同名正式图自动替换）</summary>
        public static Image CreateImage(string name, Transform parent, string artName, Color color, bool raycast = false)
        {
            var rt = CreateRect(name, parent);
            var image = rt.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            if (!string.IsNullOrEmpty(artName))
                rt.gameObject.AddComponent<ArtImage>().Setup(artName, color);
            return image;
        }

        public static Text CreateText(string name, Transform parent, string text, int size, Color color,
            TextAnchor align = TextAnchor.MiddleCenter, FontStyle style = FontStyle.Normal)
        {
            var rt = CreateRect(name, parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = DefaultFont;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.fontStyle = style;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            return t;
        }

        public static Button CreateButton(string name, Transform parent, string label, string artName, Color color, int fontSize = UITheme.FontNormal)
        {
            var image = CreateImage(name, parent, artName, color, raycast: true);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.highlightedColor = new Color(1f, 1f, 1f, 1f);
            colors.pressedColor = new Color(0.78f, 0.78f, 0.78f, 1f);
            colors.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.8f);
            button.colors = colors;
            image.gameObject.AddComponent<UiClickSound>();
            var text = CreateText("Label", image.transform, label, fontSize, UITheme.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            Stretch(text.rectTransform, 12, 6, 12, 6);
            return button;
        }

        /// <summary>横向滑条（0–1）：底槽 + 填充 + 金币把手</summary>
        public static Slider CreateSlider(string name, Transform parent, Color fill)
        {
            var rt = CreateRect(name, parent);
            var slider = rt.gameObject.AddComponent<Slider>();

            var bg = CreateImage("Background", rt, ArtNames.ProgressBg, new Color32(0x3A, 0x2C, 0x22, 0xFF), raycast: true);
            Stretch(bg.rectTransform, 0, 14, 0, 14);

            var fillArea = CreateRect("Fill Area", rt);
            Stretch(fillArea, 8, 18, 8, 18);
            var fillImage = CreateImage("Fill", fillArea, ArtNames.Progress, fill);
            fillImage.rectTransform.anchorMin = Vector2.zero;
            fillImage.rectTransform.anchorMax = new Vector2(0, 1);
            fillImage.rectTransform.sizeDelta = Vector2.zero;

            var handleArea = CreateRect("Handle Slide Area", rt);
            Stretch(handleArea, 24, 0, 24, 0);
            var handle = CreateImage("Handle", handleArea, ArtNames.Coin, UITheme.Highlight, raycast: true);
            handle.rectTransform.anchorMin = new Vector2(0, 0);
            handle.rectTransform.anchorMax = new Vector2(0, 1);
            handle.rectTransform.sizeDelta = new Vector2(56, 0);
            handle.preserveAspect = true;

            slider.fillRect = fillImage.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0;
            slider.maxValue = 1;
            slider.value = 1;
            return slider;
        }

        public static InputField CreateInput(string name, Transform parent, string placeholder, int fontSize = UITheme.FontNormal)
        {
            // 输入框底板复用通用面板图（奶油色，深色文字）
            var bg = CreateImage(name, parent, ArtNames.Panel, new Color32(0xF0, 0xF0, 0xF0, 0xFF), raycast: true);
            bg.pixelsPerUnitMultiplier = 3f;
            var input = bg.gameObject.AddComponent<InputField>();
            input.targetGraphic = bg;

            var ph = CreateText("Placeholder", bg.transform, placeholder, fontSize, new Color32(0x80, 0x80, 0x80, 0xFF), TextAnchor.MiddleLeft, FontStyle.Italic);
            Stretch(ph.rectTransform, 20, 6, 20, 6);
            ph.horizontalOverflow = HorizontalWrapMode.Overflow;
            var text = CreateText("Text", bg.transform, "", fontSize, new Color32(0x20, 0x20, 0x20, 0xFF), TextAnchor.MiddleLeft);
            Stretch(text.rectTransform, 20, 6, 20, 6);
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.supportRichText = false;

            input.textComponent = text;
            input.placeholder = ph;
            input.lineType = InputField.LineType.SingleLine;
            return input;
        }

        /// <summary>填充型图片（倒计时圆环、进度条）</summary>
        public static Image MakeFilled(Image image, Image.FillMethod method, int origin = 0, bool clockwise = false)
        {
            image.type = Image.Type.Filled;
            image.fillMethod = method;
            image.fillOrigin = origin;
            image.fillClockwise = clockwise;
            image.fillAmount = 1;
            return image;
        }

        /// <summary>给文字加描边（在彩色按钮、棋盘上更清楚）</summary>
        public static T Outlined<T>(T text, float alpha = 0.75f) where T : Text
        {
            var o = text.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(0, 0, 0, alpha);
            o.effectDistance = new Vector2(2, -2);
            return text;
        }

        public static HorizontalLayoutGroup AddHorizontal(GameObject go, float spacing, TextAnchor align = TextAnchor.MiddleCenter, RectOffset padding = null)
        {
            var h = go.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.childAlignment = align;
            h.childControlWidth = false;
            h.childControlHeight = false;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;
            if (padding != null) h.padding = padding;
            return h;
        }

        public static VerticalLayoutGroup AddVertical(GameObject go, float spacing, TextAnchor align = TextAnchor.UpperCenter, RectOffset padding = null)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.childAlignment = align;
            v.childControlWidth = false;
            v.childControlHeight = false;
            v.childForceExpandWidth = false;
            v.childForceExpandHeight = false;
            if (padding != null) v.padding = padding;
            return v;
        }

        public static GridLayoutGroup AddGrid(GameObject go, Vector2 cell, Vector2 spacing, int columns)
        {
            var g = go.AddComponent<GridLayoutGroup>();
            g.cellSize = cell;
            g.spacing = spacing;
            g.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            g.constraintCount = columns;
            g.childAlignment = TextAnchor.UpperCenter;
            return g;
        }

        // ================= 场景 =================

        /// <summary>横屏 1920×1080，按宽度匹配</summary>
        public static Canvas CreateCanvas(string name, int sortingOrder = 0)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
            // Expand：画布至少 1920×1080，长屏（21:9）横向变宽、平板（4:3）纵向变高，按锚点排布的界面不会挤在一起
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        public static EventSystem CreateEventSystem()
        {
            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            return go.GetComponent<EventSystem>();
        }
    }
}
