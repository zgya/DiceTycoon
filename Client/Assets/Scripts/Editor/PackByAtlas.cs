using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using YooAsset.Editor;

namespace DiceTycoon.Client.Editor
{
    /// <summary>
    /// YooAsset 分包规则：图集和图集里的图打进同一个包（包名即图集名，例如 atlas_board），其余按所在目录分包。
    /// 图集贴图和它的 Sprite 分在不同包时，两个包会互相依赖；卸载时贴图所在的包被卸掉、另一个包还在，
    /// 再次使用这些 Sprite 就显示不出来（例如第二局的地块图）。所以图集必须和它的图同包。
    /// </summary>
    [DisplayName("资源包名: 所属图集（不属于图集则按父目录）")]
    public sealed class PackByAtlas : IPackRule
    {
        public const string AtlasDir = "Assets/Art/Atlases";

        private static readonly Regex GuidPattern = new Regex(@"guid: ([0-9a-f]{32})");

        PackRuleResult IPackRule.GetPackRuleResult(PackRuleData data)
        {
            var path = data.AssetPath.Replace('\\', '/');
            var atlas = FindAtlas(path);
            var bundle = atlas ?? Path.GetDirectoryName(path);
            return new PackRuleResult(bundle, DefaultPackRule.AssetBundleFileExtension);
        }

        /// <summary>资源所属图集名（图集文件本身也算），不属于任何图集返回 null</summary>
        private static string FindAtlas(string assetPath)
        {
            if (!Directory.Exists(AtlasDir)) return null;
            foreach (var file in Directory.GetFiles(AtlasDir, "*.spriteatlas*"))
            {
                if (file.EndsWith(".meta")) continue;
                var atlasPath = file.Replace('\\', '/');
                var name = Path.GetFileNameWithoutExtension(atlasPath);
                if (atlasPath == assetPath) return name;
                foreach (var packable in Packables(atlasPath))
                {
                    if (packable == assetPath) return name;
                    if (AssetDatabase.IsValidFolder(packable) && assetPath.StartsWith(packable + "/")) return name;
                }
            }
            return null;
        }

        /// <summary>图集 packables 列表里的资源路径（贴图或文件夹）</summary>
        private static IEnumerable<string> Packables(string atlasPath)
        {
            var inPackables = false;
            foreach (var line in File.ReadLines(atlasPath))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("packables:")) { inPackables = true; continue; }
                if (!inPackables) continue;
                if (!trimmed.StartsWith("- ")) yield break;
                var m = GuidPattern.Match(trimmed);
                if (!m.Success) continue;
                var p = AssetDatabase.GUIDToAssetPath(m.Groups[1].Value);
                if (!string.IsNullOrEmpty(p)) yield return p;
            }
        }
    }
}
