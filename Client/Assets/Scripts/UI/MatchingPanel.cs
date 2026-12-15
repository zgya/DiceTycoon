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
    /// <summary>匹配中：已等待秒数、已匹配人数、取消；等满补位时间后提示 AI 已加入</summary>
    public sealed class MatchingPanel : UIPanel
    {
        public Text titleText;
        public Text mapText;
        public Text waitedText;
        public Text countText;
        public Text aiHintText;
        public Button cancelButton;

        public Action CancelRequested;

        private void Awake()
        {
            cancelButton.onClick.AddListener(() => CancelRequested?.Invoke());
        }

        public void SetCancelInteractable(bool value) => cancelButton.interactable = value;

        private void Update()
        {
            if (!App.IsInitialized) return;
            var m = App.Match;
            var map = App.Tables.TbMap.GetOrDefault(m.MapId);
            mapText.text = map != null ? "地图：" + map.Name : "";
            var waited = Mathf.FloorToInt(m.WaitedSeconds);
            waitedText.text = $"已等待 {waited} 秒";
            var players = App.Tables.TbConstant.PlayerCount;
            countText.text = $"已匹配 {Mathf.Min(m.MatchedCount, players)}/{players}";
            var aiDue = m.AiFillDue;
            aiHintText.gameObject.SetActive(aiDue);
            if (aiDue) aiHintText.text = "AI 已加入，即将开始";
            titleText.text = "正在匹配" + new string('.', 1 + (int)(Time.unscaledTime * 2) % 3);
        }
    }
}
