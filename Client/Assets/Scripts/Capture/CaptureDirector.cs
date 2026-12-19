#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Client.Scenes;
using DiceTycoon.Client.Services;
using DiceTycoon.Shared.Protocol;
using DiceTycoon.Shared.Rules;
using DiceTycoon.Shared.Rules.AI;
using UnityEditor;
using UnityEngine;

namespace DiceTycoon.Client.Capture
{
    /// <summary>
    /// 自动录制一局（仅编辑器，菜单 Tools/录制/自动录制一局）。
    /// 全程走真实流程：大厅登录 → 匹配（服务器 AI 补位）→ 选角 → 对局 → 结算。
    /// 轮到自己时用 Shared 的 DefaultAgent 选出 Intent 发给服务器（和 BotClient 一样，只做决策，规则仍由服务器执行），
    /// 并且等表现播完再停顿一下才行动，让画面像真人在玩。
    /// 输出到 Client/Recordings/&lt;时间&gt;/：video.mp4（无声）、audio.wav（游戏音效，录制时静音 BGM）、timeline.tsv（事件时间轴）。
    /// </summary>
    public sealed class CaptureDirector : MonoBehaviour
    {
        public const string PrefArmed = "DT.Capture.Armed";
        public const string PrefServer = "DT.Capture.Server";
        public const string PrefSeed = "DT.Capture.Seed";
        public const string DefaultServer = "ws://127.0.0.1:5294/ws";
        private const int Fps = 30;
        /// <summary>保险：最长录制时间</summary>
        private const float MaxSeconds = 40 * 60;

        private VideoRecorder _video;
        private AudioRecorder _audio;
        private StreamWriter _timeline;
        private string _dir;
        private SeededRandom _random;
        private DefaultAgent _agent;
        private long _lastActedSeq;
        private bool _acting;
        private string _savedServer;
        private float _savedBgm = -1;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!EditorPrefs.GetBool(PrefArmed, false)) return;
            // 只录一次：即使中途停止运行，下次也不会自动再录
            EditorPrefs.SetBool(PrefArmed, false);
            var go = new GameObject("CaptureDirector");
            DontDestroyOnLoad(go);
            go.AddComponent<CaptureDirector>();
        }

        private static string FfmpegExe()
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            var dir = Path.Combine(root, "tools/.venv/Lib/site-packages/imageio_ffmpeg/binaries");
            var exe = Directory.Exists(dir) ? Directory.GetFiles(dir, "ffmpeg*.exe").FirstOrDefault() : null;
            if (exe == null) throw new FileNotFoundException("找不到 ffmpeg：请先运行 tools\\.venv\\Scripts\\pip install imageio-ffmpeg");
            return exe;
        }

        private IEnumerator Start()
        {
            Application.runInBackground = true;
            _random = new SeededRandom((ulong)EditorPrefs.GetInt(PrefSeed, Environment.TickCount));
            _dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../Recordings", DateTime.Now.ToString("yyyyMMdd-HHmmss")));
            Directory.CreateDirectory(_dir);

            // 等大厅出现
            LobbyController lobby = null;
            while ((lobby = FindObjectOfType<LobbyController>()) == null) yield return null;
            while (!App.IsInitialized) yield return null;

            // 录制期间：连指定服务器、静音 BGM（成片另配连续的 BGM）
            _savedServer = App.Settings.ServerUrl;
            App.Settings.ServerUrl = EditorPrefs.GetString(PrefServer, DefaultServer);
            _savedBgm = App.Audio.BgmVolume;
            App.Audio.BgmVolume = 0;

            _agent = new DefaultAgent(App.Tables);
            _timeline = new StreamWriter(Path.Combine(_dir, "timeline.tsv"), false, new UTF8Encoding(false)) { AutoFlush = true };
            _timeline.WriteLine("t\tseq\tround\tseat\tevent");
            App.Player.EventStarted += OnEventStarted;

            yield return new WaitForSeconds(1f); // 等大厅图片加载完
            try
            {
                _video = new VideoRecorder(FfmpegExe(), Path.Combine(_dir, "video.mp4"), Fps);
                _audio = new AudioRecorder(Path.Combine(_dir, "audio.wav"));
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                Finish("启动录制失败");
                yield break;
            }
            StartCoroutine(CaptureLoop());
            Mark("录制开始");

            yield return new WaitForSeconds(1.5f);
            if (App.Net.State == NetState.Offline)
            {
                Mark("登录");
                lobby.lobbyPanel.LoginRequested?.Invoke();
            }
            while (App.Net.State != NetState.Online) yield return null;
            yield return new WaitForSeconds(2f);
            if (!App.Session.Active)
            {
                Mark("开始匹配");
                lobby.lobbyPanel.StartMatchRequested?.Invoke(lobby.lobbyPanel.SelectedMapId);
            }
        }

        private IEnumerator CaptureLoop()
        {
            var eof = new WaitForEndOfFrame();
            while (_video != null)
            {
                yield return eof;
                _video?.CaptureFrame();
            }
        }

        private float _charSelectSince = -1;

        private void Update()
        {
            if (_video == null || _finished) return;
            EnsureAudioTap();
            _audio.Flush();

            if (Time.realtimeSinceStartup - (float)_video.StartTime > MaxSeconds)
            {
                Finish("超过最长录制时间");
                return;
            }

            // 选角：面板出现 2.5 秒后选一个没人选的角色
            var match = App.Match;
            if (match.Phase == MatchPhase.CharSelect && match.CharSelect != null && match.MyPick == 0)
            {
                if (_charSelectSince < 0) _charSelectSince = Time.time;
                if (Time.time - _charSelectSince > 2.5f)
                {
                    var free = match.CharSelect.AvailableCharacterIds.Where(id => !match.IsTaken(id)).ToList();
                    var lobby = FindObjectOfType<LobbyController>();
                    if (free.Count > 0 && lobby != null)
                    {
                        var id = free[_random.Next(0, free.Count)];
                        Mark($"选角 {id}");
                        lobby.charSelectPanel.CharacterChosen?.Invoke(id);
                        _charSelectSince = float.MaxValue;
                    }
                }
            }
            else if (match.Phase != MatchPhase.CharSelect) _charSelectSince = -1;

            var model = App.Player.Presented;
            if (model == null || !model.Started || !App.Session.Active) return;
            if (model.IsOver)
            {
                if (_overAt < 0)
                {
                    _overAt = Time.time;
                    Mark("对局结束");
                }
                else if (Time.time - _overAt > 8f) Finish("完成");
                return;
            }
            if (!_acting && !App.Player.InputLocked && model.Pending?.Seat == App.Session.MySeat && model.LastSeq > _lastActedSeq)
                ActAsync(model.LastSeq).Forget();
        }

        private float _overAt = -1;

        /// <summary>像真人一样停顿一下再操作：掷骰快一点，买地/升级让面板多停一会儿</summary>
        private async UniTaskVoid ActAsync(long seq)
        {
            _acting = true;
            try
            {
                var phase = App.Player.Presented.Pending.Phase;
                var think = phase == Phase.PreRoll ? 0.7f : 1.3f;
                await UniTask.Delay(TimeSpan.FromSeconds(think + _random.Next(0, 500) / 1000f));
                var model = App.Player.Presented;
                if (this == null || _finished || model == null || model.LastSeq != seq || App.Player.InputLocked) return;
                var view = model.ToView();
                var intent = _agent.Decide(view, view.State.Pending, _random);
                _lastActedSeq = seq;
                Mark("操作 " + intent.GetType().Name);
                var error = await App.Session.SendIntentAsync(intent);
                if (error != ErrorCode.Ok) Debug.LogWarning($"[Capture] {intent.GetType().Name} 被拒绝：{error}");
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
            finally
            {
                _acting = false;
            }
        }

        private AudioTap _tap;

        private void EnsureAudioTap()
        {
            if (_tap != null) return;
            var listener = FindObjectOfType<AudioListener>();
            if (listener == null) return;
            _tap = listener.GetComponent<AudioTap>();
            if (_tap == null) _tap = listener.gameObject.AddComponent<AudioTap>();
            _tap.Sink = _audio;
        }

        private void OnEventStarted(GameEvent e)
        {
            var snap = App.Player.Presented?.Snapshot;
            Write(e.Seq.ToString(), snap?.Round.ToString() ?? "", snap?.CurrentSeat.ToString() ?? "", e.GetType().Name);
        }

        private void Mark(string text) => Write("", "", "", "# " + text);

        private void Write(string seq, string round, string seat, string text)
        {
            if (_timeline == null) return;
            var t = _video != null ? Time.realtimeSinceStartupAsDouble - _video.StartTime : 0;
            _timeline.WriteLine($"{t:F2}\t{seq}\t{round}\t{seat}\t{text}");
        }

        private void Finish(string reason)
        {
            if (_finished) return;
            _finished = true;
            Mark("结束：" + reason);
            Cleanup();
            Debug.Log($"[Capture] {reason}，输出目录 {_dir}");
            EditorApplication.isPlaying = false;
        }

        private void Cleanup()
        {
            if (App.IsInitialized && App.Player != null) App.Player.EventStarted -= OnEventStarted;
            if (_tap != null) _tap.Sink = null;
            _video?.Dispose();
            _video = null;
            _audio?.Dispose();
            _audio = null;
            _timeline?.Dispose();
            _timeline = null;
            if (_savedServer != null && App.Settings != null) App.Settings.ServerUrl = _savedServer;
            if (_savedBgm >= 0 && App.Audio != null) App.Audio.BgmVolume = _savedBgm;
            _savedServer = null;
            _savedBgm = -1;
        }

        private void OnDestroy()
        {
            // 中途停止运行也要把文件收尾、恢复设置
            _finished = true;
            Cleanup();
        }
    }
}
#endif
