using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;

namespace DiceTycoon.Client.UI
{
    /// <summary>界面查询：按格子编号取配表定义，按场面模型取地主/等级/玩家。只读</summary>
    public sealed class ClientLookup
    {
        private readonly Tables _tables;
        private MapInfo _map;

        public ClientLookup(Tables tables)
        {
            _tables = tables;
        }

        public Tables Tables => _tables;
        public ClientGame Model { get; private set; }
        public GameSnapshot Snapshot => Model?.Snapshot;
        public MapInfo Map => _map;

        public void Bind(ClientGame model)
        {
            Model = model;
            var mapId = model?.Snapshot?.MapId ?? 0;
            if (mapId > 0 && (_map == null || _map.Map.Id != mapId)) _map = MapInfo.Build(_tables, mapId);
        }

        public TileDef Tile(int index) => _map != null && index >= 0 && index < _map.TileCount ? _map.Tiles[index] : null;
        public PropertyDef Property(int index) => _map != null && index >= 0 && index < _map.TileCount ? _map.PropertyByTile[index] : null;

        public PropertySnapshot PropertyState(int index) => Snapshot?.Properties?.Find(p => p.TileIndex == index);
        public int Level(int index) => PropertyState(index)?.Level ?? 0;
        public int? Owner(int index) => PropertyState(index)?.OwnerSeat;

        public PlayerSnapshot Player(int seat) => Snapshot?.Players?.Find(p => p.Seat == seat);
        public CharacterDef Character(int seat)
        {
            var p = Player(seat);
            return p == null ? null : _tables.TbCharacter.GetOrDefault(p.CharacterId);
        }

        public string TileName(int index)
        {
            var prop = Property(index);
            if (prop != null) return prop.Name;
            return Tile(index)?.Name ?? ("格子 " + index);
        }

        public string Nickname(int seat) => Player(seat)?.Nickname ?? ("玩家 " + (seat + 1));
    }
}
