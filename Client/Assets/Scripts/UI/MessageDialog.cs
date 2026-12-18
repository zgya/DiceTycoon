using System;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>错误 / 提示弹窗：标题、内容、确定（可选第二个按钮）</summary>
    public sealed class MessageDialog : UIPanel
    {
        public Text titleText;
        public Text messageText;
        public Button okButton;
        public Text okLabel;
        public Button secondButton;
        public Text secondLabel;

        private Action _onOk;
        private Action _onSecond;

        private void Awake()
        {
            okButton.onClick.AddListener(() =>
            {
                var a = _onOk;
                Hide();
                a?.Invoke();
            });
            secondButton.onClick.AddListener(() =>
            {
                var a = _onSecond;
                Hide();
                a?.Invoke();
            });
        }

        /// <summary>Android 返回键：有第二个按钮（取消 / 继续）时按它，否则按确定</summary>
        public void Back()
        {
            if (secondButton.gameObject.activeSelf) secondButton.onClick.Invoke();
            else okButton.onClick.Invoke();
        }

        public void Open(string title, string message, string ok = "确定", Action onOk = null, string second = null, Action onSecond = null)
        {
            titleText.text = title;
            messageText.text = message;
            okLabel.text = ok;
            _onOk = onOk;
            _onSecond = onSecond;
            var two = !string.IsNullOrEmpty(second);
            secondButton.gameObject.SetActive(two);
            if (two) secondLabel.text = second;
            // 只有一个按钮时居中
            var okRt = (RectTransform)okButton.transform;
            okRt.anchoredPosition = new Vector2(two ? 140 : 0, okRt.anchoredPosition.y);
            transform.SetAsLastSibling();
            Show();
        }
    }
}
