using DiceTycoon.Client.AssetLoading;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>结算页的一行：名次奖牌、头像、名字、总资产、现金、备注（破产轮数）、本局数据</summary>
    public sealed class ResultRowView : MonoBehaviour
    {
        public ArtImage medal;
        public Text rankText;
        public ArtImage avatar;
        public Image colorBar;
        public Text nameText;
        public Text assetsText;
        public Text cashText;
        public Text noteText;
        public Text statsText;
        public GameObject meFrame;
    }
}
