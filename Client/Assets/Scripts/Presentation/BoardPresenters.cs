using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Board;
using DiceTycoon.Client.UI;
using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.Presentation
{
    /// <summary>
    /// 棋盘相关事件的表现（提示词⑧：开局、回合、骰子、移动、经过起点、金额与地产的简单反馈）。
    /// 时长控制在服务器的动画预算（配表 animBudgetMs）之内，正常情况下不会积压。
    /// 卡牌、技能、租金等完整表现在提示词⑩补充；没有登记的事件不播放动画，只刷新画面。
    /// </summary>
    public static class BoardPresenters
    {
        private static readonly Color Gain = new Color32(0xFF, 0xE0, 0x66, 0xFF);
        private static readonly Color Loss = new Color32(0xFF, 0x7A, 0x7A, 0xFF);

        public static PresenterSet Create(BoardView board, BoardCamera cam, GameHud hud, Tables tables)
        {
            var set = new PresenterSet();

            set.Add<GameStartedEvent>(async (e, model, ct) =>
            {
                board.Build(e.MapId);
                cam.FitBoard(board.Layout.WorldBounds);
                hud.ShowBanner("对局开始");
                await Tween.Wait(0.6f, ct);
            });

            set.Add<RoundStartedEvent>((e, model, ct) =>
            {
                hud.ShowBanner($"第 {e.Round} 轮");
                return UniTask.CompletedTask;
            });

            set.Add<TurnStartedEvent>(async (e, model, ct) =>
            {
                hud.dice.HideImmediate();
                var pawn = board.Pawn(e.Seat);
                if (pawn != null) cam.Follow(pawn.transform);
                await Tween.Wait(0.3f, ct);
            });

            set.Add<TurnSkippedEvent>(async (e, model, ct) =>
            {
                var pawn = board.Pawn(e.Seat);
                if (pawn != null) hud.floatText.Show("拘留中，跳过", Loss, pawn.transform.position);
                await Tween.Wait(0.4f, ct);
            });

            set.Add<DiceRolledEvent>((e, model, ct) => hud.dice.RollAsync(e.Values, e.Fixed, ct));

            set.Add<PlayerMovedEvent>(async (e, model, ct) =>
            {
                var pawn = board.Pawn(e.Seat);
                if (pawn == null) return;
                cam.Follow(pawn.transform, force: false);
                if (e.Kind == MoveKind.Teleport)
                {
                    await pawn.TeleportAsync(board.PawnPosition(e.To, e.Seat), ct);
                }
                else
                {
                    var path = e.Path != null && e.Path.Count > 0 ? (IReadOnlyList<int>)e.Path : new[] { e.To };
                    await pawn.HopAlongAsync(path, i => board.PawnPosition(i, e.Seat), null, ct);
                }
                var tile = board.Tile(e.To);
                if (tile != null) tile.FlashAsync(GameColors.Seat(e.Seat), ct).Forget();
            });

            set.Add<PassedStartEvent>(async (e, model, ct) =>
            {
                var pawn = board.Pawn(e.Seat);
                var pos = pawn != null ? pawn.transform.position : board.TileWorld(0);
                hud.floatText.Show($"经过起点 +{e.Reward:N0}", Gain, pos + Vector3.up * 0.6f);
                await Tween.Wait(0.35f, ct);
            });

            set.Add<MoneyChangedEvent>((e, model, ct) =>
            {
                // 经过起点已经单独飘字
                if (e.Reason == MoneyReason.StartReward || e.Delta == 0) return UniTask.CompletedTask;
                var pawn = board.Pawn(e.Seat);
                if (pawn != null)
                    hud.floatText.Show((e.Delta > 0 ? "+" : "") + e.Delta.ToString("N0"), e.Delta > 0 ? Gain : Loss, pawn.transform.position + Vector3.up * 0.3f);
                return UniTask.CompletedTask;
            });

            set.Add<SentToJailEvent>(async (e, model, ct) =>
            {
                var pawn = board.Pawn(e.Seat);
                if (pawn != null) hud.floatText.Show("进拘留所！", Loss, pawn.transform.position + Vector3.up * 0.6f);
                await Tween.Wait(0.4f, ct);
            });

            set.Add<PropertyBoughtEvent>(async (e, model, ct) =>
            {
                var tile = board.Tile(e.TileIndex);
                if (tile == null) return;
                tile.SetOwner(e.Seat);
                hud.floatText.Show("购入 " + tile.Property?.Name, GameColors.Seat(e.Seat), tile.transform.position + Vector3.up * 0.5f);
                await tile.PunchAsync(ct);
            });

            set.Add<PropertyUpgradedEvent>(async (e, model, ct) =>
            {
                var tile = board.Tile(e.TileIndex);
                if (tile == null) return;
                tile.SetLevel(e.Level);
                hud.floatText.Show($"升到 {e.Level} 级", Gain, tile.transform.position + Vector3.up * 0.8f);
                await tile.PunchAsync(ct);
            });

            set.Add<PlayerBankruptEvent>(async (e, model, ct) =>
            {
                var pawn = board.Pawn(e.Seat);
                if (pawn != null) hud.floatText.Show("破产", Loss, pawn.transform.position + Vector3.up * 0.6f);
                await Tween.Wait(0.8f, ct);
            });

            set.Add<GameOverEvent>((e, model, ct) =>
            {
                cam.ShowAll();
                hud.ShowBanner("对局结束");
                return UniTask.CompletedTask;
            });

            return set;
        }
    }
}
