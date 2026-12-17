using UnityEditor;
using UnityEngine;

namespace DiceTycoon.Client.Editor
{
    /// <summary>
    /// 音频导入参数（提示词 ⑪）：Resources/GameRes/bgm 下的 BGM 流式播放、Vorbis 压缩；
    /// sfx 下的音效加载时解压、ADPCM 压缩（播放零延迟、CPU 开销小）。都转单声道，减小包体。
    /// 只在首次导入或重新导入时生效；改了这里要对音频右键 Reimport。
    /// </summary>
    public sealed class AudioImportSettings : AssetPostprocessor
    {
        private void OnPreprocessAudio()
        {
            var path = assetPath.Replace('\\', '/');
            var isBgm = path.Contains("/GameRes/bgm/");
            var isSfx = path.Contains("/GameRes/sfx/");
            if (!isBgm && !isSfx) return;

            var importer = (AudioImporter)assetImporter;
            importer.forceToMono = true;
            importer.loadInBackground = isBgm;
            var settings = importer.defaultSampleSettings;
            if (isBgm)
            {
                settings.loadType = AudioClipLoadType.Streaming;
                settings.compressionFormat = AudioCompressionFormat.Vorbis;
                settings.quality = 0.6f;
            }
            else
            {
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.ADPCM;
            }
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            importer.defaultSampleSettings = settings;
        }
    }
}
