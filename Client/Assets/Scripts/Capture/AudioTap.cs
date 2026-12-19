#if UNITY_EDITOR
using UnityEngine;

namespace DiceTycoon.Client.Capture
{
    /// <summary>挂在 AudioListener 上，把最终混音交给 AudioRecorder（仅编辑器录制用）</summary>
    public sealed class AudioTap : MonoBehaviour
    {
        public AudioRecorder Sink;

        private void OnAudioFilterRead(float[] data, int channels)
        {
            Sink?.Push(data, channels);
        }
    }
}
#endif
