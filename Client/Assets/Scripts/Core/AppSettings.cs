using System;
using DiceTycoon.Launcher;
using UnityEngine;

namespace DiceTycoon.Client.Core
{
    /// <summary>
    /// 本地设置（PlayerPrefs）：服务器地址、设备 ID、昵称、上次选择的地图、音量。
    /// </summary>
    public sealed class AppSettings
    {
        public const int DefaultPort = ServerAddress.DefaultPort;
        public const string DefaultServerUrl = HotUpdateInfo.DefaultServerUrl;

        // 启动器（Launcher）也读这个键，用来推导热更新地址
        private const string KeyServer = HotUpdateInfo.ServerUrlPrefsKey;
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

        /// <summary>把用户输入规范成 WebSocket 地址（实现在启动器程序集，启动器改服务器地址时也用它）</summary>
        public static string NormalizeServerUrl(string input) => ServerAddress.Normalize(input);
    }
}
