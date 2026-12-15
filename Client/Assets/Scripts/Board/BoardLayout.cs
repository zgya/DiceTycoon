using System.Collections.Generic;
using System.Linq;
using DiceTycoon.Config;
using UnityEngine;

namespace DiceTycoon.Client.Board
{
    /// <summary>
    /// 棋盘坐标换算（纯计算，可测试）。格子坐标来自配表 TbTile.gridX/gridY（9×9 方环），
    /// 按 2.5D 等距投影换成世界坐标：x = (gx − gy)·W/2，y = (gx + gy)·H/2，以棋盘中心为原点。
    /// </summary>
    public sealed class BoardLayout
    {
        /// <summary>一个格子菱形的宽、高（世界单位）</summary>
        public readonly float TileWidth;
        public readonly float TileHeight;

        private readonly Dictionary<int, TileDef> _tiles;
        private readonly Vector2 _center;

        public int MapId { get; }
        public int TileCount => _tiles.Count;
        public IEnumerable<TileDef> Tiles => _tiles.Values.OrderBy(t => t.Index);

        public BoardLayout(Tables tables, int mapId, float tileWidth = 2f, float tileHeight = 1f)
        {
            MapId = mapId;
            TileWidth = tileWidth;
            TileHeight = tileHeight;
            _tiles = tables.TbTile.DataList.Where(t => t.MapId == mapId).ToDictionary(t => t.Index);
            if (_tiles.Count == 0) throw new System.ArgumentException($"地图 {mapId} 没有格子");
            var minX = _tiles.Values.Min(t => t.GridX);
            var maxX = _tiles.Values.Max(t => t.GridX);
            var minY = _tiles.Values.Min(t => t.GridY);
            var maxY = _tiles.Values.Max(t => t.GridY);
            _center = new Vector2((minX + maxX) / 2, (minY + maxY) / 2);
        }

        public TileDef Tile(int index) => _tiles.TryGetValue(index, out var t) ? t : null;

        /// <summary>网格坐标 → 世界坐标</summary>
        public Vector3 GridToWorld(float gx, float gy)
        {
            var x = gx - _center.x;
            var y = gy - _center.y;
            return new Vector3((x - y) * TileWidth / 2, (x + y) * TileHeight / 2, 0);
        }

        /// <summary>格子中心的世界坐标</summary>
        public Vector3 TileCenter(int index)
        {
            var t = Tile(index);
            return t == null ? Vector3.zero : GridToWorld(t.GridX, t.GridY);
        }

        /// <summary>同一格上多个棋子错开摆放：按座位围绕中心偏移</summary>
        public Vector3 PawnPosition(int index, int seat, int seatCount)
        {
            var center = TileCenter(index);
            if (seatCount <= 1) return center;
            var angle = Mathf.PI / 2 + seat * 2 * Mathf.PI / seatCount;
            return center + new Vector3(Mathf.Cos(angle) * TileWidth * 0.18f, Mathf.Sin(angle) * TileHeight * 0.18f, 0);
        }

        /// <summary>整个棋盘的包围盒（世界坐标）</summary>
        public Bounds WorldBounds
        {
            get
            {
                var b = new Bounds(TileCenter(_tiles.Keys.First()), Vector3.zero);
                foreach (var t in _tiles.Values) b.Encapsulate(GridToWorld(t.GridX, t.GridY));
                b.Expand(new Vector3(TileWidth, TileHeight, 0));
                return b;
            }
        }

        /// <summary>越靠下（离镜头越近）越后画</summary>
        public static int SortingOrderFor(Vector3 world, int layerOffset = 0) => Mathf.RoundToInt(-world.y * 100) + layerOffset;
    }

    /// <summary>座位与格子类型的占位配色</summary>
    public static class GameColors
    {
        private static readonly Color[] Seats =
        {
            new Color32(0xE8, 0x50, 0x5B, 0xFF),
            new Color32(0x4A, 0x90, 0xD9, 0xFF),
            new Color32(0x5C, 0xB8, 0x5C, 0xFF),
            new Color32(0xF2, 0xA6, 0x3B, 0xFF),
        };

        public static Color Seat(int seat) => seat >= 0 ? Seats[seat % Seats.Length] : Color.gray;

        public static Color TileType(DiceTycoon.Config.TileType type)
        {
            switch (type)
            {
                case DiceTycoon.Config.TileType.Start: return new Color32(0x8F, 0xD1, 0x7A, 0xFF);
                case DiceTycoon.Config.TileType.Station: return new Color32(0x9F, 0xA8, 0xB8, 0xFF);
                case DiceTycoon.Config.TileType.Chance: return new Color32(0xFF, 0xD8, 0x6B, 0xFF);
                case DiceTycoon.Config.TileType.Fate: return new Color32(0xB9, 0x9C, 0xE8, 0xFF);
                case DiceTycoon.Config.TileType.Tax: return new Color32(0xE8, 0x9A, 0x8C, 0xFF);
                case DiceTycoon.Config.TileType.Jail: return new Color32(0x7A, 0x7F, 0x8C, 0xFF);
                case DiceTycoon.Config.TileType.GoToJail: return new Color32(0x6C, 0x8E, 0xC9, 0xFF);
                case DiceTycoon.Config.TileType.Rest: return new Color32(0xA8, 0xDE, 0xC8, 0xFF);
                default: return new Color32(0xF4, 0xEE, 0xE0, 0xFF);
            }
        }

        /// <summary>解析配表里的 #RRGGBB</summary>
        public static Color Parse(string hex, Color fallback)
        {
            return !string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;
        }
    }
}
