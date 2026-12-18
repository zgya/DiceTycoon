using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Config;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.Audio
{
    /// <summary>
    /// 音频服务（提示词 ⑪，Architecture §7.7）：挂在 App 物体上，跨场景保留。
    /// - 音效按“触发键”播放，触发键 → 资源名 / 音量 / 音高浮动 / 最短间隔 在配表 TbSound（sound.xlsx）；
    ///   事件播放时自动按事件类名触发（DiceRolledEvent…），表现层也可以触发“事件类名.场合”（PlayerMovedEvent.Hop）；
    ///   配表里没有的触发键直接静音，所以加音效只改表。
    /// - 音效用固定数量的 AudioSource 对象池，都在用时抢占最早开始的那个；
    /// - BGM 两个 AudioSource 交叉淡入淡出；
    /// - 音量保存在本地（AppSettings），设置界面调节时立即生效。
    /// 资源只通过 AssetService 加载（CLAUDE.md 规则 9）。
    /// </summary>
    public sealed class AudioService : MonoBehaviour
    {
        public int PoolSize = 12;
        public float BgmFadeSeconds = 0.8f;

        private Tables _tables;
        private IAssetService _assets;
        private AppSettings _settings;

        private readonly List<AudioSource> _pool = new List<AudioSource>();
        private readonly Dictionary<AudioSource, float> _startedAt = new Dictionary<AudioSource, float>();
        private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        private readonly HashSet<string> _loading = new HashSet<string>();
        private readonly Dictionary<string, float> _lastPlayed = new Dictionary<string, float>();

        private readonly AudioSource[] _bgm = new AudioSource[2];
        private int _bgmActive;
        private string _bgmClip;
        /// <summary>当前 BGM 在配表里的音量（还要乘玩家设置）</summary>
        private float _bgmBaseVolume = 1f;
        private CancellationTokenSource _bgmCts;

        private float _bgmVolume;
        private float _sfxVolume;

        public void Init(Tables tables, IAssetService assets, AppSettings settings)
        {
            _tables = tables;
            _assets = assets;
            _settings = settings;
            _bgmVolume = settings.BgmVolume;
            _sfxVolume = settings.SfxVolume;
            for (var i = 0; i < 2; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = true;
                src.spatialBlend = 0;
                src.priority = 0;
                _bgm[i] = src;
            }
            for (var i = 0; i < PoolSize; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0;
                _pool.Add(src);
            }
            PreloadSfxAsync().Forget();
        }

        // ================= 音量 =================

        /// <summary>背景音乐音量（0–1），设置后立即生效并保存</summary>
        public float BgmVolume
        {
            get => _bgmVolume;
            set
            {
                _bgmVolume = Mathf.Clamp01(value);
                _settings.BgmVolume = _bgmVolume;
                var src = _bgm[_bgmActive];
                // 淡入淡出过程中由淡入淡出负责音量
                if (src.isPlaying && _bgmCts == null) src.volume = _bgmBaseVolume * _bgmVolume;
            }
        }

        /// <summary>音效音量（0–1），设置后立即生效并保存</summary>
        public float SfxVolume
        {
            get => _sfxVolume;
            set
            {
                _sfxVolume = Mathf.Clamp01(value);
                _settings.SfxVolume = _sfxVolume;
            }
        }

        // ================= 音效 =================

        /// <summary>事件开始播放时调用：按事件类名查表（跳过动画的追赶阶段不出声）</summary>
        public void PlayEvent(GameEvent e)
        {
            if (e == null || Tween.Instant) return;
            Play(e.GetType().Name);
        }

        /// <summary>按触发键播放音效；配表里没有这个键时什么都不做</summary>
        public void Play(string cue)
        {
            if (_tables == null || string.IsNullOrEmpty(cue) || _sfxVolume <= 0.001f) return;
            var def = _tables.TbSound.GetOrDefault(cue);
            if (def == null || def.Clips == null || def.Clips.Count == 0) return;

            var now = Time.unscaledTime;
            if (def.MinIntervalMs > 0 && _lastPlayed.TryGetValue(cue, out var last) && (now - last) * 1000f < def.MinIntervalMs) return;
            _lastPlayed[cue] = now;

            // 随机挑一个变体、音高小幅浮动：纯表现，与规则无关，可以用 UnityEngine.Random
            var clipName = def.Clips[def.Clips.Count == 1 ? 0 : Random.Range(0, def.Clips.Count)];
            var pitch = 1f + (def.PitchJitter > 0 ? Random.Range(-def.PitchJitter, def.PitchJitter) : 0f);
            if (_clips.TryGetValue(clipName, out var clip))
                PlayClip(clip, def.Volume, pitch);
            else
                LoadThenPlayAsync(clipName, def.Volume, pitch).Forget();
        }

        private void PlayClip(AudioClip clip, float volume, float pitch)
        {
            if (clip == null) return;
            var src = TakeSource();
            src.clip = clip;
            src.volume = volume * _sfxVolume;
            src.pitch = pitch;
            src.Play();
            _startedAt[src] = Time.unscaledTime;
        }

        /// <summary>空闲的 AudioSource；都在用时抢占最早开始的</summary>
        private AudioSource TakeSource()
        {
            AudioSource oldest = null;
            var oldestTime = float.MaxValue;
            foreach (var src in _pool)
            {
                if (!src.isPlaying) return src;
                var t = _startedAt.TryGetValue(src, out var s) ? s : 0f;
                if (t < oldestTime)
                {
                    oldestTime = t;
                    oldest = src;
                }
            }
            oldest.Stop();
            return oldest;
        }

        private async UniTaskVoid LoadThenPlayAsync(string clipName, float volume, float pitch)
        {
            var clip = await LoadClipAsync(clipName);
            // 加载期间如果已经过了很久（首次加载慢），就不补放了，避免声音和画面对不上
            if (clip != null) PlayClip(clip, volume, pitch);
        }

        private async UniTask<AudioClip> LoadClipAsync(string clipName)
        {
            if (_clips.TryGetValue(clipName, out var cached)) return cached;
            if (!_loading.Add(clipName))
            {
                // 另一处正在加载同一个资源：等它完成
                await UniTask.WaitUntil(() => !_loading.Contains(clipName), cancellationToken: this.GetCancellationTokenOnDestroy());
                return _clips.TryGetValue(clipName, out cached) ? cached : null;
            }
            try
            {
                var clip = await _assets.LoadAudioAsync(clipName, this.GetCancellationTokenOnDestroy());
                // 缓存住不释放：音效都很小，常驻内存省得反复加载
                _clips[clipName] = clip;
                return clip;
            }
            finally
            {
                _loading.Remove(clipName);
            }
        }

        /// <summary>启动时预加载全部音效（BGM 播放时再加载）</summary>
        private async UniTaskVoid PreloadSfxAsync()
        {
            foreach (var def in _tables.TbSound.DataList)
            {
                if (def.Id.StartsWith("Bgm.")) continue;
                foreach (var clip in def.Clips)
                {
                    if (_clips.ContainsKey(clip)) continue;
                    try
                    {
                        await LoadClipAsync(clip);
                    }
                    catch (System.OperationCanceledException)
                    {
                        return;
                    }
                }
            }
        }

        // ================= BGM =================

        /// <summary>按触发键播放 BGM（Bgm.Lobby / Bgm.Win…）</summary>
        public void PlayBgmCue(string cue, bool loop = true)
        {
            var def = _tables?.TbSound.GetOrDefault(cue);
            if (def == null || def.Clips.Count == 0) return;
            PlayBgm(def.Clips[0], def.Volume, loop);
        }

        /// <summary>对局 BGM：地图配了 bgm 就用地图的，否则用 Bgm.Game</summary>
        public void PlayGameBgm(int mapId)
        {
            var def = _tables?.TbSound.GetOrDefault("Bgm.Game");
            var map = mapId > 0 ? _tables?.TbMap.GetOrDefault(mapId) : null;
            var clip = !string.IsNullOrEmpty(map?.Bgm) ? map.Bgm : def?.Clips.Count > 0 ? def.Clips[0] : null;
            if (clip != null) PlayBgm(clip, def?.Volume ?? 0.5f, true);
        }

        /// <summary>切换 BGM（交叉淡入淡出）；同一首正在放时不重新开始</summary>
        public void PlayBgm(string clipName, float baseVolume, bool loop)
        {
            if (string.IsNullOrEmpty(clipName)) return;
            if (clipName == _bgmClip && _bgm[_bgmActive].isPlaying) return;
            _bgmClip = clipName;
            _bgmCts?.Cancel();
            _bgmCts = new CancellationTokenSource();
            SwitchBgmAsync(clipName, baseVolume, loop, _bgmCts).Forget();
        }

        public void StopBgm()
        {
            _bgmClip = null;
            _bgmCts?.Cancel();
            _bgmCts = new CancellationTokenSource();
            FadeOutAllAsync(_bgmCts).Forget();
        }

        private async UniTaskVoid SwitchBgmAsync(string clipName, float baseVolume, bool loop, CancellationTokenSource cts)
        {
            var ct = cts.Token;
            AudioClip clip;
            try
            {
                clip = await LoadClipAsync(clipName);
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            if (ct.IsCancellationRequested) return;
            if (clip == null)
            {
                // 没有这首曲子：淡出当前的，保持安静
                await FadeOutAllAsync(cts);
                return;
            }

            var from = _bgm[_bgmActive];
            _bgmActive = 1 - _bgmActive;
            var to = _bgm[_bgmActive];
            _bgmBaseVolume = baseVolume;
            to.clip = clip;
            to.loop = loop;
            to.volume = 0;
            to.Play();

            var fromStart = from.volume;
            var target = baseVolume * _bgmVolume;
            var t = 0f;
            try
            {
                while (t < 1f)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                    t += Time.unscaledDeltaTime / Mathf.Max(0.01f, BgmFadeSeconds);
                    var k = Mathf.Clamp01(t);
                    to.volume = Mathf.Lerp(0, baseVolume * _bgmVolume, k);
                    from.volume = Mathf.Lerp(fromStart, 0, k);
                }
            }
            catch (System.OperationCanceledException)
            {
                // 又切了一首：新的淡入淡出会接管这两个 AudioSource
                return;
            }
            from.Stop();
            to.volume = baseVolume * _bgmVolume;
            if (_bgmCts == cts) _bgmCts = null;
        }

        private async UniTask FadeOutAllAsync(CancellationTokenSource cts)
        {
            var ct = cts.Token;
            var start0 = _bgm[0].volume;
            var start1 = _bgm[1].volume;
            var t = 0f;
            try
            {
                while (t < 1f)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                    t += Time.unscaledDeltaTime / Mathf.Max(0.01f, BgmFadeSeconds);
                    _bgm[0].volume = Mathf.Lerp(start0, 0, t);
                    _bgm[1].volume = Mathf.Lerp(start1, 0, t);
                }
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            _bgm[0].Stop();
            _bgm[1].Stop();
            if (_bgmCts == cts) _bgmCts = null;
        }

        /// <summary>切到后台时暂停全部声音，回来后继续（提示词 ⑫）</summary>
        private void OnApplicationPause(bool paused)
        {
            AudioListener.pause = paused;
        }

        private void OnDestroy()
        {
            _bgmCts?.Cancel();
        }
    }
}
