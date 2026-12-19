using DiceTycoon.Client.Capture;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DiceTycoon.Client.Editor
{
    /// <summary>录制宣传素材：自动打一局并录像（见 CaptureDirector）</summary>
    public static class CaptureMenu
    {
        private const string LaunchScene = "Assets/Scenes/Launch.unity";

        [MenuItem("Tools/录制/自动录制一局", priority = 300)]
        private static void RecordOneGame()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("自动录制", "请先停止运行，再点这个菜单。", "好");
                return;
            }
            if (!EditorUtility.DisplayDialog("自动录制一局",
                    "1. 先运行 run-server.bat（本机服务器）\n" +
                    "2. Game 视图分辨率设为 1920x1080\n" +
                    "3. 录制中保持 Unity 窗口在前台，不要操作 Game 视图\n\n" +
                    "将从启动场景开始运行，自动登录、匹配、选角、打完一局，结束后自动停止。\n" +
                    "输出：Client/Recordings/<时间>/",
                    "开始", "取消"))
                return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var launch = AssetDatabase.LoadAssetAtPath<SceneAsset>(LaunchScene);
            if (launch != null) EditorSceneManager.OpenScene(LaunchScene);
            else Debug.LogWarning($"[Capture] 找不到 {LaunchScene}，从当前场景开始运行");
            EditorPrefs.SetBool(CaptureDirector.PrefArmed, true);
            EditorApplication.isPlaying = true;
        }
    }
}
