using System;
using System.Collections.Generic;
using DiceTycoon.Config;

namespace DiceTycoon.Shared.Rules
{
    /// <summary>一张地图的配表索引（按格子编号查格子、地产、色组），每个引擎按地图缓存</summary>
    public sealed class MapInfo
    {
        public MapDef Map { get; private set; }
        public int TileCount { get; private set; }
        public int StartIndex { get; private set; }
        public int JailIndex { get; private set; }
        /// <summary>按格子编号</summary>
        public TileDef[] Tiles { get; private set; }
        /// <summary>按格子编号；不是地产格为 null</summary>
        public PropertyDef[] PropertyByTile { get; private set; }
        /// <summary>色组 ID → 该色组的格子编号（升序）</summary>
        public Dictionary<int, List<int>> GroupTiles { get; } = new Dictionary<int, List<int>>();
        /// <summary>全部地产格（升序）</summary>
        public List<int> PropertyTiles { get; } = new List<int>();

        public static MapInfo Build(Tables tables, int mapId)
        {
            var map = tables.TbMap.GetOrDefault(mapId);
            if (map == null) throw new ArgumentException($"地图 {mapId} 不存在");

            var info = new MapInfo
            {
                Map = map,
                TileCount = map.TileCount,
                StartIndex = map.StartIndex,
                JailIndex = map.JailIndex,
                Tiles = new TileDef[map.TileCount],
                PropertyByTile = new PropertyDef[map.TileCount],
            };
            foreach (var t in tables.TbTile.DataList)
            {
                if (t.MapId != mapId) continue;
                info.Tiles[t.Index] = t;
                if (t.PropertyId.HasValue)
                {
                    var p = tables.TbProperty.Get(t.PropertyId.Value);
                    info.PropertyByTile[t.Index] = p;
                    info.PropertyTiles.Add(t.Index);
                    if (p.ColorGroupId.HasValue)
                    {
                        if (!info.GroupTiles.TryGetValue(p.ColorGroupId.Value, out var list))
                            info.GroupTiles[p.ColorGroupId.Value] = list = new List<int>();
                        list.Add(t.Index);
                    }
                }
            }
            for (var i = 0; i < info.Tiles.Length; i++)
                if (info.Tiles[i] == null) throw new InvalidOperationException($"地图 {mapId} 缺少第 {i} 格");
            info.PropertyTiles.Sort();
            foreach (var list in info.GroupTiles.Values) list.Sort();
            return info;
        }
    }
}
