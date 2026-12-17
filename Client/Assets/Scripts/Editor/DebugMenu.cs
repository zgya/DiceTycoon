using DiceTycoon.Client.Core;
using UnityEditor;

namespace DiceTycoon.Client.Editor
{
    /// <summary>运行时调试菜单（只在 Play 模式下可用），用于验证断线重连、托管等表现</summary>
    public static class DebugMenu
    {
        private const string Menu = "Tools/Debug/";

        [MenuItem(Menu + "模拟断网 10 秒（重连遮罩 → 自动恢复）", priority = 100)]
        private static void Outage10() => App.Net.DebugSimulateOutage(10);

        [MenuItem(Menu + "模拟断网 10 秒（重连遮罩 → 自动恢复）", true)]
        [MenuItem(Menu + "模拟断网 130 秒（超过席位保留时间）", true)]
        private static bool CanOutage() => EditorApplication.isPlaying && App.Net != null && App.Net.IsOnline;

        [MenuItem(Menu + "模拟断网 130 秒（超过席位保留时间）", priority = 101)]
        private static void Outage130() => App.Net.DebugSimulateOutage(130);
    }
}
