using System;
using System.Collections.Generic;
using DiceTycoon.Config;
using DiceTycoon.Shared.Rules;
using UnityEngine;

namespace DiceTycoon.Client.Core
{
    /// <summary>
    /// 配表数据的引用清单。配表 .bytes 在 Shared 包里（Packages/com.dicetycoon.shared/Data），
    /// 包内资源只有被引用才会打进包体，所以用这个资源统一引用。它在 Assets/GameData/ConfigBundle.asset，
    /// 跟着热更新资源包走（改配表后热更新即可生效）。
    /// 由菜单 Tools/Build UI（或 Tools/Rebuild Config Bundle）生成，不要手改。
    /// </summary>
    [CreateAssetMenu(menuName = "DiceTycoon/Config Bundle", fileName = "ConfigBundle")]
    public sealed class ConfigBundle : ScriptableObject
    {
        /// <summary>资源名（YooAsset 地址）</summary>
        public const string AssetName = "ConfigBundle";
        public const string AssetPath = AssetLoading.AssetPaths.GameDataDir + "/" + AssetName + ".asset";
        public const string SharedDataFolder = "Packages/com.dicetycoon.shared/Data";

        [SerializeField] private TextAsset[] tables = Array.Empty<TextAsset>();

        public TextAsset[] TablesAssets
        {
            get => tables;
            set => tables = value;
        }

        public Tables Load()
        {
            var map = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in tables)
                if (t != null) map[t.name] = t.bytes;
            return ConfigLoader.Load(name =>
            {
                if (map.TryGetValue(name, out var bytes)) return bytes;
                throw new InvalidOperationException($"ConfigBundle 缺少配表 {name}，请执行菜单 Tools/Build UI 重新生成");
            });
        }

        /// <summary>通过资源服务加载配表</summary>
        public static Tables LoadFrom(AssetLoading.IAssetService assets)
        {
            var bundle = assets.LoadPersistent<ConfigBundle>(AssetName);
            if (bundle == null)
                throw new InvalidOperationException($"找不到 {AssetPath}，请执行菜单 Tools/Build UI");
            return bundle.Load();
        }

#if UNITY_EDITOR
        /// <summary>编辑器工具和 PlayMode 测试用：直接从工程里读</summary>
        public static Tables LoadInEditor()
        {
            var bundle = UnityEditor.AssetDatabase.LoadAssetAtPath<ConfigBundle>(AssetPath);
            if (bundle == null)
                throw new InvalidOperationException($"找不到 {AssetPath}，请执行菜单 Tools/Build UI");
            return bundle.Load();
        }
#endif
    }
}
