using DiceTycoon.Client.AssetLoading;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>对局中顶部的玩家信息卡</summary>
    public sealed class PlayerCardView : MonoBehaviour
    {
        public Image colorBar;
        public ArtImage avatar;
        public Text nameText;
        public Text cashText;
        public Text statusText;
        public GameObject turnFrame;
        public GameObject aiBadge;
        public GameObject bankruptMask;

        private int _shownCash = int.MinValue;

        public void SetCash(int cash)
        {
            if (_shownCash == cash) return;
            _shownCash = cash;
            cashText.text = "¥ " + cash.ToString("N0");
        }
    }
}
