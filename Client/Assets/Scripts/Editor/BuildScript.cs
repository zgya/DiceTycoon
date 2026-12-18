using System;
using System.IO;
using System.Linq;
using DiceTycoon.Client.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 命令行打包（提示词 ⑫）。类放在全局命名空间，命令行才能写成 BuildScript.BuildAndroidDev：
///   Unity.exe -batchmode -quit -projectPath Client -buildTarget Android -executeMethod BuildScript.BuildAndroidDev -logFile build.log
/// 输出：Client/Builds/Android/DiceTycoon-dev-&lt;版本&gt;.apk（不进 git）。
/// 构建前会执行 HotUpdateBuilder.PrepareFullBuild（HybridCLR Generate/All、打资源包、保存 AOT 快照），
/// 所以第一次打包前要先装好 HybridCLR（菜单 HybridCLR/Installer...）。Prefab 和场景请先用 Tools/Build UI 生成并提交。
/// 只改了热更新程序集或资源时不用打整包：用 Tools/HotUpdate/Build Hot Update（docs/HotUpdate.md）。
/// 环境变量：DT_BUILD_NUMBER 设置 versionCode（默认保持不变）；DT_PROFILER=1 时连接 Profiler。
/// 成功退出码 0，失败 1。
/// </summary>
public static class BuildScript
{
    public const string AndroidPackage = "com.dicetycoon.client";
    private const string OutputDir = "Builds/Android";

    [MenuItem("Tools/Build/Android 开发版 APK", priority = 100)]
    private static void BuildAndroidDevMenu() => BuildAndroid(development: true);

    /// <summary>开发版 APK：IL2CPP、ARM64、Development Build</summary>
    public static void BuildAndroidDev()
    {
        var ok = false;
        try
        {
            ok = BuildAndroid(development: true);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
        }
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }

    private static bool BuildAndroid(bool development)
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android &&
            !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
        {
            Debug.LogError("[Build] 切换到 Android 平台失败：请在 Unity Hub 里给这个版本安装 Android Build Support（含 OpenJDK、SDK & NDK）");
            return false;
        }

        ConfigurePlayer();
        // 热更新：HybridCLR 生成、打资源包（配表、场景、DLL）并复制进 StreamingAssets（docs/HotUpdate.md）
        try
        {
            HotUpdateBuilder.PrepareFullBuild(BuildTarget.Android, development);
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            Debug.LogError("[Build] 热更新准备失败：" + ex.Message);
            return false;
        }
        AssetDatabase.SaveAssets();

        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (scenes.Length == 0)
        {
            Debug.LogError("[Build] Build Settings 里没有场景：先执行 Tools/Build UI");
            return false;
        }

        var options = BuildOptions.None;
        if (development)
        {
            options |= BuildOptions.Development;
            if (Environment.GetEnvironmentVariable("DT_PROFILER") == "1") options |= BuildOptions.ConnectWithProfiler;
        }

        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", OutputDir));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, $"DiceTycoon-{(development ? "dev" : "release")}-{PlayerSettings.bundleVersion}.apk");

        Debug.Log($"[Build] 开始打包 {file}（{scenes.Length} 个场景，{(development ? "开发版" : "正式版")}）");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = file,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = options,
        });
        var s = report.summary;
        if (s.result == BuildResult.Succeeded)
        {
            // summary.totalSize 是未压缩的构建数据总量，安装包大小以实际文件为准
            var apkMb = new FileInfo(file).Length / 1024f / 1024f;
            Debug.Log($"[Build] 成功：{file}（APK {apkMb:0.0} MB，用时 {s.totalTime:mm\\:ss}）");
            return true;
        }
        Debug.LogError($"[Build] 失败：{s.result}，错误 {s.totalErrors} 个，详见日志");
        return false;
    }

    /// <summary>Android 的 Player Settings：都在这里设置，换电脑打包结果也一致</summary>
    private static void ConfigurePlayer()
    {
        var android = NamedBuildTarget.Android;
        PlayerSettings.SetApplicationIdentifier(android, AndroidPackage);
        PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
        // MessagePack（DefaultAot）、Luban 都不依赖反射发射；裁剪用最小级别，避免误删
        PlayerSettings.SetManagedStrippingLevel(android, ManagedStrippingLevel.Minimal);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel24;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
        // 连服务器用 WebSocket：必须有网络权限
        PlayerSettings.Android.forceInternetPermission = true;
        // 画到刘海区域里，界面由 SafeAreaFitter 自己避让
        PlayerSettings.Android.renderOutsideSafeArea = true;
        PlayerSettings.Android.optimizedFramePacing = true;
        PlayerSettings.Android.useCustomKeystore = false; // 开发版用调试签名

        // 只允许横屏（左右两个方向自动旋转）
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToPortrait = false;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;

        // 贴图统一 ASTC（ArtSync 已按图设置 6x6 / 8x8）
        EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
        EditorUserBuildSettings.buildAppBundle = false;

        var build = Environment.GetEnvironmentVariable("DT_BUILD_NUMBER");
        if (int.TryParse(build, out var code) && code > 0) PlayerSettings.Android.bundleVersionCode = code;
    }
}
