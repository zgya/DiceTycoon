#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DiceTycoon.Client.AssetLoading
{
    /// <summary>
    /// 只在编辑器里用：没有经过 Launch 场景（直接运行 Lobby/Game、PlayMode 测试）时，
    /// 按资源名在 GameRes / GameData 目录里找文件，用 AssetDatabase 加载。寻址规则与 YooAsset 一致（文件名去掉扩展名）。
    /// </summary>
    public sealed class EditorAssetService : IAssetService
    {
        private Dictionary<string, string> _paths;
        private readonly HashSet<string> _missing = new HashSet<string>();

        private Dictionary<string, string> Paths
        {
            get
            {
                if (_paths != null) return _paths;
                _paths = new Dictionary<string, string>();
                foreach (var guid in AssetDatabase.FindAssets("", new[] { AssetPaths.GameResDir, AssetPaths.GameDataDir }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (AssetDatabase.IsValidFolder(path)) continue;
                    _paths[Path.GetFileNameWithoutExtension(path)] = path;
                }
                return _paths;
            }
        }

        public UniTask<Sprite> LoadSpriteAsync(string name, CancellationToken ct = default) => UniTask.FromResult(Load<Sprite>(name, true));

        public UniTask<AudioClip> LoadAudioAsync(string name, CancellationToken ct = default) => UniTask.FromResult(Load<AudioClip>(name, true));

        public void Release(string name) { }

        public T LoadPersistent<T>(string name) where T : Object => Load<T>(name, false);

        private T Load<T>(string name, bool checkName) where T : Object
        {
            if (string.IsNullOrEmpty(name) || _missing.Contains(name)) return null;
            if (checkName && !AssetNames.IsValid(name)) Debug.LogWarning($"[Asset] 资源名不符合命名规则：{name}");
            var asset = Paths.TryGetValue(name, out var path) ? AssetDatabase.LoadAssetAtPath<T>(path) : null;
            if (asset == null && _missing.Add(name)) Debug.Log($"[Asset] 未找到 {typeof(T).Name} {name}，使用占位");
            return asset;
        }

        public UniTask LoadSceneAsync(string name)
        {
            var op = EditorSceneManager.LoadSceneAsyncInPlayMode($"{AssetPaths.SceneDir}/{name}.unity", new LoadSceneParameters(LoadSceneMode.Single));
            return op.ToUniTask();
        }
    }
}
#endif
