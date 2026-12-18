using System.Collections.Generic;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using UnityEngine;

namespace DiceTycoon.Client.Board
{
    /// <summary>
    /// 棋盘：按配表生成格子和棋子；SyncFrom 按场面模型（EventPlayer.Presented）把地主、等级、棋子位置同步到位。
    /// 同步是幂等的：动画只负责过程，最终画面总由同步保证。
    /// </summary>
    public sealed class BoardView : MonoBehaviour
    {
        public TileView tilePrefab;
        public PawnView pawnPrefab;
        public Transform tilesRoot;
        public Transform pawnsRoot;
        public ArtSprite background;

        private readonly Dictionary<int, TileView> _tiles = new Dictionary<int, TileView>();
        private readonly Dictionary<int, PawnView> _pawns = new Dictionary<int, PawnView>();
        private Tables _tables;
        private int _seatCount;

        public BoardLayout Layout { get; private set; }

        public void Init(Tables tables)
        {
            _tables = tables;
        }

        public TileView Tile(int index) => _tiles.TryGetValue(index, out var t) ? t : null;
        public PawnView Pawn(int seat) => _pawns.TryGetValue(seat, out var p) ? p : null;

        /// <summary>棋子站在某格时的位置（同格多人错开）</summary>
        public Vector3 PawnPosition(int tileIndex, int seat) => tilesRoot.TransformPoint(Layout.PawnPosition(tileIndex, seat, _seatCount));

        public Vector3 TileWorld(int tileIndex) => tilesRoot.TransformPoint(Layout.TileCenter(tileIndex));

        /// <summary>
        /// 地图底图宽度相对棋盘范围（格子外接矩形）的倍数。要留出余量：镜头要把棋盘放到顶部玩家栏下面，
        /// 宽屏手机看全图时也要盖满屏幕，否则会露出底图外的背景色。
        /// </summary>
        public const float BackgroundScale = 1.5f;

        /// <summary>底图实际显示的范围（世界坐标），给镜头限制可移动范围</summary>
        public Bounds BackgroundBounds => background.Renderer.bounds;

        /// <summary>生成地图（同一张地图不重复生成）</summary>
        public void Build(int mapId)
        {
            if (Layout != null && Layout.MapId == mapId) return;
            foreach (var t in _tiles.Values) Destroy(t.gameObject);
            _tiles.Clear();
            Layout = new BoardLayout(_tables, mapId);

            foreach (var def in Layout.Tiles)
            {
                var prop = def.PropertyId.HasValue ? _tables.TbProperty.GetOrDefault(def.PropertyId.Value) : null;
                var group = prop != null && prop.ColorGroupId.HasValue ? _tables.TbColorGroup.GetOrDefault(prop.ColorGroupId.Value) : null;
                var groupColor = GameColors.Parse(group?.Color, Color.gray);
                var view = Instantiate(tilePrefab, tilesRoot);
                view.gameObject.SetActive(true);
                view.Setup(def, prop, groupColor, Layout);
                _tiles[def.Index] = view;
            }

            var map = _tables.TbMap.GetOrDefault(mapId);
            var bounds = Layout.WorldBounds;
            background.Setup(map?.BoardArt, PlaceholderShape.Diamond, new Color32(0xCF, 0xE8, 0xC4, 0xFF),
                new Vector2(bounds.size.x * BackgroundScale, bounds.size.y * BackgroundScale));
            background.transform.localPosition = bounds.center;
            background.Renderer.sortingOrder = -30000;
        }

        /// <summary>
        /// 按场面模型同步（不播动画）。force：整体重建时连正在动画中的棋子也放到位
        /// （动画已被取消，被取消的补间不会再写位置）
        /// </summary>
        public void SyncFrom(ClientGame model, bool force = false)
        {
            var snap = model?.Snapshot;
            if (snap == null) return;
            Build(snap.MapId);
            _seatCount = snap.Players.Count;

            // 格子：先清空再按快照设置（快照只列出有状态的地产）
            var owned = new HashSet<int>();
            if (snap.Properties != null)
            {
                foreach (var p in snap.Properties)
                {
                    var tile = Tile(p.TileIndex);
                    if (tile == null) continue;
                    tile.SetOwner(p.OwnerSeat);
                    tile.SetLevel(p.Level);
                    tile.SetBuffIcon(BuffIcon(p.Buffs));
                    owned.Add(p.TileIndex);
                }
            }
            foreach (var kv in _tiles)
            {
                if (owned.Contains(kv.Key)) continue;
                kv.Value.SetOwner(null);
                kv.Value.SetLevel(0);
                kv.Value.SetBuffIcon(null);
            }

            // 棋子
            foreach (var p in snap.Players)
            {
                if (!_pawns.TryGetValue(p.Seat, out var pawn))
                {
                    pawn = Instantiate(pawnPrefab, pawnsRoot);
                    pawn.gameObject.SetActive(true);
                    pawn.Setup(p.Seat, _tables.TbCharacter.GetOrDefault(p.CharacterId));
                    _pawns[p.Seat] = pawn;
                }
                pawn.SetBankrupt(p.Bankrupt);
                if (force || !pawn.Animating) pawn.SetPosition(PawnPosition(p.Position, p.Seat));
            }
        }

        /// <summary>最新一个 Buff 的图标（配表 TbBuff.icon）</summary>
        private string BuffIcon(System.Collections.Generic.List<DiceTycoon.Shared.Protocol.BuffSnapshot> buffs)
        {
            if (buffs == null || buffs.Count == 0) return null;
            var def = _tables.TbBuff.GetOrDefault(buffs[buffs.Count - 1].BuffId);
            return def?.Icon ?? "";
        }

        /// <summary>世界坐标落在哪个格子上（菱形命中测试）；没有返回 -1</summary>
        public int TileAt(Vector3 world)
        {
            if (Layout == null) return -1;
            var local = tilesRoot.InverseTransformPoint(world);
            var best = -1;
            var bestD = float.MaxValue;
            foreach (var def in Layout.Tiles)
            {
                var c = Layout.TileCenter(def.Index);
                var d = Mathf.Abs(local.x - c.x) / (Layout.TileWidth / 2) + Mathf.Abs(local.y - c.y) / (Layout.TileHeight / 2);
                if (d <= 1f && d < bestD)
                {
                    bestD = d;
                    best = def.Index;
                }
            }
            return best;
        }

        /// <summary>高亮一组格子（选择模式、可升级提示）；传 null 清除</summary>
        public void SetSelectable(ICollection<int> tiles, Color color)
        {
            foreach (var kv in _tiles) kv.Value.SetSelectable(tiles != null && tiles.Contains(kv.Key), color);
        }

        /// <summary>离开对局：清掉棋子（格子保留，下一局同图可复用）</summary>
        public void ClearPawns()
        {
            foreach (var p in _pawns.Values) Destroy(p.gameObject);
            _pawns.Clear();
        }
    }
}
