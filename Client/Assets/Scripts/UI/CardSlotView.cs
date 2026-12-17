using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>手牌区的一张牌：可用时发光并抬高一点，点击查看详情/使用</summary>
    public sealed class CardSlotView : MonoBehaviour
    {
        public Button button;
        public CardFaceView face;
        /// <summary>现在可以使用（轮到自己掷骰前、服务器给了可用）</summary>
        public GameObject usableGlow;
        /// <summary>自动卡 / 现在不能用：角标说明</summary>
        public Text tagText;

        public int InstanceId { get; set; } = -1;
        public string CardId { get; set; }
    }
}
