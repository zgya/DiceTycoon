using System;
using System.Text;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Client.Services;
using DiceTycoon.Client.UI;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.Scenes
{
    /// <summary>
    /// Game 场景（占位）：显示对局概况。棋盘、EventPlayer、骰子与移动在提示词⑧实现。
    /// </summary>
    public sealed class GameController : MonoBehaviour
    {
        public Text titleText;
        public Text infoText;
        public Button backButton;
        public ToastView toast;

        private bool _dirty = true;
        private bool _lost;

        private void Awake()
        {
            App.EnsureInitialized();
        }

        private void Start()
        {
            backButton.onClick.AddListener(BackToLobby);
            // 已进入对局，匹配/选角状态用完了
            App.Match.Reset();
            App.Session.EventsApplied += OnEvents;
            App.Session.Resynced += OnResynced;
            App.Session.Lost += OnLost;
            if (!App.Session.Active) BackToLobby();
        }

        private void OnDestroy()
        {
            if (!App.IsInitialized) return;
            App.Session.EventsApplied -= OnEvents;
            App.Session.Resynced -= OnResynced;
            App.Session.Lost -= OnLost;
        }

        private void OnEvents(System.Collections.Generic.IReadOnlyList<GameEvent> events) => _dirty = true;

        private void OnResynced()
        {
            _dirty = true;
            toast.Show("已同步对局");
        }

        private void OnLost()
        {
            _lost = true;
            _dirty = true;
            toast.Show("对局已结束（断线期间）", 4f);
        }

        private void Update()
        {
            var session = App.Session;
            var over = _lost || (session.Game?.IsOver ?? false);
            backButton.gameObject.SetActive(over || App.Net.State == NetState.Offline);
            if (!_dirty) return;
            _dirty = false;

            var game = session.Game;
            if (game == null || !game.Started)
            {
                titleText.text = "等待对局开始…";
                infoText.text = "";
                return;
            }
            var snap = game.Snapshot;
            var map = App.Tables.TbMap.GetOrDefault(snap.MapId);
            titleText.text = over ? "对局结束" : $"第 {snap.Round} 轮 · {map?.Name}";
            var sb = new StringBuilder();
            sb.AppendLine($"对局 {snap.GameId}　事件 seq {snap.Seq}　阶段 {snap.Phase}");
            sb.AppendLine();
            foreach (var p in snap.Players)
            {
                var character = App.Tables.TbCharacter.GetOrDefault(p.CharacterId);
                var mark = p.Seat == snap.CurrentSeat ? "▶ " : "　";
                var me = p.Seat == game.ViewerSeat ? "（我）" : "";
                var ai = p.IsAI ? " [AI]" : "";
                var state = p.Bankrupt ? "  已破产" : p.JailTurns > 0 ? $"  拘留 {p.JailTurns} 回合" : "";
                sb.AppendLine($"{mark}{p.Nickname}{me}{ai}　{character?.Name}　现金 {p.Cash}　位置 {p.Position}{state}");
            }
            sb.AppendLine();
            sb.Append("（棋盘与动画将在下一步实现）");
            infoText.text = sb.ToString();
        }

        private void BackToLobby()
        {
            App.Session.Leave();
            App.LoadSceneAsync(SceneNames.Lobby).Forget();
        }
    }
}
