using System;
using UnityEngine;

namespace DiceTycoon.Client.AssetLoading
{
    /// <summary>
    /// 直接引用的资源清单（名字 → 资源）。放在 Resources/AssetCatalog，可选。
    /// 不方便放进 Resources 目录的资源可以登记在这里；以后换 YooAsset 后废弃。
    /// </summary>
    [CreateAssetMenu(menuName = "DiceTycoon/Asset Catalog", fileName = "AssetCatalog")]
    public sealed class AssetCatalog : ScriptableObject
    {
        public const string ResourcePath = "AssetCatalog";

        [Serializable]
        public sealed class Entry
        {
            public string Name;
            public UnityEngine.Object Asset;
        }

        public Entry[] Entries = Array.Empty<Entry>();
    }
}
