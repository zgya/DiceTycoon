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
    /// <summary>角色列表中的一项</summary>
    public sealed class CharItemView : MonoBehaviour
    {
        public Button button;
        public ArtImage portrait;
        public Text nameText;
        public Text titleText;
        public GameObject takenMask;
        public Text takenText;
        public GameObject mineFrame;
    }
}
