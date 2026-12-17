using System;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>托管提示条：本人被托管时显示，点击发送 CancelHosting</summary>
    public sealed class HostingBar : MonoBehaviour
    {
        public GameObject root;
        public Button button;
        public Text text;

        public Action CancelRequested;

        private void Awake()
        {
            button.onClick.AddListener(() => CancelRequested?.Invoke());
        }

        public void Set(bool hosted, bool busy)
        {
            if (root.activeSelf != hosted) root.SetActive(hosted);
            if (!hosted) return;
            button.interactable = !busy;
            text.text = busy ? "正在取消托管…" : "托管中：AI 正在替你操作　·　点击这里取消托管";
        }
    }
}
