using System;
using System.Text;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Client.Services;
using DiceTycoon.Client.UI;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.Scenes
{
    /// <summary>Boot 场景：初始化全局服务，然后进入大厅</summary>
    public sealed class BootController : MonoBehaviour
    {
        public Text statusText;

        private async void Start()
        {
            try
            {
                statusText.text = "加载配置…";
                App.EnsureInitialized();
                await UniTask.Yield();
                await App.LoadSceneAsync(SceneNames.Lobby);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                statusText.text = "启动失败：" + ex.Message;
            }
        }
    }
}
