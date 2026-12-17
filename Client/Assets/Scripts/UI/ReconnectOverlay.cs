using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>断线重连遮罩：挡住全部输入，转圈并显示重连进度</summary>
    public sealed class ReconnectOverlay : MonoBehaviour
    {
        public GameObject root;
        public RectTransform spinner;
        public Text text;

        public void Set(bool show, string message)
        {
            if (root.activeSelf != show) root.SetActive(show);
            if (show) text.text = message;
        }

        private void Update()
        {
            if (root.activeSelf) spinner.Rotate(0, 0, -240f * Time.unscaledDeltaTime);
        }
    }
}
