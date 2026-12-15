using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DiceTycoon.Client.AssetLoading
{
    /// <summary>
    /// 按资源名加载美术/音频资源的唯一入口（CLAUDE.md 规则 9）。
    /// 资源名即地址：<类别>_<主题>_<名称>_<编号>，例如 tile_sunnytown_bakery_01。
    /// 接口按 YooAsset 设计：异步加载 + 引用计数释放；以后换成 YooAssetService 实现同一接口即可，调用方不变。
    /// </summary>
    public interface IAssetService
    {
        /// <summary>加载 Sprite；不存在时返回 null（调用方保留纯色占位）</summary>
        UniTask<Sprite> LoadSpriteAsync(string name, CancellationToken ct = default);

        /// <summary>加载 AudioClip；不存在时返回 null</summary>
        UniTask<AudioClip> LoadAudioAsync(string name, CancellationToken ct = default);

        /// <summary>释放一次加载（引用计数归零后卸载）</summary>
        void Release(string name);
    }

    /// <summary>资源命名规则</summary>
    public static class AssetNames
    {
        private static readonly Regex Pattern = new Regex("^[a-z]+_[a-z0-9]+_[a-z0-9]+(?:_[a-z0-9]+)*_[0-9]{2,}$", RegexOptions.Compiled);

        public static bool IsValid(string name) => !string.IsNullOrEmpty(name) && Pattern.IsMatch(name);

        /// <summary>类别：第一个下划线之前的部分（tile、char、ui、sfx…）</summary>
        public static string Category(string name)
        {
            var i = name.IndexOf('_');
            return i > 0 ? name.Substring(0, i) : "misc";
        }
    }

    /// <summary>
    /// 现阶段的实现：先查 AssetCatalog（直接引用的资源），再查 Resources/GameRes/<类别>/<资源名>。
    /// 换正式图只需把同名图片放进对应目录（导入类型设为 Sprite），代码和 Prefab 都不用改。
    /// </summary>
    public sealed class ResourcesAssetService : IAssetService
    {
        public const string ResourcesRoot = "GameRes";

        private sealed class Entry
        {
            public Object Asset;
            public int Refs;
        }

        private readonly Dictionary<string, Entry> _loaded = new Dictionary<string, Entry>();
        private readonly HashSet<string> _missing = new HashSet<string>();
        private readonly Dictionary<string, Object> _catalog = new Dictionary<string, Object>();

        public ResourcesAssetService(AssetCatalog catalog = null)
        {
            catalog = catalog != null ? catalog : Resources.Load<AssetCatalog>(AssetCatalog.ResourcePath);
            if (catalog == null) return;
            foreach (var e in catalog.Entries)
                if (e.Asset != null && !string.IsNullOrEmpty(e.Name)) _catalog[e.Name] = e.Asset;
        }

        public static string ResourcePathOf(string name) => $"{ResourcesRoot}/{AssetNames.Category(name)}/{name}";

        public UniTask<Sprite> LoadSpriteAsync(string name, CancellationToken ct = default) => LoadAsync<Sprite>(name, ct);

        public UniTask<AudioClip> LoadAudioAsync(string name, CancellationToken ct = default) => LoadAsync<AudioClip>(name, ct);

        private async UniTask<T> LoadAsync<T>(string name, CancellationToken ct) where T : Object
        {
            if (string.IsNullOrEmpty(name) || _missing.Contains(name)) return null;
            if (!AssetNames.IsValid(name)) Debug.LogWarning($"[Asset] 资源名不符合命名规则：{name}");

            if (_loaded.TryGetValue(name, out var entry))
            {
                entry.Refs++;
                return entry.Asset as T;
            }

            if (_catalog.TryGetValue(name, out var direct))
            {
                var asset = Convert<T>(direct);
                if (asset != null)
                {
                    _loaded[name] = new Entry { Asset = asset, Refs = 1 };
                    return asset;
                }
            }

            var request = Resources.LoadAsync<T>(ResourcePathOf(name));
            await request.WithCancellation(ct);
            // 等待期间可能已被另一次调用加载
            if (_loaded.TryGetValue(name, out entry))
            {
                entry.Refs++;
                return entry.Asset as T;
            }
            var loaded = request.asset as T;
            if (loaded == null)
            {
                if (_missing.Add(name)) Debug.Log($"[Asset] 未找到 {typeof(T).Name} {name}，使用占位");
                return null;
            }
            _loaded[name] = new Entry { Asset = loaded, Refs = 1 };
            return loaded;
        }

        private static T Convert<T>(Object asset) where T : Object
        {
            if (asset is T t) return t;
            // 目录里放的是贴图时，取同名 Sprite 不方便，这里直接生成一个
            if (typeof(T) == typeof(Sprite) && asset is Texture2D tex)
                return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f)) as T;
            return null;
        }

        public void Release(string name)
        {
            if (string.IsNullOrEmpty(name) || !_loaded.TryGetValue(name, out var entry)) return;
            if (--entry.Refs > 0) return;
            _loaded.Remove(name);
            // Sprite/AudioClip 依赖的贴图会在 Resources.UnloadUnusedAssets 时回收；这里不逐个卸载
        }

        /// <summary>当前已加载的资源数（调试用）</summary>
        public int LoadedCount => _loaded.Count;
    }

    /// <summary>纯色占位：同一资源名总是同一种颜色，方便辨认</summary>
    public static class Placeholder
    {
        private static Sprite _white;

        /// <summary>1×1 白色 Sprite，配合 Image.color 显示纯色</summary>
        public static Sprite WhiteSprite
        {
            get
            {
                if (_white != null) return _white;
                var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "placeholder_white" };
                var pixels = new Color32[16];
                for (var i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, 255);
                tex.SetPixels32(pixels);
                tex.Apply();
                _white = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100, 0, SpriteMeshType.FullRect, new Vector4(1, 1, 1, 1));
                _white.name = "placeholder_white";
                return _white;
            }
        }

        private static Sprite _diamond, _circle, _square;

        /// <summary>2:1 菱形（等距格子），宽 1 个世界单位</summary>
        public static Sprite Diamond => _diamond != null ? _diamond : (_diamond = MakeShape("placeholder_diamond", 128, 64, (x, y) =>
            Mathf.Abs(x - 0.5f) * 2 + Mathf.Abs(y - 0.5f) * 2 <= 1f, 128));

        /// <summary>圆形，直径 1 个世界单位</summary>
        public static Sprite Circle => _circle != null ? _circle : (_circle = MakeShape("placeholder_circle", 64, 64, (x, y) =>
            (x - 0.5f) * (x - 0.5f) + (y - 0.5f) * (y - 0.5f) <= 0.25f, 64));

        /// <summary>方形，边长 1 个世界单位，轴心在底边中点（适合“建筑”这类从地面长高的东西）</summary>
        public static Sprite Square => _square != null ? _square : (_square = MakeShape("placeholder_square", 16, 16, (x, y) => true, 16, new Vector2(0.5f, 0f)));

        /// <param name="inside">参数为 0~1 的归一化坐标</param>
        private static Sprite MakeShape(string name, int w, int h, System.Func<float, float, bool> inside, float ppu, Vector2? pivot = null)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[w * h];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                pixels[y * w + x] = inside((x + 0.5f) / w, (y + 0.5f) / h) ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
            tex.SetPixels32(pixels);
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), pivot ?? new Vector2(0.5f, 0.5f), ppu);
            sprite.name = name;
            return sprite;
        }

        /// <summary>按名字散列出一个柔和的颜色</summary>
        public static Color ColorFor(string name)
        {
            if (string.IsNullOrEmpty(name)) return Color.gray;
            unchecked
            {
                uint h = 2166136261;
                foreach (var c in name) h = (h ^ c) * 16777619;
                return Color.HSVToRGB((h % 360) / 360f, 0.45f, 0.85f);
            }
        }
    }
}
