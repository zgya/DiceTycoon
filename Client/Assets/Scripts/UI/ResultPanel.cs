using System;
using System.Collections.Generic;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Board;
using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 结算页：排名（奖牌、头像、总资产、现金、破产轮数）、本局数据、再来一局 / 返回大厅。
    /// 排名来自服务器的 GameOverEvent；断线后从快照恢复时没有该事件，按快照里的名次显示。
    /// </summary>
    public sealed class ResultPanel : UIPanel
    {
        public CanvasGroup group;
        public RectTransform card;
        public Text titleText;
        public Text subtitleText;
        public ResultRowView[] rows = new ResultRowView[3];
        public Text noteText;
        public Button replayButton;
        public Button lobbyButton;
        /// <summary>收起结算页看棋盘</summary>
        public Button viewBoardButton;
        public Button reopenButton;

        public Action ReplayRequested;
        public Action LobbyRequested;

        private void Awake()
        {
            replayButton.onClick.AddListener(() => ReplayRequested?.Invoke());
            lobbyButton.onClick.AddListener(() => LobbyRequested?.Invoke());
            viewBoardButton.onClick.AddListener(() =>
            {
                group.alpha = 0;
                group.blocksRaycasts = false;
                reopenButton.gameObject.SetActive(true);
            });
            reopenButton.onClick.AddListener(() =>
            {
                group.alpha = 1;
                group.blocksRaycasts = true;
                reopenButton.gameObject.SetActive(false);
            });
        }

        public void Open(Tables tables, ClientGame model, GameOverEvent over, GameStats stats, int[] assets)
        {
            var snap = model.Snapshot;
            var me = model.ViewerSeat;
            var rankings = new List<RankEntry>();
            if (over?.Rankings != null) rankings.AddRange(over.Rankings);
            else
            {
                // 没有 GameOver 事件（快照恢复）：按快照的名次，资产用展示公式
                foreach (var p in snap.Players)
                    rankings.Add(new RankEntry
                    {
                        Seat = p.Seat, Rank = p.Rank ?? 0, Cash = p.Cash,
                        TotalAssets = assets != null && p.Seat < assets.Length ? assets[p.Seat] : p.Cash,
                    });
                rankings.Sort((a, b) => a.Rank.CompareTo(b.Rank));
            }

            var myRank = rankings.Find(r => r.Seat == me)?.Rank ?? 0;
            titleText.text = myRank == 1 ? "大获全胜！" : myRank > 0 ? $"第 {myRank} 名" : "对局结束";
            var rounds = over?.TotalRounds > 0 ? over.TotalRounds : Math.Max(stats?.Rounds ?? 0, snap.Round);
            subtitleText.text = (over?.Reason == GameOverReason.LastSurvivor ? "对手全部破产" : over != null ? "达到轮数上限" : "") +
                                $"　共 {rounds} 轮";

            for (var i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var show = i < rankings.Count;
                row.gameObject.SetActive(show);
                if (!show) continue;
                var r = rankings[i];
                var p = snap.Players.Find(x => x.Seat == r.Seat);
                var character = p != null ? tables.TbCharacter.GetOrDefault(p.CharacterId) : null;
                row.medal.gameObject.SetActive(ArtNames.Medal(r.Rank) != null);
                row.medal.SetArt(ArtNames.Medal(r.Rank), r.Rank == 1 ? UITheme.Highlight : UITheme.TextDim);
                row.rankText.text = r.Rank > 0 ? r.Rank.ToString() : "-";
                var bankrupt = r.BankruptRound.HasValue || (p?.Bankrupt ?? false);
                row.avatar.SetArt(ArtNames.Avatar(character?.AvatarArt, r.Rank == 1 ? AvatarMood.Smug : bankrupt ? AvatarMood.Crying : AvatarMood.Happy),
                    GameColors.Seat(r.Seat));
                row.colorBar.color = GameColors.Seat(r.Seat);
                row.nameText.text = (p?.Nickname ?? "玩家") + (r.Seat == me ? "（我）" : "") + (p != null && p.IsAI ? " [AI]" : "");
                row.assetsText.text = "总资产 " + r.TotalAssets.ToString("N0");
                row.cashText.text = "现金 " + r.Cash.ToString("N0");
                row.noteText.text = r.BankruptRound.HasValue ? $"第 {r.BankruptRound} 轮破产" : bankrupt ? "已破产" : "";
                row.meFrame.SetActive(r.Seat == me);
                var s = stats != null && r.Seat < stats.Players.Count ? stats.Players[r.Seat] : null;
                row.statsText.text = s == null ? "" :
                    $"买地 {s.PropertiesBought}　升级 {s.Upgrades}　收租 {s.RentReceived:N0}　交租 {s.RentPaid:N0}　" +
                    $"抽卡 {s.CardsDrawn}　用卡 {s.CardsUsed}　过起点 {s.PassedStart}　现金峰值 {s.MaxCash:N0}";
            }
            noteText.text = stats != null && stats.Partial ? "中途重连过，本局数据可能不完整" : "";

            group.alpha = 1;
            group.blocksRaycasts = true;
            reopenButton.gameObject.SetActive(false);
            card.localScale = Vector3.one;
            Show();
        }
    }
}
