using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Core;
using UnityEngine;

namespace DiceTycoon.Client.AssetLoading
{
    /// <summary>占位形状（正式图到位前显示的纯色图形）</summary>
    public enum PlaceholderShape
    {
        Square,
        Diamond,
        Circle,
    }

    /// <summary>
    /// 世界空间的带资源名图片（SpriteRenderer 版的 ArtImage）：按名字通过 AssetService 加载；
    /// 找不到时显示纯色占位形状。正式图按占位图的尺寸缩放（宽度对齐 size.x）。
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    [DisallowMultipleComponent]
    public sealed class ArtSprite : MonoBehaviour
    {
        [SerializeField] private string artName;
        [SerializeField] private PlaceholderShape shape = PlaceholderShape.Square;
        [SerializeField] private Color placeholderColor = Color.gray;
        [Tooltip("占位图的尺寸（世界单位）")]
        [SerializeField] private Vector2 size = Vector2.one;
        [Tooltip("正式图也乘上颜色（例如按座位染色的旗面）")]
        [SerializeField] private bool tintArt;

        private string _loadedName;
        private CancellationTokenSource _cts;
        private bool _started;

        public string ArtName => artName;
        public SpriteRenderer Renderer => GetComponent<SpriteRenderer>();

        public void Setup(string name, PlaceholderShape placeholderShape, Color color, Vector2 worldSize)
        {
            artName = name;
            shape = placeholderShape;
            placeholderColor = color;
            size = worldSize;
            if (_started) Refresh();
        }

        public void SetColor(Color color)
        {
            placeholderColor = color;
            if (_loadedName == null || tintArt) Renderer.color = color;
        }

        /// <summary>正式图是否也按颜色染色</summary>
        public bool TintArt
        {
            get => tintArt;
            set => tintArt = value;
        }

        private void Start()
        {
            _started = true;
            Refresh();
        }

        private void Refresh()
        {
            _cts?.Cancel();
            ReleaseLoaded();
            var r = Renderer;
            r.drawMode = SpriteDrawMode.Simple;
            r.sprite = ShapeSprite(shape);
            r.color = placeholderColor;
            transform.localScale = ShapeScale();
            if (string.IsNullOrEmpty(artName) || !App.IsInitialized) return;
            _cts = new CancellationTokenSource();
            LoadAsync(artName, _cts.Token).Forget();
        }

        private Vector3 ShapeScale()
        {
            // 占位精灵都是 1 个世界单位宽（菱形高 0.5），按目标尺寸缩放
            var baseHeight = shape == PlaceholderShape.Diamond ? 0.5f : 1f;
            return new Vector3(size.x, size.y / baseHeight, 1);
        }

        private static Sprite ShapeSprite(PlaceholderShape s)
        {
            switch (s)
            {
                case PlaceholderShape.Diamond: return Placeholder.Diamond;
                case PlaceholderShape.Circle: return Placeholder.Circle;
                default: return Placeholder.Square;
            }
        }

        private async UniTaskVoid LoadAsync(string name, CancellationToken ct)
        {
            Sprite sprite;
            ArtLoadTracker.Begin();
            try
            {
                sprite = await App.Assets.LoadSpriteAsync(name, ct);
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            finally
            {
                ArtLoadTracker.End();
            }
            if (sprite == null) return;
            if (this == null || ct.IsCancellationRequested || name != artName)
            {
                App.Assets.Release(name);
                return;
            }
            _loadedName = name;
            var r = Renderer;
            r.sprite = sprite;
            r.color = tintArt ? placeholderColor : Color.white;
            // 正式图按宽度对齐占位尺寸，保持图片自身比例
            var w = sprite.bounds.size.x;
            var k = w > 0 ? size.x / w : 1;
            transform.localScale = new Vector3(k, k, 1);
        }

        private void ReleaseLoaded()
        {
            if (_loadedName == null) return;
            if (App.IsInitialized) App.Assets.Release(_loadedName);
            _loadedName = null;
        }

        private void OnDestroy()
        {
            _cts?.Cancel();
            ReleaseLoaded();
        }
    }
}
