using DiceTycoon.Client.AssetLoading;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 对局中顶部的玩家栏：头像（带倒计时圆环）、名字、现金（滚动）、总资产、手牌数、Buff 图标、
    /// 托管/掉线/AI 标记、当前回合高亮、破产遮罩。点击打开该玩家的资产详情（选择模式下用来选对手）。
    /// </summary>
    public sealed class PlayerCardView : MonoBehaviour
    {
        public Button button;
        public Image colorBar;
        public ArtImage avatar;
        /// <summary>倒计时圆环（Filled / Radial360）</summary>
        public Image ring;
        public Text nameText;
        public Text cashText;
        public Text assetsText;
        public Text handText;
        public Text statusText;
        public GameObject turnFrame;
        public GameObject aiBadge;
        public GameObject hostedIcon;
        public GameObject offlineIcon;
        public GameObject bankruptMask;
        public Text rankText;
        /// <summary>选择模式下可选时的高亮</summary>
        public GameObject selectGlow;
        public ArtImage[] buffIcons = new ArtImage[4];

        /// <summary>现金滚动时长（秒）</summary>
        public float RollDuration = 0.6f;

        private int _targetCash = int.MinValue;
        private float _shownCash;
        private float _rollSpeed;
        private int _assets = int.MinValue;
        private Color _cashColor;
        private float _flashUntil;

        public int Seat { get; set; } = -1;
        public RectTransform CoinAnchor => (RectTransform)avatar.transform;

        private void Awake()
        {
            _cashColor = cashText.color;
        }

        /// <summary>设置现金：instant 直接跳到目标，否则数字滚动过去</summary>
        public void SetCash(int cash, bool instant = false)
        {
            if (_targetCash == cash && !instant) return;
            if (_targetCash == int.MinValue || instant)
            {
                _targetCash = cash;
                _shownCash = cash;
                cashText.text = Format(cash);
                return;
            }
            // 增加闪黄、减少闪红
            if (cash != _targetCash)
            {
                cashText.color = cash > _targetCash ? UITheme.Highlight : UITheme.Danger;
                _flashUntil = Time.unscaledTime + RollDuration + 0.25f;
            }
            _targetCash = cash;
            _rollSpeed = Mathf.Max(10f, Mathf.Abs(_targetCash - _shownCash) / RollDuration);
        }

        public void SetAssets(int assets)
        {
            if (_assets == assets) return;
            _assets = assets;
            assetsText.text = "资产 " + assets.ToString("N0");
        }

        public void SetBuffIcons(System.Collections.Generic.IList<string> icons)
        {
            for (var i = 0; i < buffIcons.Length; i++)
            {
                var show = icons != null && i < icons.Count;
                if (buffIcons[i].gameObject.activeSelf != show) buffIcons[i].gameObject.SetActive(show);
                if (show) buffIcons[i].SetArt(icons[i]);
            }
        }

        private void Update()
        {
            if (_targetCash != int.MinValue && !Mathf.Approximately(_shownCash, _targetCash))
            {
                _shownCash = Mathf.MoveTowards(_shownCash, _targetCash, _rollSpeed * Time.unscaledDeltaTime);
                cashText.text = Format(Mathf.RoundToInt(_shownCash));
            }
            if (_flashUntil > 0 && Time.unscaledTime >= _flashUntil)
            {
                _flashUntil = 0;
                cashText.color = _cashColor;
            }
        }

        private static string Format(int cash) => "¥ " + cash.ToString("N0");
    }
}
