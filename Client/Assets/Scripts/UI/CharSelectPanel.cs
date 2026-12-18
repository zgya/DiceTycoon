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
    /// <summary>选角：倒计时、角色列表（已被选的置灰）、三名玩家（AI 带标识）</summary>
    public sealed class CharSelectPanel : UIPanel
    {
        public Text countdownText;
        /// <summary>倒计时圆章（数字叠在上面）；选角结束后隐藏，换成“即将开始”图</summary>
        public GameObject countdownBadge;
        public GameObject startingImage;
        public Text hintText;
        public Text noticeText;
        public RectTransform charList;
        public CharItemView charTemplate;
        public PlayerSlotView[] playerSlots = new PlayerSlotView[3];

        public Action<int> CharacterChosen;

        private readonly List<(int id, CharItemView view)> _chars = new List<(int, CharItemView)>();
        private string _builtForMatch;
        private bool _requesting;

        private void Awake()
        {
            charTemplate.gameObject.SetActive(false);
        }

        public void SetRequesting(bool value) => _requesting = value;

        private void Update()
        {
            if (!App.IsInitialized) return;
            var m = App.Match;
            if (m.Found == null) return;
            if (_builtForMatch != m.Found.MatchId && m.CharSelect != null) BuildCharacters();
            Refresh();
        }

        private void BuildCharacters()
        {
            var m = App.Match;
            _builtForMatch = m.Found.MatchId;
            foreach (var c in _chars) Destroy(c.view.gameObject);
            _chars.Clear();
            foreach (var id in m.CharSelect.AvailableCharacterIds)
            {
                var def = App.Tables.TbCharacter.GetOrDefault(id);
                if (def == null) continue;
                var view = Instantiate(charTemplate, charList);
                view.name = "Char_" + id;
                view.gameObject.SetActive(true);
                view.nameText.text = def.Name;
                view.titleText.text = def.Title;
                view.portrait.SetArt(def.PortraitArt, Placeholder.ColorFor(def.PortraitArt));
                view.button.onClick.AddListener(() => CharacterChosen?.Invoke(id));
                _chars.Add((id, view));
            }
        }

        private void Refresh()
        {
            var m = App.Match;
            var mine = m.MyPick;
            var done = m.Phase == MatchPhase.Starting;

            // 倒计时
            var remain = Mathf.CeilToInt(m.CharSelectRemainingSeconds);
            countdownText.text = done || m.CharSelect == null ? "" : remain.ToString();
            if (countdownBadge != null) countdownBadge.SetActive(!done && m.CharSelect != null);
            if (startingImage != null) startingImage.SetActive(done);
            hintText.text = done ? "选角结束，正在进入对局…" : mine != 0 ? "已选定，等待其他玩家" : "请选择角色（超时将随机分配）";

            // 角色：被别人选的置灰；自己选的高亮
            foreach (var (id, view) in _chars)
            {
                var takenByOther = false;
                foreach (var kv in m.Picks)
                    if (kv.Value == id && kv.Key != m.MySeat) takenByOther = true;
                view.takenMask.SetActive(takenByOther);
                view.mineFrame.SetActive(id == mine);
                view.button.interactable = !done && !_requesting && mine == 0 && !takenByOther;
            }

            // 玩家
            var players = m.Found.Players;
            var anyAi = false;
            for (var i = 0; i < playerSlots.Length; i++)
            {
                var slot = playerSlots[i];
                var p = players != null ? players.Find(x => x.Seat == i) : null;
                slot.gameObject.SetActive(p != null);
                if (p == null) continue;
                anyAi |= p.IsAI;
                slot.nameText.text = p.Nickname + (p.Seat == m.MySeat ? "（我）" : "");
                slot.aiBadge.SetActive(p.IsAI);
                slot.meFrame.SetActive(p.Seat == m.MySeat);
                if (m.Picks.TryGetValue(p.Seat, out var cid))
                {
                    var def = App.Tables.TbCharacter.GetOrDefault(cid);
                    slot.charText.text = def != null ? def.Name : "?";
                    // 还没选角色时不显示头像（不要灰色方块）
                    slot.avatar.SetArt(ArtNames.Avatar(def?.AvatarArt), def == null ? Color.clear : Placeholder.ColorFor(def.AvatarArt));
                }
                else
                {
                    slot.charText.text = "选择中…";
                    slot.avatar.SetArt(null, Color.clear);
                }
            }
            noticeText.text = anyAi ? "人数不足，AI 已加入" : "";
        }
    }
}
