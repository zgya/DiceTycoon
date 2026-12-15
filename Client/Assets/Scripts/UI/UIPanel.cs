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
    /// <summary>界面基类：显示/隐藏就是激活/关闭物体</summary>
    public abstract class UIPanel : MonoBehaviour
    {
        public bool IsVisible => gameObject.activeSelf;

        public virtual void Show()
        {
            if (!gameObject.activeSelf) gameObject.SetActive(true);
        }

        public virtual void Hide()
        {
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }
    }
}
