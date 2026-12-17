using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Config;
using UnityEngine;

namespace DiceTycoon.Client.Board
{
    /// <summary>
    /// 一个格子：底板（菱形）、名字（地产的名字底衬是色组色）、地主旗（旗杆 + 按座位染色的旗面）、建筑（按等级换图）、Buff 标记、名字。
    /// 由 Tools/Build UI 生成 Prefab（Tile.prefab），BoardView 按配表实例化。
    /// </summary>
    public sealed class TileView : MonoBehaviour
    {
        public ArtSprite baseSprite;
        /// <summary>名字底衬：地产按色组染色，其他格子不显示</summary>
        public ArtSprite groupBand;
        /// <summary>旗面（按座位染色）</summary>
        public ArtSprite ownerMark;
        public ArtSprite ownerPole;
        public ArtSprite building;
        public ArtSprite buffMark;
        public SpriteRenderer highlight;
        public TextMesh label;

        public int Index { get; private set; }
        public TileDef Def { get; private set; }
        public PropertyDef Property { get; private set; }

        private int _level = -1;
        private int? _owner = -1;
        private string _buffIcon = "-";
        private Color _groupColor;
        private bool _selectable;
        private Color _selectColor = Color.white;

        /// <summary>建筑每升一级增加的高度（世界单位）</summary>
        public const float LevelHeight = 0.22f;

        /// <summary>名字文字的颜色（底衬为浅色或没有底衬时）</summary>
        private static readonly Color LabelInk = new Color32(0x3A, 0x30, 0x28, 0xFF);

        public void Setup(TileDef def, PropertyDef property, Color groupColor, BoardLayout layout)
        {
            Index = def.Index;
            Def = def;
            Property = property;
            _groupColor = groupColor;
            name = $"Tile_{def.Index:D2}";
            transform.localPosition = layout.TileCenter(def.Index);

            var w = layout.TileWidth * 0.94f;
            var h = layout.TileHeight * 0.94f;
            var art = !string.IsNullOrEmpty(def.Art) ? def.Art : property?.Art;
            var baseColor = property != null && property.ColorGroupId.HasValue
                ? Color.Lerp(groupColor, Color.white, 0.65f)
                : GameColors.TileType(def.Type);
            baseSprite.Setup(art, PlaceholderShape.Diamond, baseColor, new Vector2(w, h));

            label.text = ShortName(def, property);
            var hasGroup = property != null && property.ColorGroupId.HasValue;
            groupBand.gameObject.SetActive(hasGroup);
            label.color = LabelInk;
            if (hasGroup)
            {
                // 名字底衬：宽度按字数估算（TextMesh 每个汉字约 characterSize × fontSize / 10 宽），轴心在底边中点
                var charW = label.characterSize * label.fontSize * 0.1f;
                var plateW = Mathf.Max(1, label.text.Length) * charW + charW * 0.7f;
                var plateH = charW * 1.35f;
                var labelPos = label.transform.localPosition;
                groupBand.transform.localPosition = new Vector3(labelPos.x, labelPos.y - plateH * 0.5f, labelPos.z);
                groupBand.Setup(null, PlaceholderShape.Square, groupColor, new Vector2(plateW, plateH));
                // 深色底衬用白字
                var luminance = 0.299f * groupColor.r + 0.587f * groupColor.g + 0.114f * groupColor.b;
                if (luminance < 0.6f) label.color = Color.white;
            }

            ownerPole.Setup(ArtNames.Flag, PlaceholderShape.Square, new Color32(0x6B, 0x4F, 0x3A, 0xFF), new Vector2(0.05f, 0.42f));
            ownerMark.TintArt = true;
            ownerMark.Setup(ArtNames.FlagCloth, PlaceholderShape.Square, Color.gray, new Vector2(0.26f, 0.18f));
            buffMark.Setup(null, PlaceholderShape.Circle, Color.white, new Vector2(0.32f, 0.32f));

            highlight.sprite = Placeholder.Diamond;
            highlight.transform.localScale = new Vector3(layout.TileWidth * 1.04f, layout.TileHeight * 1.04f / 0.5f, 1);
            highlight.gameObject.SetActive(false);

            // 越靠下越后画；格子整体在棋子下面
            var order = BoardLayout.SortingOrderFor(transform.position);
            highlight.sortingOrder = -20000 + order;
            baseSprite.Renderer.sortingOrder = -19999 + order;
            groupBand.Renderer.sortingOrder = -19998 + order;
            label.GetComponent<MeshRenderer>().sortingOrder = -19996 + order;
            // 立起来的东西（建筑、旗子、Buff 标记）和棋子一样按地面位置排序
            building.Renderer.sortingOrder = order;
            ownerPole.Renderer.sortingOrder = order + 1;
            ownerMark.Renderer.sortingOrder = order + 2;
            buffMark.Renderer.sortingOrder = order + 3;

            _level = -1;
            _owner = -1;
            _buffIcon = "-";
            SetOwner(null);
            SetLevel(0);
            SetBuffIcon(null);
            SetSelectable(false);
        }

        private static string ShortName(TileDef def, PropertyDef property)
        {
            var n = property != null ? property.Name : def.Name;
            if (string.IsNullOrEmpty(n)) return "";
            // “起点·钟楼广场” 只显示前半段
            var dot = n.IndexOf('·');
            return dot > 0 ? n.Substring(0, dot) : n;
        }

        public void SetOwner(int? seat)
        {
            if (_owner == seat) return;
            _owner = seat;
            ownerMark.gameObject.SetActive(seat.HasValue);
            ownerPole.gameObject.SetActive(seat.HasValue);
            if (seat.HasValue) ownerMark.SetColor(GameColors.Seat(seat.Value));
        }

        public int Level => Mathf.Max(0, _level);
        public int? Owner => _owner;

        public void SetLevel(int level)
        {
            if (_level == level) return;
            _level = level;
            building.gameObject.SetActive(level > 0);
            // 正式图按宽度对齐占位尺寸：等级越高图越大
            if (level > 0)
                building.Setup(ArtNames.Building(level), PlaceholderShape.Square, Color.Lerp(_groupColor, Color.black, 0.25f),
                    new Vector2(0.5f + 0.06f * level, LevelHeight * level));
        }

        /// <summary>格子上的 Buff 图标（多个时只显示最新的一个）；null 表示没有</summary>
        public void SetBuffIcon(string icon)
        {
            if (_buffIcon == icon) return;
            _buffIcon = icon;
            buffMark.gameObject.SetActive(icon != null);
            if (icon != null) buffMark.Setup(icon, PlaceholderShape.Circle, new Color32(0xB0, 0x7C, 0xE8, 0xFF), new Vector2(0.32f, 0.32f));
        }

        /// <summary>选择模式 / 可升级提示：持续呼吸的高亮</summary>
        public void SetSelectable(bool selectable, Color? color = null)
        {
            _selectable = selectable;
            if (color.HasValue) _selectColor = color.Value;
            if (!selectable && highlight != null) highlight.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (!_selectable || _flashing) return;
            if (!highlight.gameObject.activeSelf) highlight.gameObject.SetActive(true);
            var a = 0.35f + 0.35f * Mathf.Sin(Time.unscaledTime * 5f);
            highlight.color = new Color(_selectColor.r, _selectColor.g, _selectColor.b, a);
        }

        private bool _flashing;

        /// <summary>落地高亮闪一下</summary>
        public async UniTask FlashAsync(Color color, CancellationToken ct, float duration = 0.45f)
        {
            highlight.color = color;
            highlight.gameObject.SetActive(true);
            _flashing = true;
            try
            {
                await Tween.Run(duration, p => { if (highlight != null) highlight.color = new Color(color.r, color.g, color.b, Mathf.Sin(p * Mathf.PI)); }, Ease.Linear, ct);
            }
            finally
            {
                _flashing = false;
                if (highlight != null && !_selectable) highlight.gameObject.SetActive(false);
            }
        }

        /// <summary>建筑弹一下（购买、升级）</summary>
        public UniTask PunchAsync(CancellationToken ct) => Tween.Punch(transform, 0.12f, 0.3f, ct);
    }
}
