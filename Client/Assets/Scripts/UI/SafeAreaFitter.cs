using System;
using UnityEngine;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 安全区适配（提示词 ⑫）：把界面根节点缩进 Screen.safeArea，避开横屏时左右两侧的刘海 / 挖孔和底部手势条。
    /// fullScreen 里的背景、遮罩反向撑开，仍然铺满整屏（否则刘海两侧会露出底色）。
    /// 挂在每个界面 Prefab 的根节点上（Tools/Build UI 自动添加并登记全屏背景）；屏幕旋转或分辨率变化时自动重算。
    /// 编辑器里用 Window/General/Device Simulator 可以预览各种刘海屏。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        [Tooltip("铺满整屏的背景 / 遮罩：不受安全区限制（必须是根节点下的全屏拉伸节点）")]
        public RectTransform[] fullScreen = Array.Empty<RectTransform>();

        private Rect _appliedArea;
        private Vector2Int _appliedScreen;

        private void OnEnable() => Apply();

        private void Update()
        {
            if (Screen.safeArea != _appliedArea || Screen.width != _appliedScreen.x || Screen.height != _appliedScreen.y) Apply();
        }

        private void Apply()
        {
            var w = Screen.width;
            var h = Screen.height;
            if (w <= 0 || h <= 0) return;
            var safe = Screen.safeArea;
            _appliedArea = safe;
            _appliedScreen = new Vector2Int(w, h);

            var min = new Vector2(safe.xMin / w, safe.yMin / h);
            var max = new Vector2(safe.xMax / w, safe.yMax / h);
            var rt = (RectTransform)transform;
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            // 根节点占屏幕的 [min, max]；全屏背景要覆盖 [0, 1]：换算到根节点的归一化坐标
            var size = new Vector2(Mathf.Max(0.01f, max.x - min.x), Mathf.Max(0.01f, max.y - min.y));
            foreach (var f in fullScreen)
            {
                if (f == null) continue;
                f.anchorMin = new Vector2(-min.x / size.x, -min.y / size.y);
                f.anchorMax = new Vector2(1 + (1 - max.x) / size.x, 1 + (1 - max.y) / size.y);
                f.offsetMin = Vector2.zero;
                f.offsetMax = Vector2.zero;
            }
        }
    }
}
