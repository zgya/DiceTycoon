using System;
using UnityEngine;

namespace DiceTycoon.Client.Core
{
    /// <summary>
    /// 本地设置（PlayerPrefs）：服务器地址、设备 ID、昵称、上次选择的地图、音量。
    /// </summary>
    public sealed class AppSettings
    {
        public const int DefaultPort = 5294;
        public const string DefaultServerUrl = "ws://127.0.0.1:5294/ws";

        private const string KeyServer = "dt.server";
        private const string KeyDevice = "dt.device";
        private const string KeyNickname = "dt.nickname";
        private const string KeyMap = "dt.map";
        private const string KeyBgmVolume = "dt.vol.bgm";
        private const string KeySfxVolume = "dt.vol.sfx";

        public string ServerUrl
        {
            get => PlayerPrefs.GetString(KeyServer, DefaultServerUrl);
            set { PlayerPrefs.SetString(KeyServer, NormalizeServerUrl(value) ?? DefaultServerUrl); PlayerPrefs.Save(); }
        }

        /// <summary>游客账号的设备 ID：首次启动时生成，之后不变</summary>
        public string DeviceId
        {
            get
            {
                var id = PlayerPrefs.GetString(KeyDevice, "");
                if (string.IsNullOrEmpty(id))
                {
                    id = "guest-" + Guid.NewGuid().ToString("N");
                    PlayerPrefs.SetString(KeyDevice, id);
                    PlayerPrefs.Save();
                }
                return id;
            }
        }

        /// <summary>首次登录时使用的昵称；空表示由服务器生成</summary>
        public string Nickname
        {
            get => PlayerPrefs.GetString(KeyNickname, "");
            set { PlayerPrefs.SetString(KeyNickname, (value ?? "").Trim()); PlayerPrefs.Save(); }
        }

        public int LastMapId
        {
            get => PlayerPrefs.GetInt(KeyMap, 0);
            set { PlayerPrefs.SetInt(KeyMap, value); PlayerPrefs.Save(); }
        }

        /// <summary>背景音乐音量 0–1</summary>
        public float BgmVolume
        {
            get => Mathf.Clamp01(PlayerPrefs.GetFloat(KeyBgmVolume, 0.7f));
            set { PlayerPrefs.SetFloat(KeyBgmVolume, Mathf.Clamp01(value)); PlayerPrefs.Save(); }
        }

        /// <summary>音效音量 0–1</summary>
        public float SfxVolume
        {
            get => Mathf.Clamp01(PlayerPrefs.GetFloat(KeySfxVolume, 0.9f));
            set { PlayerPrefs.SetFloat(KeySfxVolume, Mathf.Clamp01(value)); PlayerPrefs.Save(); }
        }

        /// <summary>
        /// 把用户输入规范成 WebSocket 地址：
        /// "192.168.1.5" → ws://192.168.1.5:5294/ws；"192.168.1.5:6000" → ws://192.168.1.5:6000/ws；
        /// 完整的 ws:// 或 wss:// 地址原样保留（没有路径时补 /ws）。无法解析时返回 null。
        /// </summary>
        public static string NormalizeServerUrl(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            var s = input.Trim();
            if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) s = "ws://" + s.Substring(7);
            else if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) s = "wss://" + s.Substring(8);
            else if (!s.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
                s = "ws://" + s;

            if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)) return null;
            var b = new UriBuilder(uri);
            // 没写端口时使用默认端口（ws 默认 80 一般不是我们的服务器）
            if (uri.IsDefaultPort && !HasExplicitPort(s)) b.Port = DefaultPort;
            if (string.IsNullOrEmpty(b.Path) || b.Path == "/") b.Path = "/ws";
            return b.Uri.ToString().TrimEnd('/');
        }

        private static bool HasExplicitPort(string url)
        {
            var hostStart = url.IndexOf("://", StringComparison.Ordinal) + 3;
            var pathStart = url.IndexOf('/', hostStart);
            var authority = pathStart < 0 ? url.Substring(hostStart) : url.Substring(hostStart, pathStart - hostStart);
            // IPv6 形如 [::1]:5294
            var close = authority.LastIndexOf(']');
            return authority.IndexOf(':', close + 1) >= 0;
        }
    }
}
