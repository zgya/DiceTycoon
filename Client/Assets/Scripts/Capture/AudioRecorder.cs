#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.IO;
using UnityEngine;

namespace DiceTycoon.Client.Capture
{
    /// <summary>
    /// 把 AudioListener 的混音写成 16 位 wav（仅编辑器录制用）。
    /// 切场景时 AudioListener 会短暂消失，这段时间按 dspTime 补静音，保证声音和画面不错位。
    /// </summary>
    public sealed class AudioRecorder : IDisposable
    {
        public string WavPath { get; }

        private readonly FileStream _file;
        private readonly BinaryWriter _w;
        private readonly ConcurrentQueue<float[]> _queue = new ConcurrentQueue<float[]>();
        private readonly int _rate;
        private readonly double _dspStart;
        private int _channels = 2;
        private long _frames;
        private bool _closed;

        public AudioRecorder(string wavPath)
        {
            WavPath = wavPath;
            _rate = AudioSettings.outputSampleRate;
            _dspStart = AudioSettings.dspTime;
            _file = new FileStream(wavPath, FileMode.Create, FileAccess.Write);
            _w = new BinaryWriter(_file);
            _w.Write(new byte[44]); // 头部最后再写
        }

        /// <summary>音频线程调用</summary>
        public void Push(float[] data, int channels)
        {
            if (_closed) return;
            _channels = channels;
            _queue.Enqueue((float[])data.Clone());
        }

        /// <summary>主线程每帧调用：把缓冲写入文件</summary>
        public void Flush()
        {
            if (_closed) return;
            while (_queue.TryDequeue(out var buf))
            {
                foreach (var s in buf) _w.Write((short)(Mathf.Clamp(s, -1f, 1f) * short.MaxValue));
                _frames += buf.Length / _channels;
            }
            // 没有 AudioListener 时（切场景）补静音；留 0.2 秒余量给正常的缓冲延迟
            var expected = (long)((AudioSettings.dspTime - _dspStart) * _rate);
            var gap = expected - _frames - _rate / 5;
            if (gap > 0)
            {
                for (long i = 0; i < gap * _channels; i++) _w.Write((short)0);
                _frames += gap;
            }
        }

        public void Dispose()
        {
            if (_closed) return;
            Flush();
            _closed = true;
            var dataBytes = _frames * _channels * 2;
            _w.Seek(0, SeekOrigin.Begin);
            _w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
            _w.Write((int)(36 + dataBytes));
            _w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            _w.Write(16);
            _w.Write((short)1);
            _w.Write((short)_channels);
            _w.Write(_rate);
            _w.Write(_rate * _channels * 2);
            _w.Write((short)(_channels * 2));
            _w.Write((short)16);
            _w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
            _w.Write((int)dataBytes);
            _w.Dispose();
            Debug.Log($"[Capture] 声音 {_frames / (double)_rate:F1} 秒 → {WavPath}");
        }
    }
}
#endif
