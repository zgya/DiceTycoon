using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Board;
using DiceTycoon.Client.Core;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.AssetLoading
{
    /// <summary>
    /// 进入对局前预加载这一局一开场就要显示的图片（地图底图、格子、建筑、旗子、棋子、头像），
    /// 避免切到对局场景后先看到一片占位色块、图片再一张张冒出来。
    /// 预加载的引用一直持有到离开对局（<see cref="Release"/>），对局中这些图本来就一直在用。
    /// </summary>
    public static class GameArtPreloader
    {
        /// <summary>最多等这么久；网络盘或低端机太慢时不卡住进场，剩下的照常边显示边加载</summary>
        private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(8);

        private static readonly List<string> Held = new List<string>();

        /// <summary>预加载一局要用的图片；重复调用会先释放上一次持有的</summary>
        public static async UniTask PreloadAsync(Tables tables, GameSnapshot snapshot)
        {
            Release();
            if (!App.IsInitialized || tables == null || snapshot == null) return;

            var names = Collect(tables, snapshot);
            var started = Time.realtimeSinceStartup;
            using (var cts = new CancellationTokenSource(MaxWait))
            {
                var tasks = names.Select(n => LoadOne(n, cts.Token)).ToArray();
                await UniTask.WhenAll(tasks);
            }
            Debug.Log($"[Asset] 对局预加载 {Held.Count}/{names.Count} 张图，用时 {(Time.realtimeSinceStartup - started) * 1000:F0} ms");
        }

        private static async UniTask LoadOne(string name, CancellationToken ct)
        {
            try
            {
                var sprite = await App.Assets.LoadSpriteAsync(name, ct);
                if (sprite != null) Held.Add(name);
            }
            catch (OperationCanceledException)
            {
                // 超时：不再等，ArtSprite 进场后会自己接着加载
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Asset] 预加载 {name} 失败：{ex.Message}");
            }
        }

        /// <summary>释放预加载持有的引用（离开对局场景时调用）</summary>
        public static void Release()
        {
            if (Held.Count == 0) return;
            if (App.IsInitialized)
                foreach (var name in Held) App.Assets.Release(name);
            Held.Clear();
        }

        private static List<string> Collect(Tables tables, GameSnapshot snapshot)
        {
            var names = new HashSet<string>();
            void Add(string n)
            {
                if (!string.IsNullOrEmpty(n)) names.Add(n);
            }

            Add(tables.TbMap.GetOrDefault(snapshot.MapId)?.BoardArt);
            try
            {
                var layout = new BoardLayout(tables, snapshot.MapId);
                foreach (var tile in layout.Tiles)
                {
                    var prop = tile.PropertyId.HasValue ? tables.TbProperty.GetOrDefault(tile.PropertyId.Value) : null;
                    Add(!string.IsNullOrEmpty(tile.Art) ? tile.Art : prop?.Art);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Asset] 预加载时读取地图 {snapshot.MapId} 失败：{ex.Message}");
            }

            for (var level = 1; level <= 4; level++) Add(ArtNames.Building(level));
            Add(ArtNames.Flag);
            Add(ArtNames.FlagCloth);

            if (snapshot.Players != null)
                foreach (var p in snapshot.Players)
                {
                    var character = tables.TbCharacter.GetOrDefault(p.CharacterId);
                    if (character == null) continue;
                    Add(character.PawnArt);
                    Add(ArtNames.Avatar(character.AvatarArt));
                }
            return names.ToList();
        }
    }
}
