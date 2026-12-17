using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Board;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.Presentation
{
    /// <summary>
    /// 棋盘相关事件的表现：开局（切对局 BGM）、回合、骰子、移动（每跳一格一声）、经过起点、拘留、买地（星星）与升级（光柱）。
    /// 事件类名本身对应的音效由 EventPlayer.EventStarted 自动触发（配表 TbSound），这里只触发“事件类名.场合”。
    /// 时长控制在服务器的动画预算（配表 animBudgetMs）之内，正常情况下不会积压。
    /// 金钱、卡牌、技能、效果、破产、结算的表现在 PlayPresenters。没有登记的事件不播放动画，只刷新画面。
    /// </summary>
    public static class BoardPresenters
    {
        public static PresenterSet Create(PresentationContext c)
        {
            var set = new PresenterSet();
            var board = c.Board;
            var cam = c.Camera;
            var hud = c.Hud;

            set.Add<GameStartedEvent>(async (e, model, ct) =>
            {
                board.Build(e.MapId);
                if (c.Audio != null) c.Audio.PlayGameBgm(e.MapId);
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
                if (e.Seat == c.MySeat)
                {
                    hud.ShowBanner("轮到你了！", 0.5f);
                    c.Sfx("TurnStartedEvent.Mine");
                }
                await Tween.Wait(0.3f, ct);
            });

            set.Add<TurnSkippedEvent>(async (e, model, ct) =>
            {
                c.Float("拘留中，跳过本回合", PresentationContext.Loss, c.Above(e.Seat, 0.3f));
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
                    c.Sfx("PlayerMovedEvent.Teleport");
                    await pawn.TeleportAsync(board.PawnPosition(e.To, e.Seat), ct);
                }
                else
                {
                    var path = e.Path != null && e.Path.Count > 0 ? (IReadOnlyList<int>)e.Path : new[] { e.To };
                    await pawn.HopAlongAsync(path, i => board.PawnPosition(i, e.Seat), _ => c.Sfx("PlayerMovedEvent.Hop"), ct);
                }
                var tile = board.Tile(e.To);
                if (tile != null) tile.FlashAsync(GameColors.Seat(e.Seat), ct).Forget();
            });

            set.Add<PassedStartEvent>(async (e, model, ct) =>
            {
                c.Float($"经过起点 +{e.Reward:N0}", PresentationContext.Gain, c.Above(e.Seat), icon: AssetLoading.ArtNames.Coin);
                c.Mood(e.Seat, AssetLoading.AvatarMood.Happy);
                await Tween.Wait(0.35f, ct);
            });

            set.Add<SentToJailEvent>(async (e, model, ct) =>
            {
                c.Float("进拘留所！", PresentationContext.Loss, c.Above(e.Seat));
                c.Mood(e.Seat, AssetLoading.AvatarMood.Crying, 2.5f);
                await Tween.Wait(0.4f, ct);
            });

            set.Add<ReleasedFromJailEvent>(async (e, model, ct) =>
            {
                c.Float("出拘留所", PresentationContext.Neutral, c.Above(e.Seat));
                await Tween.Wait(0.3f, ct);
            });

            set.Add<PropertyBoughtEvent>(async (e, model, ct) =>
            {
                var tile = board.Tile(e.TileIndex);
                if (tile == null) return;
                tile.SetOwner(e.Seat);
                c.Float($"购入 {c.Lookup.TileName(e.TileIndex)}  -{e.Price:N0}", GameColors.Seat(e.Seat), tile.transform.position + Vector3.up * 0.5f,
                    icon: AssetLoading.ArtNames.Star);
                c.Mood(e.Seat, AssetLoading.AvatarMood.Happy);
                tile.FlashAsync(GameColors.Seat(e.Seat), ct, 0.6f).Forget();
                if (c.Vfx != null) c.Vfx.BuyStars(tile.transform.position + Vector3.up * 0.25f, GameColors.Seat(e.Seat));
                await tile.PunchAsync(ct);
                await Tween.Wait(0.2f, ct);
            });

            set.Add<PropertyUpgradedEvent>(async (e, model, ct) =>
            {
                var tile = board.Tile(e.TileIndex);
                if (tile == null) return;
                cam.Focus(tile.transform.position, force: false);
                tile.SetLevel(e.Level);
                var cost = e.Cost > 0 ? $"  -{e.Cost:N0}" : "（免费）";
                c.Float($"升到 {e.Level} 级{cost}", PresentationContext.Gain, tile.transform.position + Vector3.up * 0.9f, icon: AssetLoading.ArtNames.Sparkle);
                tile.FlashAsync(PresentationContext.Gain, ct, 0.6f).Forget();
                if (c.Vfx != null) c.Vfx.UpgradePillar(tile.transform.position);
                await tile.PunchAsync(ct);
                await Tween.Wait(0.2f, ct);
            });

            set.Add<PropertyDowngradedEvent>(async (e, model, ct) =>
            {
                var tile = board.Tile(e.TileIndex);
                if (tile == null) return;
                tile.SetLevel(e.Level);
                c.Float($"拆除 1 级 +{e.Refund:N0}", PresentationContext.Neutral, tile.transform.position + Vector3.up * 0.8f);
                await tile.PunchAsync(ct);
            });

            return set;
        }
    }
}
