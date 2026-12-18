using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using YooAsset;

namespace DiceTycoon.Launcher
{
    /// <summary>
    /// 启动器（Launch 场景，AOT，打进安装包、不能热更新）。流程（docs/HotUpdate.md）：
    ///   1. 初始化 YooAsset（真机 HostPlayMode：内置资源 + 远端更新；编辑器 EditorSimulateMode）
    ///   2. 请求最新资源版本 → 更新清单 → 下载差异文件；失败时可以改服务器地址重试，或离线进入
    ///   3. 补充 AOT 泛型元数据，按顺序 Assembly.Load 热更新 DLL（DiceTycoon.Shared → DiceTycoon.Client）
    ///   4. 从资源包加载 Boot 场景，之后交给热更新代码（App）
    /// 编辑器里热更新程序集本来就已加载，跳过第 3 步。
    /// </summary>
    public sealed class Launcher : MonoBehaviour
    {
        private enum Choice { None, Retry, Offline }

        private LauncherView _view;
        private LauncherConfig _config;
        private ResourcePackage _package;
        private readonly RemoteServices _remote = new RemoteServices();
        private Choice _choice;

        private void Awake()
        {
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            _config = LauncherConfig.Load();
            _view = new LauncherView(transform);
            _view.RetryClicked += url =>
            {
                var normalized = ServerAddress.Normalize(url);
                if (normalized != null)
                {
                    PlayerPrefs.SetString(HotUpdateInfo.ServerUrlPrefsKey, normalized);
                    PlayerPrefs.Save();
                }
                _choice = Choice.Retry;
            };
            _view.OfflineClicked += () => _choice = Choice.Offline;
        }

        private IEnumerator Start()
        {
            _view.SetStatus("正在初始化…", 0f);
            if (!YooAssets.Initialized) YooAssets.Initialize();
            _package = YooAssets.TryGetPackage(HotUpdateInfo.PackageName) ?? YooAssets.CreatePackage(HotUpdateInfo.PackageName);
            YooAssets.SetDefaultPackage(_package);

            var mode = PlayMode;
            if (_package.InitializeStatus != EOperationStatus.Succeed)
            {
                var init = InitializePackage(mode);
                yield return init;
                if (init.Status != EOperationStatus.Succeed)
                {
                    Fatal("资源初始化失败：" + init.Error);
                    yield break;
                }
            }

            // 检查更新；失败时等玩家选择重试或离线
            while (true)
            {
                string error = null;
                yield return UpdateFromRemote(e => error = e);
                if (error == null) break;

                Debug.LogWarning("[Launcher] 更新失败：" + error);
                _choice = Choice.None;
                _view.ShowError("检查更新失败，请确认网络和服务器地址。\n" + error, HotUpdateInfo.ServerUrl, mode == EPlayMode.HostPlayMode);
                while (_choice == Choice.None) yield return null;
                _view.HideError();
                if (_choice == Choice.Retry) continue;

                yield return EnterOffline(e => error = e);
                if (error == null) break;
                Fatal("离线进入失败：" + error);
                yield break;
            }

            _view.SetStatus("正在加载…", 1f);
            Exception codeError = null;
            yield return LoadHotUpdateCode(e => codeError = e);
            if (codeError != null)
            {
                Debug.LogException(codeError);
                Fatal("加载代码失败：" + codeError.Message);
                yield break;
            }

            Debug.Log($"[Launcher] 资源版本 {_package.GetPackageVersion()}，进入 {HotUpdateInfo.EntryScene}");
            var scene = _package.LoadSceneAsync(HotUpdateInfo.EntryScene);
            yield return scene;
            if (scene.Status != EOperationStatus.Succeed) Fatal("加载场景失败：" + scene.LastError);
        }

        private EPlayMode PlayMode
        {
            get
            {
#if UNITY_EDITOR
                return _config.editorUseHostMode ? EPlayMode.HostPlayMode : EPlayMode.EditorSimulateMode;
#else
                return EPlayMode.HostPlayMode;
#endif
            }
        }

        private InitializationOperation InitializePackage(EPlayMode mode)
        {
            switch (mode)
            {
                case EPlayMode.EditorSimulateMode:
                {
                    var result = EditorSimulateModeHelper.SimulateBuild(HotUpdateInfo.PackageName);
                    return _package.InitializeAsync(new EditorSimulateModeParameters
                    {
                        EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(result.PackageRootDirectory),
                    });
                }
                case EPlayMode.OfflinePlayMode:
                    return _package.InitializeAsync(new OfflinePlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(),
                    });
                default:
                    _remote.Root = HotUpdateInfo.RemoteRoot(HotUpdateInfo.ServerUrl, HotUpdateInfo.PlatformName, Application.version);
                    return _package.InitializeAsync(new HostPlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(),
                        CacheFileSystemParameters = FileSystemParameters.CreateDefaultCacheFileSystemParameters(_remote),
                    });
            }
        }

        /// <summary>请求版本 → 更新清单 → 下载差异；出错时回调错误信息</summary>
        private IEnumerator UpdateFromRemote(Action<string> fail)
        {
            // 重试前玩家可能改了服务器地址
            _remote.Root = HotUpdateInfo.RemoteRoot(HotUpdateInfo.ServerUrl, HotUpdateInfo.PlatformName, Application.version);
            _view.SetStatus("检查更新…", 0f);

            var versionOp = _package.RequestPackageVersionAsync(true, 10);
            yield return versionOp;
            if (versionOp.Status != EOperationStatus.Succeed)
            {
                fail(versionOp.Error);
                yield break;
            }
            var version = versionOp.PackageVersion;

            var manifestOp = _package.UpdatePackageManifestAsync(version, 30);
            yield return manifestOp;
            if (manifestOp.Status != EOperationStatus.Succeed)
            {
                fail(manifestOp.Error);
                yield break;
            }

            var downloader = _package.CreateResourceDownloader(8, 3);
            if (downloader.TotalDownloadCount > 0)
            {
                var totalMb = downloader.TotalDownloadBytes / 1024f / 1024f;
                Debug.Log($"[Launcher] 下载更新 {version}：{downloader.TotalDownloadCount} 个文件，{totalMb:0.0} MB");
                downloader.DownloadUpdateCallback = d =>
                    _view.SetStatus($"下载更新 {d.CurrentDownloadBytes / 1024f / 1024f:0.0} / {totalMb:0.0} MB", d.Progress);
                downloader.BeginDownload();
                yield return downloader;
                if (downloader.Status != EOperationStatus.Succeed)
                {
                    fail(downloader.Error);
                    yield break;
                }
                // 旧版本的文件不再需要
                yield return _package.ClearCacheFilesAsync(EFileClearMode.ClearUnusedBundleFiles);
            }

            PlayerPrefs.SetString(HotUpdateInfo.LastVersionPrefsKey, version);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// 离线进入：优先用上次更新成功的版本（清单和文件都在缓存里）；
        /// 从没更新成功过，就换成 OfflinePlayMode，只用安装包内置的资源。
        /// </summary>
        private IEnumerator EnterOffline(Action<string> fail)
        {
            _view.SetStatus("离线进入…", 0f);
            var last = PlayerPrefs.GetString(HotUpdateInfo.LastVersionPrefsKey, "");
            if (!string.IsNullOrEmpty(last) && PlayMode == EPlayMode.HostPlayMode)
            {
                var cached = _package.UpdatePackageManifestAsync(last, 5);
                yield return cached;
                if (cached.Status == EOperationStatus.Succeed) yield break;
                Debug.LogWarning($"[Launcher] 缓存的版本 {last} 不可用：{cached.Error}");
            }

            yield return _package.DestroyAsync();
            YooAssets.RemovePackage(_package);
            _package = YooAssets.CreatePackage(HotUpdateInfo.PackageName);
            YooAssets.SetDefaultPackage(_package);
            var init = InitializePackage(PlayMode == EPlayMode.HostPlayMode ? EPlayMode.OfflinePlayMode : PlayMode);
            yield return init;
            if (init.Status != EOperationStatus.Succeed)
            {
                fail(init.Error);
                yield break;
            }
            var versionOp = _package.RequestPackageVersionAsync(false);
            yield return versionOp;
            if (versionOp.Status != EOperationStatus.Succeed)
            {
                fail(versionOp.Error);
                yield break;
            }
            var manifestOp = _package.UpdatePackageManifestAsync(versionOp.PackageVersion);
            yield return manifestOp;
            if (manifestOp.Status != EOperationStatus.Succeed) fail(manifestOp.Error);
        }

        /// <summary>补充 AOT 元数据，然后按清单顺序加载热更新程序集</summary>
        private IEnumerator LoadHotUpdateCode(Action<Exception> fail)
        {
#if UNITY_EDITOR
            // 编辑器里热更新程序集已经由 Unity 编译加载，不能再 Load 一份
            yield break;
#else
            var manifestHandle = _package.LoadAssetAsync<TextAsset>(HotUpdateInfo.ManifestAsset);
            yield return manifestHandle;
            var manifestText = manifestHandle.GetAssetObject<TextAsset>();
            if (manifestText == null)
            {
                fail(new InvalidOperationException("资源包里没有 " + HotUpdateInfo.ManifestAsset));
                yield break;
            }
            var manifest = JsonUtility.FromJson<HotUpdateManifest>(manifestText.text);
            manifestHandle.Release();

            foreach (var dll in manifest.aotMetadata)
            {
                var h = _package.LoadAssetAsync<TextAsset>(dll);
                yield return h;
                var bytes = h.GetAssetObject<TextAsset>()?.bytes;
                h.Release();
                if (bytes == null)
                {
                    Debug.LogWarning("[Launcher] 缺少 AOT 元数据 " + dll);
                    continue;
                }
                var err = HybridCLR.RuntimeApi.LoadMetadataForAOTAssembly(bytes, HybridCLR.HomologousImageMode.SuperSet);
                if (err != HybridCLR.LoadImageErrorCode.OK) Debug.LogWarning($"[Launcher] 补充元数据 {dll} 失败：{err}");
            }

            foreach (var dll in manifest.hotUpdate)
            {
                var h = _package.LoadAssetAsync<TextAsset>(dll);
                yield return h;
                var bytes = h.GetAssetObject<TextAsset>()?.bytes;
                h.Release();
                if (bytes == null)
                {
                    fail(new InvalidOperationException("资源包里没有 " + dll));
                    yield break;
                }
                try
                {
                    var asm = Assembly.Load(bytes);
                    Debug.Log($"[Launcher] 加载 {asm.GetName().Name}");
                }
                catch (Exception ex)
                {
                    fail(ex);
                    yield break;
                }
            }
#endif
        }

        private void Fatal(string message)
        {
            Debug.LogError("[Launcher] " + message);
            _view.ShowFatal(message);
        }

        /// <summary>远端地址：主地址和备用地址相同（以后接 CDN 时把备用地址指回服务器）</summary>
        private sealed class RemoteServices : IRemoteServices
        {
            public string Root = "";

            public string GetRemoteMainURL(string fileName) => $"{Root}/{fileName}";

            public string GetRemoteFallbackURL(string fileName) => $"{Root}/{fileName}";
        }
    }
}
