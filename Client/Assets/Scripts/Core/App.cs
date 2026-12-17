using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Audio;
using DiceTycoon.Client.Net;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Client.Services;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DiceTycoon.Client.Core
{
    /// <summary>场景名（Tools/Build UI 生成到 Assets/Scenes/）</summary>
    public static class SceneNames
    {
        public const string Boot = "Boot";
        public const string Lobby = "Lobby";
        public const string Game = "Game";
    }

    /// <summary>
    /// 全局服务。Boot 场景初始化；在编辑器里直接运行 Lobby/Game 场景时也会按需初始化。
    /// 服务挂在一个 DontDestroyOnLoad 的 "App" 物体上，切场景不会丢状态。
    /// </summary>
    public static class App
    {
        public static bool IsInitialized { get; private set; }
        public static AppSettings Settings { get; private set; }
        public static Tables Tables { get; private set; }
        public static NetClient Net { get; private set; }
        public static IAssetService Assets { get; private set; }
        /// <summary>BGM 与音效（配表 TbSound）</summary>
        public static AudioService Audio { get; private set; }
        public static MatchService Match { get; private set; }
        public static GameSession Session { get; private set; }
        /// <summary>对局事件播放器（表现层）：跟随 GameSession，跨场景保留队列</summary>
        public static EventPlayer Player { get; private set; }
        /// <summary>结算页点了“再来一局”：回到大厅后自动用这张地图开始匹配（0 = 不自动）</summary>
        public static int RematchMapId { get; set; }

        public static void EnsureInitialized()
        {
            if (IsInitialized) return;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            Settings = new AppSettings();
            Tables = ConfigBundle.LoadFromResources();
            Assets = new ResourcesAssetService();

            var root = new GameObject("App");
            Object.DontDestroyOnLoad(root);
            Net = root.AddComponent<NetClient>();
            Audio = root.AddComponent<AudioService>();
            Audio.Init(Tables, Assets, Settings);
            Match = new MatchService(Net);
            Session = new GameSession(Net, Tables, Match);
            Player = new EventPlayer(Tables) { ResyncSource = Session.CloneSnapshot };
            // 新对局从空场面开始；重连拿到快照时整体重建；之后的事件依次入队播放
            Session.Entered += () =>
            {
                if (Session.Game != null && !Session.Game.Started) Player.Reset(Session.MySeat);
            };
            Session.Resynced += () => Player.Resync(Session.CloneSnapshot());
            Session.EventsApplied += Player.Enqueue;
            IsInitialized = true;
        }

        /// <summary>用当前设置的服务器地址游客登录</summary>
        public static UniTask<LoginResp> LoginAsGuestAsync(CancellationToken ct = default)
        {
            EnsureInitialized();
            var req = new LoginReq
            {
                DeviceId = Settings.DeviceId,
                ClientVersion = Application.version,
                Nickname = string.IsNullOrEmpty(Settings.Nickname) ? null : Settings.Nickname,
            };
            return Net.ConnectAsync(Settings.ServerUrl, req, ct);
        }

        public static UniTask LoadSceneAsync(string scene)
        {
            return SceneManager.LoadSceneAsync(scene).ToUniTask();
        }

        /// <summary>关闭“进入运行模式时不重新加载域”时，静态状态需要手动清掉</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsInitialized = false;
            Settings = null;
            Tables = null;
            Net = null;
            Assets = null;
            Audio = null;
            Match = null;
            Session = null;
            Player = null;
            RematchMapId = 0;
        }
    }
}
