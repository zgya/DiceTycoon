using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 对局 HUD：玩家卡（现金、当前回合、AI、破产）、轮数、状态行、骰子、飘字、横幅。
    /// 全部按 EventPlayer.Presented（已播放到的场面）显示，而不是最新的服务器状态。
    /// 买地/升级/出牌等操作界面在提示词⑩实现。
    /// </summary>
    public sealed class GameHud : MonoBehaviour
    {
        public Text roundText;
        public Text infoText;
        public Text speedText;
        public PlayerCardView[] playerCards = new PlayerCardView[3];
        public DiceView dice;
        public FloatTextLayer floatText;
        public CanvasGroup banner;
        public Text bannerText;
        public Button backButton;
        public Button overviewButton;

        private void Awake()
        {
            banner.alpha = 0;
        }

        public void Refresh(ClientGame model, Tables tables, EventPlayer player, long serverNowMs)
        {
            var snap = model?.Snapshot;
            if (snap == null)
            {
                roundText.text = "";
                infoText.text = "等待对局开始…";
                foreach (var c in playerCards) c.gameObject.SetActive(false);
                return;
            }

            var map = tables.TbMap.GetOrDefault(snap.MapId);
            roundText.text = snap.Phase == Phase.GameOver ? "对局结束" : $"第 {snap.Round} 轮 · {map?.Name}";

            for (var i = 0; i < playerCards.Length; i++)
            {
                var card = playerCards[i];
                var p = snap.Players.Find(x => x.Seat == i);
                card.gameObject.SetActive(p != null);
                if (p == null) continue;
                var character = tables.TbCharacter.GetOrDefault(p.CharacterId);
                card.colorBar.color = Board.GameColors.Seat(p.Seat);
                card.avatar.SetArt(character?.AvatarArt, Board.GameColors.Seat(p.Seat));
                card.nameText.text = p.Nickname + (p.Seat == model.ViewerSeat ? "（我）" : "");
                card.SetCash(p.Cash);
                card.aiBadge.SetActive(p.IsAI);
                card.bankruptMask.SetActive(p.Bankrupt);
                card.turnFrame.SetActive(snap.Phase != Phase.GameOver && p.Seat == snap.CurrentSeat);
                var status = character?.Name ?? "";
                if (p.JailTurns > 0) status += $" · 拘留 {p.JailTurns}";
                if (p.Hosted) status += " · 托管中";
                if (!p.Online) status += " · 离线";
                card.statusText.text = status;
            }

            infoText.text = Info(model, player, serverNowMs);
            speedText.text = player.Backlog > player.SpeedUpBacklog ? $"追赶中 ×{player.Speed:0.0}（{player.Backlog}）" : "";
        }

        private static string Info(ClientGame model, EventPlayer player, long serverNowMs)
        {
            var snap = model.Snapshot;
            if (snap.Phase == Phase.GameOver) return "对局已结束";
            var pending = snap.Pending;
            if (pending == null) return "";
            var who = snap.Players.Find(x => x.Seat == pending.Seat);
            var remain = pending.DeadlineMs > 0 ? Mathf.Max(0, (pending.DeadlineMs - serverNowMs) / 1000) : 0;
            var countdown = remain > 0 ? $"（{remain} 秒）" : "";
            if (pending.Seat != model.ViewerSeat) return $"等待 {who?.Nickname} {PhaseText(pending.Phase)}{countdown}";
            if (player.InputLocked) return "播放中…";
            return $"轮到你{PhaseText(pending.Phase)}{countdown}　（操作界面将在下一步加入，超时后自动处理）";
        }

        private static string PhaseText(Phase phase)
        {
            switch (phase)
            {
                case Phase.PreRoll: return "掷骰";
                case Phase.AwaitBuy: return "决定是否购买";
                case Phase.Manage: return "经营";
                default: return "操作";
            }
        }

        /// <summary>屏幕中央横幅（例如“第 3 轮”），不阻塞播放</summary>
        public void ShowBanner(string text)
        {
            bannerText.text = text;
            BannerAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid BannerAsync(CancellationToken ct)
        {
            try
            {
                banner.alpha = 0;
                await Tween.Fade(banner, 1, 0.15f, ct);
                await UniTask.Delay(700, DelayType.Realtime, cancellationToken: ct);
                await Tween.Fade(banner, 0, 0.3f, ct);
            }
            catch (System.OperationCanceledException)
            {
            }
        }
    }
}
