#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace DiceTycoon.Client.Capture
{
    /// <summary>
    /// 录屏（仅编辑器）：每帧把 Game 视图抓进 RenderTexture，异步回读后写进 ffmpeg 的标准输入，编码成 H.264。
    /// 按真实时间对齐到固定帧率：渲染快就丢帧、慢就重复上一帧，所以视频节奏与实际游玩一致。
    /// 声音由 AudioTap 另外写成 wav，最后再和视频合并。
    /// </summary>
    public sealed class VideoRecorder : IDisposable
    {
        public int Fps { get; }
        public int Width { get; }
        public int Height { get; }
        public string VideoPath { get; }
        public long FramesWritten => Interlocked.Read(ref _framesWritten);
        /// <summary>录制开始的真实时间（Time.realtimeSinceStartupAsDouble）</summary>
        public double StartTime { get; }

        private readonly Process _ffmpeg;
        private readonly Stream _stdin;
        private readonly RenderTexture _rt;
        private readonly Thread _writer;
        private readonly BlockingCollection<(byte[] data, int repeat)> _queue = new BlockingCollection<(byte[], int)>(120);
        private readonly StringBuilder _log = new StringBuilder();
        /// <summary>已经请求回读（含重复）到的帧序号，主线程使用</summary>
        private long _framesRequested;
        private long _framesWritten;
        private int _pending;
        private bool _closed;

        public VideoRecorder(string ffmpegExe, string videoPath, int fps)
        {
            Fps = fps;
            Width = Screen.width & ~1;
            Height = Screen.height & ~1;
            VideoPath = videoPath;
            _rt = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);

            // 屏幕抓图在 DX11 下是上下颠倒的，交给 ffmpeg 翻转
            var flip = SystemInfo.graphicsUVStartsAtTop ? "vflip," : "";
            var args = $"-y -loglevel warning -f rawvideo -pix_fmt rgba -s {Screen.width}x{Screen.height} -r {fps} -i - " +
                       $"-vf \"{flip}crop={Width}:{Height}:0:0\" -c:v libx264 -preset veryfast -crf 16 -pix_fmt yuv420p \"{videoPath}\"";
            _ffmpeg = new Process
            {
                StartInfo = new ProcessStartInfo(ffmpegExe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardError = true,
                },
            };
            _ffmpeg.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_log) _log.AppendLine(e.Data); };
            _ffmpeg.Start();
            _ffmpeg.BeginErrorReadLine();
            _stdin = _ffmpeg.StandardInput.BaseStream;
            StartTime = Time.realtimeSinceStartupAsDouble;
            _writer = new Thread(WriteLoop) { IsBackground = true, Name = "VideoRecorder" };
            _writer.Start();
            Debug.Log($"[Capture] 开始录像 {Screen.width}x{Screen.height}@{fps} → {videoPath}");
        }

        /// <summary>在 WaitForEndOfFrame 之后调用：抓取当前画面</summary>
        public void CaptureFrame()
        {
            if (_closed) return;
            if (Screen.width != _rt.width || Screen.height != _rt.height)
            {
                Debug.LogWarning("[Capture] Game 视图尺寸变了，本帧跳过（录制中请不要改 Game 视图分辨率）");
                return;
            }
            var target = (long)((Time.realtimeSinceStartupAsDouble - StartTime) * Fps) + 1;
            var repeat = (int)(target - _framesRequested);
            if (repeat <= 0) return;           // 渲染比帧率快：这一帧不需要
            if (_queue.Count + _pending > 90) return; // 编码跟不上：跳过，下一帧会补上重复帧
            _framesRequested = target;

            ScreenCapture.CaptureScreenshotIntoRenderTexture(_rt);
            Interlocked.Increment(ref _pending);
            AsyncGPUReadback.Request(_rt, 0, TextureFormat.RGBA32, req =>
            {
                Interlocked.Decrement(ref _pending);
                if (_closed || req.hasError) return;
                var bytes = req.GetData<byte>().ToArray();
                _queue.Add((bytes, repeat));
            });
        }

        private void WriteLoop()
        {
            try
            {
                foreach (var (data, repeat) in _queue.GetConsumingEnumerable())
                {
                    for (var i = 0; i < repeat; i++)
                    {
                        _stdin.Write(data, 0, data.Length);
                        Interlocked.Increment(ref _framesWritten);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("[Capture] 写入 ffmpeg 失败：" + ex.Message + "\n" + _log);
            }
        }

        /// <summary>结束录制，等 ffmpeg 写完文件</summary>
        public void Dispose()
        {
            if (_closed) return;
            AsyncGPUReadback.WaitAllRequests();
            _closed = true;
            _queue.CompleteAdding();
            _writer.Join(30000);
            try { _stdin.Close(); } catch { /* ffmpeg 已退出 */ }
            if (!_ffmpeg.WaitForExit(60000)) _ffmpeg.Kill();
            _rt.Release();
            UnityEngine.Object.Destroy(_rt);
            lock (_log)
                if (_log.Length > 0) Debug.LogWarning("[Capture] ffmpeg 输出：\n" + _log);
            Debug.Log($"[Capture] 录像结束，共 {FramesWritten} 帧（{FramesWritten / (double)Fps:F1} 秒）→ {VideoPath}");
        }
    }
}
#endif
