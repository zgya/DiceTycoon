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
    /// 按资源名加载资源的唯一入口（CLAUDE.md 规则 9）。
    /// 资源名即地址：<类别>_<主题>_<名称>_<编号>，例如 tile_snowtown_bakery_01（YooAsset 按文件名寻址）。
    /// 真机和从 Launch 场景启动时是 YooAssetService；编辑器里直接运行 Lobby/Game 场景或跑 PlayMode 测试时，
    /// 启动器没有初始化 YooAsset，退回 EditorAssetService（AssetDatabase）。
    /// </summary>
    public interface IAssetService
    {
        /// <summary>加载 Sprite；不存在时返回 null（调用方保留纯色占位）</summary>
        UniTask<Sprite> LoadSpriteAsync(string name, CancellationToken ct = default);

        /// <summary>加载 AudioClip；不存在时返回 null</summary>
        UniTask<AudioClip> LoadAudioAsync(string name, CancellationToken ct = default);

        /// <summary>释放一次加载（引用计数归零后卸载）</summary>
        void Release(string name);

        /// <summary>同步加载启动必需的资源（例如 ConfigBundle），常驻、不释放；不存在时返回 null</summary>
        T LoadPersistent<T>(string name) where T : Object;

        /// <summary>切换场景（Boot / Lobby / Game 都在资源包里）</summary>
        UniTask LoadSceneAsync(string name);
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
