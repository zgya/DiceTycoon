using DiceTycoon.Client.AssetLoading;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 右下角的操作区：掷骰（带倒计时圆环）、角色主动技能（用过则置灰）。
    /// 显示与否、能否点击由 GamePlayUI 按场面决定。
    /// </summary>
    public sealed class ActionPanel : MonoBehaviour
    {
        public Button rollButton;
        /// <summary>掷骰按钮外圈的倒计时（Filled / Radial360）</summary>
        public Image rollRing;
        public Text rollCountdown;

        public Button skillButton;
        public ArtImage skillIcon;
        public Text skillName;
        /// <summary>技能已用过：盖一层灰色 + “已使用”</summary>
        public GameObject skillUsedMask;

        public void SetSkill(string name, string icon, bool used, bool usable)
        {
            skillName.text = name;
            skillIcon.SetArt(icon);
            if (skillUsedMask.activeSelf != used) skillUsedMask.SetActive(used);
            skillButton.interactable = usable;
        }
    }
}
