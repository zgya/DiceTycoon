using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Client.Services;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>设置：服务器地址（局域网 IP）、昵称、音乐 / 音效音量（拖动时立即生效，取消则恢复）</summary>
    public sealed class SettingsPanel : UIPanel
    {
        public InputField serverInput;
        public InputField nicknameInput;
        public Text hintText;
        public Button saveButton;
        public Button cancelButton;
        public Button resetButton;
        public Slider bgmSlider;
        public Slider sfxSlider;

        private float _bgmBefore;
        private float _sfxBefore;

        /// <summary>保存后回调（参数：服务器地址是否改变）</summary>
        public Action<bool> Saved;

        private void Awake()
        {
            saveButton.onClick.AddListener(Save);
            cancelButton.onClick.AddListener(Cancel);
            if (bgmSlider != null) bgmSlider.onValueChanged.AddListener(v => App.Audio.BgmVolume = v);
            if (sfxSlider != null)
                sfxSlider.onValueChanged.AddListener(v =>
                {
                    App.Audio.SfxVolume = v;
                    // 边拖边试听
                    App.Audio.Play("Ui.Tap");
                });
            resetButton.onClick.AddListener(() => serverInput.text = AppSettings.DefaultServerUrl);
        }

        public override void Show()
        {
            base.Show();
            serverInput.text = App.Settings.ServerUrl;
            nicknameInput.text = App.Settings.Nickname;
            hintText.text = "填写电脑的局域网 IP，例如 192.168.1.5（默认端口 5294），或完整地址 ws://IP:端口/ws";
            hintText.color = UITheme.TextDim;
            _bgmBefore = App.Audio.BgmVolume;
            _sfxBefore = App.Audio.SfxVolume;
            if (bgmSlider != null) bgmSlider.SetValueWithoutNotify(_bgmBefore);
            if (sfxSlider != null) sfxSlider.SetValueWithoutNotify(_sfxBefore);
        }

        /// <summary>取消：恢复打开时的音量并关闭（也用于 Android 返回键）</summary>
        public void Cancel()
        {
            App.Audio.BgmVolume = _bgmBefore;
            App.Audio.SfxVolume = _sfxBefore;
            Hide();
        }

        private void Save()
        {
            var url = AppSettings.NormalizeServerUrl(serverInput.text);
            if (url == null)
            {
                hintText.text = "地址格式不正确";
                hintText.color = UITheme.Danger;
                return;
            }
            var changed = url != App.Settings.ServerUrl;
            App.Settings.ServerUrl = url;
            App.Settings.Nickname = nicknameInput.text;
            Hide();
            Saved?.Invoke(changed);
        }
    }
}
