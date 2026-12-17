using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Core;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace DiceTycoon.Client.Editor
{
    /// <summary>
    /// 美术同步（提示词 ⑨ 第 2 步）：Art/export → Assets/Resources/GameRes/&lt;类别&gt;/。
    /// 导入参数来自 tools/art_pipeline.py 输出的 Art/export/manifest.json，九宫格边框来自 Art/nineslice.json。
    /// 资源按名字放进 GameRes 后，ArtImage / ArtSprite 运行时就会按名字加载正式图替换纯色占位（见 AssetService），
    /// Prefab 和代码都不用改。GameRes 下的图片由本脚本写入，不要手改（九宫格边框例外：Sprite Editor 调好后用“回写九宫格”）。
    /// </summary>
    public static class ArtSync
    {
        private const string GameResDir = "Assets/Resources/" + ResourcesAssetService.ResourcesRoot;
        private const string AtlasDir = "Assets/Art/Atlases";
        private const string Menu = "Tools/Art/";

        private static string RepoRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        private static string ExportDir => Path.Combine(RepoRoot, "Art", "export");
        private static string ManifestPath => Path.Combine(ExportDir, "manifest.json");
        private static string NineSlicePath => Path.Combine(RepoRoot, "Art", "nineslice.json");
        private static string ClientReportPath => Path.Combine(ExportDir, "client_report.md");

        // ---------------------------------------------------------------- JSON（JsonUtility 不支持字典，所以都是数组）

        [Serializable]
        private sealed class Manifest
        {
            public int version;
            public SpriteEntry[] sprites = Array.Empty<SpriteEntry>();
        }

        [Serializable]
        private sealed class SpriteEntry
        {
            public string name;
            public string path; // 相对 Art/export，如 ui/ui_common_button_01.png
            public int ppu = 100;
            public float[] pivot = { 0.5f, 0.5f };
            public string atlas; // 空 = 不入图集
            public string compress; // astc6 / astc8
            public int maxSize = 2048;
            public bool nineslice;
        }

        [Serializable]
        private sealed class NineSliceFile
        {
            public NineSliceEntry[] borders = Array.Empty<NineSliceEntry>();
        }

        [Serializable]
        private sealed class NineSliceEntry
        {
            public string name;
            public int[] border = new int[4]; // 左、下、右、上（与 Unity spriteBorder 同序）
        }

        // ---------------------------------------------------------------- 菜单

        [MenuItem(Menu + "Sync Art (Art/export → GameRes)", priority = 20)]
        public static void SyncMenu() => Sync(force: false);

        [MenuItem(Menu + "Reapply Import Settings (全部重设导入参数)", priority = 21)]
        public static void ReapplyMenu() => Sync(force: true);

        [MenuItem(Menu + "Write Back 9-Slice Borders (回写九宫格)", priority = 40)]
        public static void WriteBackNineSlice()
        {
            var manifest = LoadManifest();
            if (manifest == null) return;
            var file = LoadNineSlice();
            var map = file.borders.ToDictionary(b => b.name, b => b);
            var changed = 0;
            foreach (var e in manifest.sprites.Where(s => s.nineslice))
            {
                if (!(AssetImporter.GetAtPath(AssetPathOf(e)) is TextureImporter importer)) continue;
                var b = importer.spriteBorder;
                var border = new[] { Mathf.RoundToInt(b.x), Mathf.RoundToInt(b.y), Mathf.RoundToInt(b.z), Mathf.RoundToInt(b.w) };
                if (map.TryGetValue(e.name, out var old) && old.border.SequenceEqual(border)) continue;
                map[e.name] = new NineSliceEntry { name = e.name, border = border };
                changed++;
            }
            SaveNineSlice(map.Values);
            Debug.Log($"[ArtSync] 回写九宫格边框 {changed} 条 → {NineSlicePath}");
        }

        [MenuItem(Menu + "Report Missing Art (缺图报告)", priority = 41)]
        public static void ReportMenu()
        {
            var manifest = LoadManifest();
            if (manifest != null) WriteClientReport(manifest, logSummary: true);
        }

        /// <summary>batchmode 入口：Unity -batchmode -quit -projectPath Client -executeMethod DiceTycoon.Client.Editor.ArtSync.SyncBatch</summary>
        public static void SyncBatch()
        {
            var force = Environment.GetCommandLineArgs().Contains("-artForce");
            if (!Sync(force)) EditorApplication.Exit(1);
        }

        // ---------------------------------------------------------------- 同步

        public static bool Sync(bool force)
        {
            var manifest = LoadManifest();
            if (manifest == null) return false;
            var borders = LoadNineSlice().borders.ToDictionary(b => b.name, b => b.border);

            var copied = new List<SpriteEntry>();
            var removed = 0;
            try
            {
                // 1. 复制有变化的图（按内容比较，导出目录重跑流水线不会引起无谓的重新导入）
                AssetDatabase.StartAssetEditing();
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < manifest.sprites.Length; i++)
                {
                    var e = manifest.sprites[i];
                    EditorUtility.DisplayProgressBar("Art Sync", e.name, 0.4f * i / manifest.sprites.Length);
                    var src = Path.Combine(ExportDir, e.path);
                    var dst = AssetPathOf(e);
                    keep.Add(dst);
                    if (!File.Exists(src))
                    {
                        Debug.LogWarning($"[ArtSync] 清单里有但文件不存在：{src}");
                        continue;
                    }
                    var full = FullPathOf(dst);
                    if (File.Exists(full) && SameContent(src, full)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(full));
                    File.Copy(src, full, true);
                    copied.Add(e);
                }

                // 2. 删掉 GameRes 里清单外的图片（源图删除或改名后）；音频等其他资源不动
                if (Directory.Exists(FullPathOf(GameResDir)))
                {
                    foreach (var file in Directory.GetFiles(FullPathOf(GameResDir), "*.png", SearchOption.AllDirectories))
                    {
                        var asset = ToAssetPath(file);
                        if (keep.Contains(asset)) continue;
                        AssetDatabase.DeleteAsset(asset);
                        removed++;
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            try
            {
                // 3. 导入参数：新复制的图；force 时全部
                var targets = force ? manifest.sprites.ToList() : copied;
                AssetDatabase.StartAssetEditing();
                for (var i = 0; i < targets.Count; i++)
                {
                    var e = targets[i];
                    EditorUtility.DisplayProgressBar("Art Sync", "导入设置 " + e.name, 0.4f + 0.4f * i / Math.Max(1, targets.Count));
                    borders.TryGetValue(e.name, out var border);
                    ApplyImportSettings(e, border);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }

            // 4. 图集（成员按清单重建）
            BuildAtlases(manifest);
            AssetDatabase.SaveAssets();

            // 5. 缺图报告
            var report = WriteClientReport(manifest, logSummary: false);
            Debug.Log($"[ArtSync] 同步完成：清单 {manifest.sprites.Length} 张，复制 {copied.Count} 张，删除 {removed} 张；{report}");
            return true;
        }

        private static void ApplyImportSettings(SpriteEntry e, int[] border)
        {
            var path = AssetPathOf(e);
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
            {
                Debug.LogWarning($"[ArtSync] 不是贴图：{path}");
                return;
            }
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaIsTransparency = true;
            importer.isReadable = false;
            importer.maxTextureSize = e.maxSize;
            importer.textureCompression = TextureImporterCompression.Compressed;

            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMode = (int)SpriteImportMode.Single;
            settings.spritePixelsPerUnit = e.ppu;
            settings.spriteMeshType = SpriteMeshType.FullRect; // 九宫格必须；其余也用矩形，透明区域在图集里很省
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = e.pivot != null && e.pivot.Length == 2 ? new Vector2(e.pivot[0], e.pivot[1]) : new Vector2(0.5f, 0.5f);
            settings.spriteBorder = border != null && border.Length == 4 && e.nineslice
                ? new Vector4(border[0], border[1], border[2], border[3])
                : Vector4.zero;
            importer.SetTextureSettings(settings);

            importer.SetPlatformTextureSettings(new TextureImporterPlatformSettings
            {
                name = "Android",
                overridden = true,
                maxTextureSize = e.maxSize,
                format = e.compress == "astc8" ? TextureImporterFormat.ASTC_8x8 : TextureImporterFormat.ASTC_6x6,
                compressionQuality = 50,
            });
            importer.SaveAndReimport();
        }

        private static void BuildAtlases(Manifest manifest)
        {
            if (EditorSettings.spritePackerMode != SpritePackerMode.SpriteAtlasV2)
                Debug.LogWarning("[ArtSync] 工程的 Sprite Packer 不是 Sprite Atlas V2，图集可能不生效（Project Settings/Editor）");
            Directory.CreateDirectory(FullPathOf(AtlasDir));
            foreach (var group in manifest.sprites.Where(s => !string.IsNullOrEmpty(s.atlas)).GroupBy(s => s.atlas))
            {
                var path = $"{AtlasDir}/atlas_{group.Key}.spriteatlasv2";
                var textures = group.Select(e => AssetDatabase.LoadAssetAtPath<Texture2D>(AssetPathOf(e)))
                    .Where(t => t != null).Cast<UnityEngine.Object>().ToArray();
                // 每次按清单重建成员；.meta 不变，所以 GUID 和导入设置都保留
                var atlas = new SpriteAtlasAsset();
                atlas.Add(textures);
                SpriteAtlasAsset.Save(atlas, path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

                if (AssetImporter.GetAtPath(path) is SpriteAtlasImporter importer)
                {
                    importer.includeInBuild = true;
                    importer.packingSettings = new SpriteAtlasPackingSettings
                    {
                        blockOffset = 1,
                        padding = 4,
                        enableRotation = false, // UI 和九宫格不能旋转
                        enableTightPacking = false, // FullRect 精灵用矩形打包
                        enableAlphaDilation = true,
                    };
                    importer.textureSettings = new SpriteAtlasTextureSettings
                    {
                        readable = false,
                        generateMipMaps = false,
                        sRGB = true,
                        filterMode = FilterMode.Bilinear,
                    };
                    importer.SetPlatformSettings(new TextureImporterPlatformSettings
                    {
                        name = "Android",
                        overridden = true,
                        maxTextureSize = 2048,
                        format = TextureImporterFormat.ASTC_6x6,
                        compressionQuality = 50,
                    });
                    importer.SaveAndReimport();
                }
            }
        }

        // ---------------------------------------------------------------- 缺图报告

        private static readonly Regex ArtNameInYaml = new Regex(@"artName:[ \t]*([a-z0-9_]+)[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex ArtNameInCode = new Regex("\"((?:bg|tile|building|char|card|icon|ui|fx|logo)_[a-z0-9]+_[a-z0-9_]+_[0-9]{2})\"", RegexOptions.Compiled);

        /// <summary>对比“用到的资源名”（配表、Prefab/场景、代码）和清单，写 Art/export/client_report.md</summary>
        private static string WriteClientReport(Manifest manifest, bool logSummary)
        {
            var have = new HashSet<string>(manifest.sprites.Select(s => s.name));
            var used = new Dictionary<string, SortedSet<string>>(); // 名字 → 出处

            void Use(string name, string from)
            {
                if (string.IsNullOrEmpty(name)) return;
                if (!used.TryGetValue(name, out var set)) used[name] = set = new SortedSet<string>();
                set.Add(from);
            }

            CollectFromConfig(Use);
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab t:Scene", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                foreach (Match m in ArtNameInYaml.Matches(File.ReadAllText(FullPathOf(path))))
                    Use(m.Groups[1].Value, Path.GetFileName(path));
            }
            foreach (var file in Directory.GetFiles(Path.Combine(Application.dataPath, "Scripts"), "*.cs", SearchOption.AllDirectories))
            foreach (Match m in ArtNameInCode.Matches(File.ReadAllText(file)))
                Use(m.Groups[1].Value, Path.GetFileName(file));

            var missing = used.Keys.Where(n => !have.Contains(n)).OrderBy(n => n).ToList();
            var unused = have.Where(n => !used.ContainsKey(n)).OrderBy(n => n).ToList();

            var sb = new StringBuilder();
            sb.AppendLine("# 客户端缺图报告").AppendLine();
            sb.AppendLine("由 Unity 菜单 Tools/Art/Sync Art（或 Report Missing Art）生成，不要手改。");
            sb.AppendLine($"客户端用到 {used.Count} 个资源名，已有 {used.Count - missing.Count} 个，缺 {missing.Count} 个；清单里有 {unused.Count} 张图还没被用到。").AppendLine();
            sb.AppendLine("## 用到了但没有图（运行时显示纯色占位）").AppendLine();
            if (missing.Count == 0) sb.AppendLine("没有。");
            foreach (var n in missing) sb.AppendLine($"- `{n}`：{string.Join("、", used[n])}");
            sb.AppendLine().AppendLine("## 有图但还没被用到（等界面接入）").AppendLine();
            if (unused.Count == 0) sb.AppendLine("没有。");
            foreach (var n in unused) sb.AppendLine($"- `{n}`");
            File.WriteAllText(ClientReportPath, sb.ToString(), new UTF8Encoding(false));

            var summary = $"用到 {used.Count} 个资源名，缺图 {missing.Count} 个，未使用 {unused.Count} 张 → Art/export/client_report.md";
            if (logSummary) Debug.Log("[ArtSync] " + summary);
            return summary;
        }

        /// <summary>配表里所有以 Art 结尾的字符串字段；avatarArt 是前缀，拼上表情编号 _01–_04</summary>
        private static void CollectFromConfig(Action<string, string> use)
        {
            DiceTycoon.Config.Tables tables;
            try
            {
                tables = ConfigBundle.LoadFromResources();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[ArtSync] 读不到配表，缺图报告不含配表里的资源名：" + ex.Message);
                return;
            }
            foreach (var tableProp in tables.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var table = tableProp.GetValue(tables);
                if (!(table?.GetType().GetProperty("DataList")?.GetValue(table) is IEnumerable rows)) continue;
                foreach (var row in rows)
                foreach (var f in row.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance)) // Luban 生成的是 readonly 字段
                {
                    // xxxArt（地图、格子、卡牌、角色）和 Icon（技能、Buff）都是资源名
                    if (f.FieldType != typeof(string) || !(f.Name.EndsWith("Art", StringComparison.Ordinal) || f.Name == "Icon")) continue;
                    var value = f.GetValue(row) as string;
                    if (string.IsNullOrEmpty(value)) continue;
                    var from = $"配表 {tableProp.Name}.{f.Name}";
                    if (f.Name == "AvatarArt")
                        for (var i = 1; i <= 4; i++) use($"{value}_{i:00}", from);
                    else
                        use(value, from);
                }
            }
        }

        // ---------------------------------------------------------------- 工具

        private static Manifest LoadManifest()
        {
            if (!File.Exists(ManifestPath))
            {
                const string msg = "找不到 Art/export/manifest.json，请先运行美术流水线：tools/.venv/Scripts/python tools/art_pipeline.py";
                if (Application.isBatchMode) Debug.LogError("[ArtSync] " + msg);
                else EditorUtility.DisplayDialog("Art Sync", msg, "好");
                return null;
            }
            return JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath));
        }

        private static NineSliceFile LoadNineSlice() =>
            File.Exists(NineSlicePath) ? JsonUtility.FromJson<NineSliceFile>(File.ReadAllText(NineSlicePath)) ?? new NineSliceFile() : new NineSliceFile();

        /// <summary>与 tools/art_pipeline.py 写出的格式一致：每条一行，方便看 diff</summary>
        private static void SaveNineSlice(IEnumerable<NineSliceEntry> entries)
        {
            var lines = entries.OrderBy(e => e.name, StringComparer.Ordinal)
                .Select(e => $"    {{\"name\": \"{e.name}\", \"border\": [{string.Join(", ", e.border)}]}}");
            File.WriteAllText(NineSlicePath, "{\n  \"borders\": [\n" + string.Join(",\n", lines) + "\n  ]\n}\n", new UTF8Encoding(false));
        }

        private static string AssetPathOf(SpriteEntry e) => $"{GameResDir}/{e.path}";

        private static string FullPathOf(string assetPath) => Path.GetFullPath(Path.Combine(Application.dataPath, "..", assetPath));

        private static string ToAssetPath(string fullPath)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).Replace('\\', '/').TrimEnd('/') + "/";
            return fullPath.Replace('\\', '/').Replace(root, "");
        }

        private static bool SameContent(string a, string b)
        {
            var fa = new FileInfo(a);
            var fb = new FileInfo(b);
            if (fa.Length != fb.Length) return false;
            using (var sha = SHA1.Create())
            {
                return sha.ComputeHash(File.ReadAllBytes(a)).SequenceEqual(sha.ComputeHash(File.ReadAllBytes(b)));
            }
        }
    }
}
