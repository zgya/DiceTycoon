using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>升级面板里的一行：地名、等级变化、费用、升级按钮</summary>
    public sealed class UpgradeItemView : MonoBehaviour
    {
        public Button button;
        public Image groupChip;
        public Text nameText;
        public Text levelText;
        public Text costText;
        public Text rentText;

        public int TileIndex { get; set; }
    }
}
