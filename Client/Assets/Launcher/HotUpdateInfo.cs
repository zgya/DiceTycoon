using System;
using UnityEngine;

namespace DiceTycoon.Launcher
{
    /// <summary>
    /// 热更新的约定（docs/HotUpdate.md）。本程序集是 AOT 的（打进安装包、不能热更新），
    /// 热更新程序集（DiceTycoon.Shared、DiceTycoon.Client）可以引用这里的常量，反过来不行。
    /// </summary>
    public static class HotUpdateInfo
    {
        /// <summary>YooAsset 资源包名</summary>
        public const string PackageName = "DefaultPackage";

        /// <summary>启动场景（Build Settings 里唯一的场景）</summary>
        public const string LaunchScene = "Launch";

        /// <summary>热更新完成后进入的第一个场景（在资源包里）</summary>
        public const string EntryScene = "Boot";

        /// <summary>热更新 DLL 清单的资源名（Assets/HotUpdate/Code/HotUpdateManifest.json）</summary>
        public const string ManifestAsset = "HotUpdateManifest";

        /// <summary>
        /// 服务器地址的 PlayerPrefs 键和默认值。客户端设置界面（AppSettings）改的也是它，
        /// 启动器据此推导热更新地址，所以游戏服务器和热更新文件在同一台机器上。
        /// </summary>
        public const string ServerUrlPrefsKey = "dt.server";
#if UNITY_EDITOR
        // 编辑器里默认连本机（run-server.bat）
        public const string DefaultServerUrl = LocalServerUrl;
#else
        // 真机默认连云服务器（docs/Deploy.md）。改这里要提高 bundleVersion 打整包：本文件在 AOT 启动器里
        public const string DefaultServerUrl = "ws://139.224.169.126:5294/ws";
#endif
        public const string LocalServerUrl = "ws://127.0.0.1:5294/ws";

        /// <summary>上次更新成功的资源版本：离线进入时用它</summary>
        public const string LastVersionPrefsKey = "dt.hotupdate.version";

        public static string ServerUrl
        {
            get
            {
                var url = PlayerPrefs.GetString(ServerUrlPrefsKey, DefaultServerUrl);
#if !UNITY_EDITOR
                // 真机上 127.0.0.1 / localhost 指向手机自己，不可能是服务器：多半是旧版本保存下来的默认值，改回默认地址
                if (IsLoopback(url))
                {
                    PlayerPrefs.SetString(ServerUrlPrefsKey, DefaultServerUrl);
                    PlayerPrefs.Save();
                    return DefaultServerUrl;
                }
#endif
                return url;
            }
        }

        public static bool IsLoopback(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host == "localhost");

        /// <summary>
        /// 热更新文件地址：ws://host:port/ws → http://host:port/hotupdate/&lt;平台&gt;/&lt;安装包版本&gt;/DefaultPackage。
        /// 按安装包版本（Application.version）分目录：AOT 部分变了就必须出新安装包并提高版本号，
        /// 旧安装包不会拿到和自己 AOT 不匹配的热更新。
        /// </summary>
        public static string RemoteRoot(string serverUrl, string platform, string appVersion)
        {
            if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri)) uri = new Uri(DefaultServerUrl);
            var scheme = uri.Scheme == "wss" || uri.Scheme == "https" ? "https" : "http";
            var port = uri.IsDefaultPort ? "" : ":" + uri.Port;
            return $"{scheme}://{uri.Host}{port}/hotupdate/{platform}/{appVersion}/{PackageName}";
        }

        /// <summary>平台目录名，和打包脚本（HotUpdateBuilder）的输出目录一致</summary>
        public static string PlatformName
        {
            get
            {
#if UNITY_ANDROID
                return "Android";
#elif UNITY_IOS
                return "iOS";
#else
                return "Standalone";
#endif
            }
        }
    }

    /// <summary>热更新 DLL 清单（打包时生成，JsonUtility 格式）</summary>
    [Serializable]
    public sealed class HotUpdateManifest
    {
        /// <summary>热更新程序集，按依赖顺序加载（Shared 在 Client 之前）</summary>
        public string[] hotUpdate = Array.Empty<string>();

        /// <summary>补充元数据的 AOT 程序集（AOTGenericReferences.PatchedAOTAssemblyList）</summary>
        public string[] aotMetadata = Array.Empty<string>();
    }
}
