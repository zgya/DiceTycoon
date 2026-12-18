using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Core;
using DiceTycoon.Launcher;
using HybridCLR.Commands;
using HybridCLR.HotUpdate;
using HybridCLR.Settings;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using YooAsset;
using YooAsset.Editor;
using HybridSettingsUtil = HybridCLR.SettingsUtil;

namespace DiceTycoon.Client.Editor
{
    /// <summary>
    /// 热更新打包（docs/HotUpdate.md）。HybridCLR 负责代码，YooAsset 负责资源（含热更新 DLL）。
    ///   - 程序集：DiceTycoon.Launcher 是 AOT（安装包内）；DiceTycoon.Shared、DiceTycoon.Client 是热更新程序集。
    ///   - 资源包 DefaultPackage：Boot/Lobby/Game 场景、ConfigBundle、GameRes、热更新 DLL，全部按文件名寻址。
    ///   - Build Settings 只有 Launch 场景。
    /// 菜单：
    ///   Tools/HotUpdate/Setup          配置 HybridCLR、YooAsset 收集规则、Launch 场景（Tools/Build UI 也会调用）
    ///   Tools/HotUpdate/Build Hot Update 只出热更新包（代码 + 资源），输出到 Client/Bundles，再用 tools/publish-hotupdate.ps1 发布
    /// 整包由 BuildScript 调用 <see cref="PrepareFullBuild"/>。
    /// </summary>
    public static class HotUpdateBuilder
    {
        private const string Menu = "Tools/HotUpdate/";

        /// <summary>热更新程序集，按加载顺序</summary>
        public static readonly string[] HotUpdateAssemblies = { "DiceTycoon.Shared", "DiceTycoon.Client" };

        private static readonly string[] HotUpdateAsmdefPaths =
        {
            "Packages/com.dicetycoon.shared/DiceTycoon.Shared.asmdef",
            "Assets/Scripts/DiceTycoon.Client.asmdef",
        };

        /// <summary>热更新 DLL 和清单的存放目录（YooAsset 收集为 TextAsset，打包时生成，不进 git）</summary>
        public const string CodeDir = "Assets/HotUpdate/Code";

        public const string LaunchScenePath = AssetPaths.SceneDir + "/" + HotUpdateInfo.LaunchScene + ".unity";
        private const string LauncherConfigPath = "Assets/Resources/" + LauncherConfig.ResourcePath + ".asset";

        /// <summary>资源包里的场景（Launch 不在其中，它在 Build Settings 里）</summary>
        public static readonly string[] BundleScenes = { SceneNames.Boot, SceneNames.Lobby, SceneNames.Game };

        private static string ProjectDir => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        /// <summary>
        /// 安装包的 AOT 快照：Client/HotUpdateBase/&lt;平台&gt;/&lt;bundleVersion&gt;/（**进 git**）。
        /// 整包时保存裁剪后的 AOT DLL 和补充元数据列表；之后出热更新包只依赖它，所以换电脑也能出热更新包。
        /// </summary>
        public static string AotSnapshotDir(BuildTarget target) =>
            Path.Combine(ProjectDir, "HotUpdateBase", target.ToString(), PlayerSettings.bundleVersion);

        /// <summary>快照里的补充元数据程序集列表（每行一个 DLL 文件名）</summary>
        private const string PatchedListFile = "patched-aot.txt";

        /// <summary>
        /// 快照里记录安装包是否为 Development Build（文件内容 true / false）。
        /// 热更新 DLL 必须和安装包用同样的 development 选项编译，否则加载热更新代码时会崩溃。
        /// </summary>
        private const string DevelopmentFlagFile = "development.txt";

        // ================= 配置 =================

        [MenuItem(Menu + "Setup", priority = 300)]
        public static void Setup()
        {
            ConfigureHybridCLR();
            ConfigureCollector();
            // 每次打包都会调用 Setup：场景已存在就不重建，避免 Launch.unity 无意义的改动
            if (!File.Exists(Path.Combine(ProjectDir, LaunchScenePath))) BuildLaunchScene();
            EnsureLauncherConfig();
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(LaunchScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("[HotUpdate] 配置完成：Build Settings 只有 Launch 场景；热更新程序集 " + string.Join("、", HotUpdateAssemblies));
        }

        private static void ConfigureHybridCLR()
        {
            var settings = HybridCLRSettings.instance;
            settings.enable = true;
            settings.hotUpdateAssemblyDefinitions = HotUpdateAsmdefPaths
                .Select(p => AssetDatabase.LoadAssetAtPath<AssemblyDefinitionAsset>(p) ?? throw new BuildFailedException("找不到 " + p))
                .ToArray();
            settings.hotUpdateAssemblies = Array.Empty<string>();
            HybridCLRSettings.Save();

            // HybridCLR 要求 IL2CPP；Unity 2022 下用“Faster (smaller) builds”开启完全泛型共享，热更新代码里的泛型不用担心缺 AOT 实例
            foreach (var target in new[] { NamedBuildTarget.Android, NamedBuildTarget.iOS })
            {
                PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetIl2CppCodeGeneration(target, UnityEditor.Build.Il2CppCodeGeneration.OptimizeSize);
            }
            // 热更新程序集可能用到 .NET 标准库里任意的类型
            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Android, ApiCompatibilityLevel.NET_Unity_4_8);
        }

        /// <summary>YooAsset 收集规则：每次重建 DefaultPackage，保证和代码一致</summary>
        private static void ConfigureCollector()
        {
            var setting = AssetBundleCollectorSettingData.Setting;
            setting.UniqueBundleName = false;
            var old = setting.Packages.FirstOrDefault(p => p.PackageName == HotUpdateInfo.PackageName);
            if (old != null) setting.Packages.Remove(old);

            var package = AssetBundleCollectorSettingData.CreatePackage(HotUpdateInfo.PackageName);
            package.PackageDesc = "全部热更新内容（Tools/HotUpdate/Setup 生成，不要手改）";
            package.EnableAddressable = true; // 资源名即地址
            package.LocationToLower = false;
            package.SupportExtensionless = true;
            package.IncludeAssetGUID = false;
            package.AutoCollectShaders = true;

            EnsureFolder(CodeDir);
            EnsureFolder(AssetPaths.GameResDir);
            EnsureFolder(AssetPaths.GameDataDir);

            var scenes = AssetBundleCollectorSettingData.CreateGroup(package, "Scenes");
            foreach (var s in BundleScenes)
                AddCollector(scenes, $"{AssetPaths.SceneDir}/{s}.unity", nameof(PackSeparately));
            // 热更新 DLL 和清单一起变，放一个包
            AddCollector(AssetBundleCollectorSettingData.CreateGroup(package, "Code"), CodeDir, nameof(PackDirectory));
            AddCollector(AssetBundleCollectorSettingData.CreateGroup(package, "Config"), AssetPaths.GameDataDir, nameof(PackDirectory));
            // 美术、音频：图集和图集里的图同包（见 PackByAtlas），其余按类别目录分包
            AddCollector(AssetBundleCollectorSettingData.CreateGroup(package, "GameRes"), AssetPaths.GameResDir, nameof(PackByAtlas));
            // 图集文件也显式收集，保证落进和它的图同一个包，不会被拆进别的包造成互相依赖
            if (AssetDatabase.IsValidFolder(PackByAtlas.AtlasDir))
                AddCollector(AssetBundleCollectorSettingData.CreateGroup(package, "Atlases"), PackByAtlas.AtlasDir, nameof(PackByAtlas));

            AssetBundleCollectorSettingData.SaveFile();
        }

        private static void AddCollector(AssetBundleCollectorGroup group, string path, string packRule)
        {
            AssetBundleCollectorSettingData.CreateCollector(group, new AssetBundleCollector
            {
                CollectPath = path,
                CollectorGUID = AssetDatabase.AssetPathToGUID(path),
                CollectorType = ECollectorType.MainAssetCollector,
                AddressRuleName = nameof(AddressByFileName),
                PackRuleName = packRule,
                FilterRuleName = nameof(CollectAll),
            });
        }

        /// <summary>Launch 场景：只有一个相机和挂 Launcher 的物体，界面由 LauncherView 用代码创建</summary>
        [MenuItem(Menu + "Rebuild Launch Scene", priority = 301)]
        public static void BuildLaunchScene()
        {
            var current = EditorSceneManager.GetActiveScene().path;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>();
            cam.tag = "MainCamera";
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color32(0x1E, 0x23, 0x30, 0xFF);
            cam.transform.position = new Vector3(0, 0, -10);
            new GameObject("Launcher").AddComponent<DiceTycoon.Launcher.Launcher>();
            EditorSceneManager.SaveScene(scene, LaunchScenePath);
            if (!string.IsNullOrEmpty(current) && current != LaunchScenePath && File.Exists(current))
                EditorSceneManager.OpenScene(current);
        }

        private static LauncherConfig EnsureLauncherConfig()
        {
            var config = AssetDatabase.LoadAssetAtPath<LauncherConfig>(LauncherConfigPath);
            if (config != null) return config;
            EnsureFolder(Path.GetDirectoryName(LauncherConfigPath)!.Replace('\\', '/'));
            config = ScriptableObject.CreateInstance<LauncherConfig>();
            AssetDatabase.CreateAsset(config, LauncherConfigPath);
            return config;
        }

        // ================= 整包 =================

        /// <summary>
        /// 整包前的准备（BuildScript 调用）：HybridCLR Generate/All → 拷 DLL → 打资源包并复制到 StreamingAssets →
        /// 把内置资源版本写进 LauncherConfig → 保存 AOT 快照。失败抛异常。
        /// </summary>
        public static void PrepareFullBuild(BuildTarget target, bool development)
        {
            EnsureHybridCLRInstalled();
            // HybridCLR 编译热更新 DLL、生成裁剪 AOT DLL 都读这个设置，必须和真正打出的安装包一致
            EditorUserBuildSettings.development = development;
            Setup();
            UIBuilder.BuildConfigBundle();

            // 生成桥接函数、link.xml、AOT 泛型引用，并得到裁剪后的 AOT DLL
            PrebuildCommand.GenerateAll();

            // 保存这次安装包的 AOT 快照（DLL + 补充元数据列表），之后出热更新包都基于它
            var snapshot = AotSnapshotDir(target);
            if (Directory.Exists(snapshot)) Directory.Delete(snapshot, true);
            CopyDirectory(HybridSettingsUtil.GetAssembliesPostIl2CppStripDir(target), snapshot);
            var patched = GeneratedPatchedAotAssemblies().ToList();
            File.WriteAllLines(Path.Combine(snapshot, PatchedListFile), patched);
            File.WriteAllText(Path.Combine(snapshot, DevelopmentFlagFile), development ? "true" : "false");
            CopyCode(target, snapshot, patched);

            var version = NewPackageVersion();
            BuildBundles(target, version, copyToStreamingAssets: true);

            var config = EnsureLauncherConfig();
            config.buildinPackageVersion = version;
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();

            WriteLatest(target, version);
            Debug.Log($"[HotUpdate] 整包资源版本 {version}，AOT 快照 {snapshot}（记得提交进 git）");
        }

        // ================= 热更新包 =================

        [MenuItem(Menu + "Build Hot Update (Android)", priority = 310)]
        private static void BuildHotUpdateMenu()
        {
            try
            {
                BuildHotUpdate(BuildTarget.Android);
                EditorUtility.DisplayDialog("热更新", "热更新包已生成，运行 tools/publish-hotupdate.ps1 发布。", "好");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorUtility.DisplayDialog("热更新", "失败：" + ex.Message, "好");
            }
        }

        /// <summary>
        /// batchmode 入口：Unity.exe -batchmode -quit -projectPath Client -buildTarget Android
        ///   -executeMethod DiceTycoon.Client.Editor.HotUpdateBuilder.BuildHotUpdateBatch -logFile hotupdate.log
        /// </summary>
        public static void BuildHotUpdateBatch()
        {
            var ok = false;
            try
            {
                BuildHotUpdate(EditorUserBuildSettings.activeBuildTarget);
                ok = true;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>
        /// 只出热更新包：编译热更新 DLL → 检查与当前安装包 AOT 的兼容性 → 打资源包（不复制到 StreamingAssets）。
        /// 输出 Client/Bundles/&lt;平台&gt;/DefaultPackage/&lt;版本&gt;/，并写 Client/Bundles/&lt;平台&gt;/latest.json 供发布脚本读取。
        /// </summary>
        public static string BuildHotUpdate(BuildTarget target)
        {
            EnsureHybridCLRInstalled();
            var snapshot = AotSnapshotDir(target);
            var patchedFile = Path.Combine(snapshot, PatchedListFile);
            if (!File.Exists(patchedFile))
                throw new BuildFailedException(
                    $"没有安装包版本 {PlayerSettings.bundleVersion} 的 AOT 快照（{snapshot}）。" +
                    "先 git pull 拿到打整包时提交的快照；如果这个版本还没打过整包，先打整包。热更新只能基于已发布的安装包。");

            var devFile = Path.Combine(snapshot, DevelopmentFlagFile);
            if (!File.Exists(devFile))
                throw new BuildFailedException($"快照 {snapshot} 缺少 {DevelopmentFlagFile}（旧版本快照，不能出热更新包）：请打新整包。");
            var development = File.ReadAllText(devFile).Trim() == "true";

            Setup();
            UIBuilder.BuildConfigBundle();
            // 和安装包同样的 development 选项（不看这台电脑编辑器里的设置）
            EditorUserBuildSettings.development = development;
            CompileDllCommand.CompileDll(target, development);
            CheckAccessMissingMetadata(target, snapshot);
            CopyCode(target, snapshot, File.ReadAllLines(patchedFile).Where(l => l.Trim().Length > 0));

            var version = NewPackageVersion();
            BuildBundles(target, version, copyToStreamingAssets: false);
            WriteLatest(target, version);
            Debug.Log($"[HotUpdate] 热更新包 {version} 完成（安装包版本 {PlayerSettings.bundleVersion}）");
            return version;
        }

        /// <summary>热更新代码引用了安装包里被裁剪掉的类型或函数时，运行时会崩溃：这种改动必须出新安装包</summary>
        private static void CheckAccessMissingMetadata(BuildTarget target, string aotDir)
        {
            var checker = new MissingMetadataChecker(aotDir, HotUpdateAssemblies);
            var dllDir = HybridSettingsUtil.GetHotUpdateDllsOutputDirByTarget(target);
            // Check 返回 true 表示没有缺失
            var missing = HotUpdateAssemblies.Where(a => !checker.Check(Path.Combine(dllDir, a + ".dll"))).ToList();
            if (missing.Count > 0)
                throw new BuildFailedException(
                    $"{string.Join("、", missing)} 用到了安装包里没有的类型或函数（详见上面的日志）。这次改动不能热更新：请提高 bundleVersion 并打整包。");
        }

        // ================= 公共步骤 =================

        /// <summary>把热更新 DLL 和补充元数据用的 AOT DLL（来自快照）拷到 CodeDir（*.dll.bytes），并写清单</summary>
        private static void CopyCode(BuildTarget target, string aotDir, IEnumerable<string> patchedAot)
        {
            var codeDir = Path.Combine(ProjectDir, CodeDir);
            if (Directory.Exists(codeDir))
                foreach (var f in Directory.GetFiles(codeDir, "*.bytes")) File.Delete(f);
            Directory.CreateDirectory(codeDir);

            var dllDir = HybridSettingsUtil.GetHotUpdateDllsOutputDirByTarget(target);
            foreach (var asm in HotUpdateAssemblies)
            {
                var src = Path.Combine(dllDir, asm + ".dll");
                if (!File.Exists(src)) throw new BuildFailedException("没有编译出 " + src);
                File.Copy(src, Path.Combine(codeDir, asm + ".dll.bytes"), true);
            }

            var aot = new List<string>();
            foreach (var dll in patchedAot)
            {
                var src = Path.Combine(aotDir, dll);
                if (!File.Exists(src))
                {
                    Debug.LogWarning($"[HotUpdate] 没有 AOT DLL {src}，跳过补充元数据");
                    continue;
                }
                File.Copy(src, Path.Combine(codeDir, dll + ".bytes"), true);
                aot.Add(dll);
            }

            var manifest = new HotUpdateManifest
            {
                hotUpdate = HotUpdateAssemblies.Select(a => a + ".dll").ToArray(),
                aotMetadata = aot.ToArray(),
            };
            File.WriteAllText(Path.Combine(codeDir, HotUpdateInfo.ManifestAsset + ".json"), JsonUtility.ToJson(manifest, true));
            AssetDatabase.Refresh();
            Debug.Log($"[HotUpdate] 代码：热更新 {string.Join("、", manifest.hotUpdate)}；补充元数据 {aot.Count} 个");
        }

        /// <summary>HybridCLR 生成的 AOTGenericReferences.cs 里的 PatchedAOTAssemblyList（直接解析文本，生成后还没编译也能读）</summary>
        private static IEnumerable<string> GeneratedPatchedAotAssemblies()
        {
            var file = Path.Combine(Application.dataPath, HybridCLRSettings.instance.outputAOTGenericReferenceFile);
            if (!File.Exists(file)) return Array.Empty<string>();
            var text = File.ReadAllText(file);
            var start = text.IndexOf("PatchedAOTAssemblyList", StringComparison.Ordinal);
            if (start < 0) return Array.Empty<string>();
            var end = text.IndexOf("};", start, StringComparison.Ordinal);
            var block = text.Substring(start, (end < 0 ? text.Length : end) - start);
            return Regex.Matches(block, "\"([^\"]+\\.dll)\"").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
        }

        private static void BuildBundles(BuildTarget target, string version, bool copyToStreamingAssets)
        {
            var package = HotUpdateInfo.PackageName;
            var uniqueBundleName = AssetBundleCollectorSettingData.Setting.UniqueBundleName;
            var p = new ScriptableBuildParameters
            {
                BuildOutputRoot = AssetBundleBuilderHelper.GetDefaultBuildOutputRoot(),
                BuildinFileRoot = AssetBundleBuilderHelper.GetStreamingAssetsRoot(),
                BuildPipeline = EBuildPipeline.ScriptableBuildPipeline.ToString(),
                BuildBundleType = (int)EBuildBundleType.AssetBundle,
                BuildTarget = target,
                PackageName = package,
                PackageVersion = version,
                EnableSharePackRule = true,
                VerifyBuildingResult = true,
                FileNameStyle = EFileNameStyle.HashName,
                BuildinFileCopyOption = copyToStreamingAssets ? EBuildinFileCopyOption.ClearAndCopyAll : EBuildinFileCopyOption.None,
                CompressOption = ECompressOption.LZ4,
                UseAssetDependencyDB = true,
                TrackSpriteAtlasDependencies = true,
                BuiltinShadersBundleName = DefaultPackRule.CreateShadersPackRuleResult().GetBundleName(package, uniqueBundleName),
            };
            var result = new ScriptableBuildPipeline().Run(p, true);
            if (!result.Success)
                throw new BuildFailedException($"YooAsset 打包失败（{result.FailedTask}）：{result.ErrorInfo}");
            Debug.Log($"[HotUpdate] 资源包 {version}：{result.OutputPackageDirectory}");
        }

        /// <summary>写 Bundles/&lt;平台&gt;/latest.json：发布脚本据此知道上传哪个目录、放到哪个安装包版本下</summary>
        private static void WriteLatest(BuildTarget target, string version)
        {
            var root = AssetBundleBuilderHelper.GetDefaultBuildOutputRoot();
            var dir = Path.Combine(root, target.ToString());
            Directory.CreateDirectory(dir);
            var json = "{\n" +
                       $"  \"platform\": \"{target}\",\n" +
                       $"  \"appVersion\": \"{PlayerSettings.bundleVersion}\",\n" +
                       $"  \"package\": \"{HotUpdateInfo.PackageName}\",\n" +
                       $"  \"packageVersion\": \"{version}\",\n" +
                       $"  \"protocolVersion\": {DiceTycoon.Shared.Protocol.ProtocolInfo.Version}\n" +
                       "}\n";
            File.WriteAllText(Path.Combine(dir, "latest.json"), json);
        }

        private static string NewPackageVersion() => DateTime.Now.ToString("yyyyMMdd-HHmmss");

        /// <summary>
        /// 命令行安装 HybridCLR（等同菜单 HybridCLR/Installer... 里的“安装”，每台电脑一次，需要 git 和网络）：
        /// Unity.exe -batchmode -quit -projectPath Client -executeMethod DiceTycoon.Client.Editor.HotUpdateBuilder.InstallHybridCLRBatch
        /// </summary>
        public static void InstallHybridCLRBatch()
        {
            var ok = false;
            try
            {
                var installer = new HybridCLR.Installer.InstallerController();
                if (!installer.HasInstalledHybridCLR()) installer.InstallDefaultHybridCLR();
                ok = installer.HasInstalledHybridCLR();
                Debug.Log(ok ? "[HotUpdate] HybridCLR 已安装" : "[HotUpdate] HybridCLR 安装失败，详见日志");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        private static void EnsureHybridCLRInstalled()
        {
            if (!new HybridCLR.Installer.InstallerController().HasInstalledHybridCLR())
                throw new BuildFailedException("HybridCLR 还没安装：先在菜单 HybridCLR/Installer... 里点“安装”（每台电脑一次）");
        }

        private static void CopyDirectory(string src, string dst)
        {
            if (!Directory.Exists(src)) throw new BuildFailedException("目录不存在：" + src);
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            var parent = Path.GetDirectoryName(assetPath)!.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(assetPath));
        }
    }
}
