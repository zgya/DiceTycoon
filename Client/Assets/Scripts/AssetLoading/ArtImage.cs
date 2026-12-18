using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Core;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.AssetLoading
{
    /// <summary>
    /// 带资源名的图片：启动时通过 AssetService 按名字加载 Sprite；找不到就保持纯色占位。
    /// Tools/Build UI 生成的所有图片都挂这个组件，以后放入同名正式图即可替换。
    /// </summary>
    [RequireComponent(typeof(Image))]
    [DisallowMultipleComponent]
    public sealed class ArtImage : MonoBehaviour
    {
        [SerializeField] private string artName;
        [Tooltip("找不到资源时的纯色")]
        [SerializeField] private Color placeholderColor = Color.gray;
        [Tooltip("正式图也乘上颜色（例如倒计时圆环变红）")]
        [SerializeField] private bool tintArt;
        [Tooltip("按图片比例铺满父节点（多出的部分由父节点的 RectMask2D 裁掉，轴心决定保留哪边），不拉伸变形。需要同节点的 AspectRatioFitter")]
        [SerializeField] private bool coverParent;

        private string _loadedName;
        private CancellationTokenSource _cts;
        private bool _started;

        public string ArtName => artName;

        /// <summary>正式图是否也按颜色染色（倒计时圆环、选中光圈等）</summary>
        public bool TintArt
        {
            get => tintArt;
            set => tintArt = value;
        }

        public void Setup(string name, Color placeholder)
        {
            artName = name;
            placeholderColor = placeholder;
        }

        /// <summary>按图片比例铺满父节点（编辑器生成界面时设置）</summary>
        public bool CoverParent
        {
            get => coverParent;
            set => coverParent = value;
        }

        private void Start()
        {
            _started = true;
            Refresh();
        }

        /// <summary>换一个资源名（例如角色头像随数据变化）</summary>
        public void SetArt(string name, Color? placeholder = null)
        {
            // 每帧刷新界面时会重复调用，相同参数不重新加载
            if (_started && name == artName && (!placeholder.HasValue || placeholder.Value == placeholderColor)) return;
            artName = name;
            if (placeholder.HasValue) placeholderColor = placeholder.Value;
            if (_started) Refresh();
        }

        private void Refresh()
        {
            _cts?.Cancel();
            ReleaseLoaded();
            var image = GetComponent<Image>();
            // 没有 Sprite 的 Image 直接画纯色
            image.sprite = null;
            // 填充型（倒计时圆环/进度条）保持 Filled，其余用 Simple
            if (image.type != Image.Type.Filled) image.type = Image.Type.Simple;
            image.color = placeholderColor;
            // 占位：比例和父节点一致，正好铺满
            if (coverParent) SetCoverAspect(ParentAspect());
            if (string.IsNullOrEmpty(artName) || !App.IsInitialized) return;
            _cts = new CancellationTokenSource();
            LoadAsync(artName, _cts.Token).Forget();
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
            var image = GetComponent<Image>();
            image.sprite = sprite;
            if (image.type != Image.Type.Filled) image.type = sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            image.color = tintArt ? placeholderColor : Color.white;
            if (coverParent && sprite.rect.height > 0) SetCoverAspect(sprite.rect.width / sprite.rect.height);
        }

        private float ParentAspect()
        {
            var parent = transform.parent as RectTransform;
            var size = parent != null ? parent.rect.size : Vector2.one;
            return size.y > 0 ? size.x / size.y : 1f;
        }

        private void SetCoverAspect(float aspect)
        {
            var fitter = GetComponent<AspectRatioFitter>();
            if (fitter == null) return;
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fitter.aspectRatio = aspect;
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
