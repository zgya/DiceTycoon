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
    /// <summary>选角界面中的一名玩家</summary>
    public sealed class PlayerSlotView : MonoBehaviour
    {
        public ArtImage avatar;
        public Text nameText;
        public Text charText;
        public GameObject aiBadge;
        public GameObject meFrame;
    }
}
