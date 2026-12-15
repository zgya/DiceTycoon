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
    /// <summary>地图列表中的一项</summary>
    public sealed class MapItemView : MonoBehaviour
    {
        public Button button;
        public ArtImage thumb;
        public Text nameText;
        public Text descText;
        public GameObject selectedFrame;
    }
}
