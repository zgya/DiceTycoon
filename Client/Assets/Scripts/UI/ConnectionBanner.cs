using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>顶部连接状态条：自动重连期间显示</summary>
    public sealed class ConnectionBanner : MonoBehaviour
    {
        public GameObject root;
        public Text text;

        private void Update()
        {
            if (!App.IsInitialized)
            {
                root.SetActive(false);
                return;
            }
            var net = App.Net;
            var show = net.State == NetState.Reconnecting;
            if (root.activeSelf != show) root.SetActive(show);
            if (show) text.text = $"网络中断，正在重连…（第 {Math.Max(1, net.ReconnectAttempts)} 次）";
        }
    }
}
