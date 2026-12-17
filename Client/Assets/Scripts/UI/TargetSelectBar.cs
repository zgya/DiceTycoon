using System;
using System.Collections.Generic;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 选择模式的提示条：说明要选什么、候选按钮（地产名 / 对手名 / 点数）、取消。
    /// 候选全部来自服务器（AwaitOptions.CardTargets / SkillTargets），客户端不判断合法性。
    /// 选地产时也可以直接点棋盘上高亮的格子，选对手时也可以点对手的玩家栏。
    /// </summary>
    public sealed class TargetSelectBar : UIPanel
    {
        public Text titleText;
        public Text hintText;
        public RectTransform optionsRoot;
        public Button optionTemplate;
        public Button cancelButton;

        private readonly List<Button> _options = new List<Button>();
        private Action<TargetArgs> _onPick;

        public Action CancelRequested;

        private void Awake()
        {
            optionTemplate.gameObject.SetActive(false);
            cancelButton.onClick.AddListener(() => CancelRequested?.Invoke());
        }

        public void Open(string title, string hint, IList<(string label, TargetArgs args)> options, Action<TargetArgs> onPick)
        {
            titleText.text = title;
            hintText.text = hint;
            _onPick = onPick;
            foreach (var b in _options) Destroy(b.gameObject);
            _options.Clear();
            foreach (var (label, args) in options)
            {
                var b = Instantiate(optionTemplate, optionsRoot);
                b.gameObject.SetActive(true);
                b.GetComponentInChildren<Text>().text = label;
                var a = args;
                b.onClick.AddListener(() => _onPick?.Invoke(a));
                _options.Add(b);
            }
            Show();
        }

        public void SetInteractable(bool on)
        {
            foreach (var b in _options) b.interactable = on;
        }
    }
}
