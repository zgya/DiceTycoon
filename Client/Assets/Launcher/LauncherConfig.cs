using UnityEngine;

namespace DiceTycoon.Launcher
{
    /// <summary>
    /// 安装包内置的启动配置：Resources/LauncherConfig.asset，由打包脚本（HotUpdateBuilder）写入，不要手改。
    /// 是 AOT 类型，所以可以放在 Resources 里。
    /// </summary>
    public sealed class LauncherConfig : ScriptableObject
    {
        public const string ResourcePath = "LauncherConfig";

        [Tooltip("安装包内置资源的版本（打整包时写入）：从未成功更新过又连不上服务器时，离线使用这个版本")]
        public string buildinPackageVersion = "";

        [Tooltip("编辑器里也走真实的热更新流程（HostPlayMode，资源来自本机服务器）；默认用 EditorSimulateMode")]
        public bool editorUseHostMode;

        public static LauncherConfig Load()
        {
            var c = Resources.Load<LauncherConfig>(ResourcePath);
            return c != null ? c : CreateInstance<LauncherConfig>();
        }
    }
}
