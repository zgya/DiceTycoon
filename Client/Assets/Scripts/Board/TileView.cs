using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Config;
using UnityEngine;

namespace DiceTycoon.Client.Board
{
    /// <summary>
    /// 一个格子：底板（菱形）、色组条、地主标记、建筑（随等级长高）、名字。
    /// 由 Tools/Build UI 生成 Prefab（Tile.prefab），BoardView 按配表实例化。
    /// </summary>
    public sealed class TileView : MonoBehaviour
    {
        public ArtSprite baseSprite;
        public ArtSprite groupBand;
        public ArtSprite ownerMark;
        public ArtSprite building;
        public SpriteRenderer highlight;
        public TextMesh label;

        public int Index { get; private set; }
        public TileDef Def { get; private set; }
        public PropertyDef Property { get; private set; }

        private int _level = -1;
        private int? _owner = -1;
        private Color _groupColor;

        /// <summary>建筑每升一级增加的高度（世界单位）</summary>
        public const float LevelHeight = 0.22f;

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

            var hasGroup = property != null && property.ColorGroupId.HasValue;
            groupBand.gameObject.SetActive(hasGroup);
            if (hasGroup) groupBand.Setup(null, PlaceholderShape.Diamond, groupColor, new Vector2(w * 0.38f, h * 0.38f));

            ownerMark.Setup(null, PlaceholderShape.Circle, Color.gray, new Vector2(0.3f, 0.3f));

            highlight.sprite = Placeholder.Diamond;
            highlight.transform.localScale = new Vector3(layout.TileWidth * 1.04f, layout.TileHeight * 1.04f / 0.5f, 1);
            highlight.gameObject.SetActive(false);

            label.text = ShortName(def, property);

            // 越靠下越后画；格子整体在棋子下面
            var order = BoardLayout.SortingOrderFor(transform.position);
            highlight.sortingOrder = -20000 + order;
            baseSprite.Renderer.sortingOrder = -19999 + order;
            groupBand.Renderer.sortingOrder = -19998 + order;
            ownerMark.Renderer.sortingOrder = -19997 + order;
            label.GetComponent<MeshRenderer>().sortingOrder = -19996 + order;
            building.Renderer.sortingOrder = order;

            _level = -1;
            _owner = -1;
            SetOwner(null);
            SetLevel(0);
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
            if (seat.HasValue) ownerMark.SetColor(GameColors.Seat(seat.Value));
        }

        public void SetLevel(int level)
        {
            if (_level == level) return;
            _level = level;
            building.gameObject.SetActive(level > 0);
            if (level > 0)
                building.Setup(null, PlaceholderShape.Square, Color.Lerp(_groupColor, Color.black, 0.25f), new Vector2(0.42f, LevelHeight * level));
        }

        /// <summary>落地高亮闪一下</summary>
        public async UniTask FlashAsync(Color color, CancellationToken ct)
        {
            highlight.color = color;
            highlight.gameObject.SetActive(true);
            try
            {
                await Tween.Run(0.45f, p => { if (highlight != null) highlight.color = new Color(color.r, color.g, color.b, Mathf.Sin(p * Mathf.PI)); }, Ease.Linear, ct);
            }
            finally
            {
                if (highlight != null) highlight.gameObject.SetActive(false);
            }
        }

        /// <summary>建筑弹一下（购买、升级）</summary>
        public UniTask PunchAsync(CancellationToken ct) => Tween.Punch(transform, 0.12f, 0.3f, ct);
    }
}
