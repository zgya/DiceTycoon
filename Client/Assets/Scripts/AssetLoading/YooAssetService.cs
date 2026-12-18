using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Launcher;
using UnityEngine;
using YooAsset;
using Object = UnityEngine.Object;

namespace DiceTycoon.Client.AssetLoading
{
    /// <summary>资源目录约定（编辑器工具和 EditorAssetService 用）</summary>
    public static class AssetPaths
    {
        /// <summary>美术、音频：Assets/GameRes/&lt;类别&gt;/&lt;资源名&gt;.*（ArtSync、audio_gen.py 写入）</summary>
        public const string GameResDir = "Assets/GameRes";

        /// <summary>启动必需的数据（ConfigBundle）</summary>
        public const string GameDataDir = "Assets/GameData";

        /// <summary>Boot / Lobby / Game 场景</summary>
        public const string SceneDir = "Assets/Scenes";
    }

    /// <summary>
    /// YooAsset 实现：资源名即地址（收集规则 AddressByFileName，见 HotUpdateBuilder）。
    /// 同名资源只加载一次，按引用计数释放句柄；找不到的资源记下来，之后直接返回 null。
    /// </summary>
    public sealed class YooAssetService : IAssetService
    {
        private sealed class Entry
        {
            public AssetHandle Handle;
            public int Refs;
        }

        private readonly ResourcePackage _package;
        private readonly Dictionary<string, Entry> _loaded = new Dictionary<string, Entry>();
        private readonly HashSet<string> _missing = new HashSet<string>();
        private readonly List<AssetHandle> _persistent = new List<AssetHandle>();

        public YooAssetService(ResourcePackage package)
        {
            _package = package;
        }

        /// <summary>启动器已经初始化好资源包时返回它，否则 null</summary>
        public static ResourcePackage ReadyPackage
        {
            get
            {
                if (!YooAssets.Initialized) return null;
                var p = YooAssets.TryGetPackage(HotUpdateInfo.PackageName);
                return p != null && p.InitializeStatus == EOperationStatus.Succeed && p.PackageValid ? p : null;
            }
        }

        public UniTask<Sprite> LoadSpriteAsync(string name, CancellationToken ct = default) => LoadAsync<Sprite>(name, ct);

        public UniTask<AudioClip> LoadAudioAsync(string name, CancellationToken ct = default) => LoadAsync<AudioClip>(name, ct);

        private async UniTask<T> LoadAsync<T>(string name, CancellationToken ct) where T : Object
        {
            if (string.IsNullOrEmpty(name) || _missing.Contains(name)) return null;
            if (!AssetNames.IsValid(name)) Debug.LogWarning($"[Asset] 资源名不符合命名规则：{name}");

            if (!_loaded.TryGetValue(name, out var entry))
            {
                if (!_package.CheckLocationValid(name))
                {
                    if (_missing.Add(name)) Debug.Log($"[Asset] 未找到 {typeof(T).Name} {name}，使用占位");
                    return null;
                }
                entry = new Entry { Handle = _package.LoadAssetAsync<T>(name) };
                _loaded[name] = entry;
            }
            entry.Refs++;

            var handle = entry.Handle;
            if (!handle.IsDone)
            {
                try
                {
                    await UniTask.WaitUntil(() => !handle.IsValid || handle.IsDone, cancellationToken: ct);
                }
                catch
                {
                    Release(name);
                    throw;
                }
            }
            var asset = handle.IsValid ? handle.AssetObject as T : null;
            if (asset == null)
            {
                Debug.LogWarning($"[Asset] 加载 {typeof(T).Name} {name} 失败：{handle.LastError}");
                Release(name);
            }
            return asset;
        }

        public void Release(string name)
        {
            if (string.IsNullOrEmpty(name) || !_loaded.TryGetValue(name, out var entry)) return;
            if (--entry.Refs > 0) return;
            _loaded.Remove(name);
            entry.Handle.Release();
        }

        public T LoadPersistent<T>(string name) where T : Object
        {
            if (!_package.CheckLocationValid(name)) return null;
            var handle = _package.LoadAssetSync<T>(name);
            _persistent.Add(handle);
            return handle.AssetObject as T;
        }

        public async UniTask LoadSceneAsync(string name)
        {
            var handle = _package.LoadSceneAsync(name);
            await UniTask.WaitUntil(() => handle.IsDone);
            if (handle.Status != EOperationStatus.Succeed)
                throw new System.InvalidOperationException($"加载场景 {name} 失败：{handle.LastError}");
            // 切场景后回收不再引用的资源包；等它做完，避免卸载进行中又开始加载同一批资源
            var unload = _package.UnloadUnusedAssetsAsync();
            await UniTask.WaitUntil(() => unload.IsDone);
        }

        /// <summary>当前已加载的资源数（调试用）</summary>
        public int LoadedCount => _loaded.Count;
    }
}
