using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Board;
using DiceTycoon.Client.UI;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.Presentation
{
    /// <summary>
    /// 玩法事件的表现（提示词⑩）：交租（金币飞行）、金额变化、地产易主、垄断、抽卡翻转、用卡、技能、通用效果飘字、Buff、
    /// 自动变卖、破产出局、托管/掉线、对局结束。
    /// 现金数字的滚动由 HUD 在事件应用后自动完成（PlayerCardView.SetCash），这里只管过程。
    /// 时长尽量控制在配表 animBudgetMs 以内（CardDrawn 1500、RentPaid 1000、EffectApplied 600、PlayerBankrupt 2000）。
    /// </summary>
    public static class PlayPresenters
    {
        public static PresenterSet AddTo(PresenterSet set, PresentationContext c)
        {
            var hud = c.Hud;
            var board = c.Board;
            var tables = c.Tables;

            // ---------------- 金钱 ----------------

            set.Add<RentPaidEvent>(async (e, model, ct) =>
            {
                var tile = board.Tile(e.TileIndex);
                if (tile != null) tile.FlashAsync(GameColors.Seat(e.ToSeat), ct, 0.7f).Forget();
                var note = e.Amount != e.BaseAmount ? $"（原 {e.BaseAmount:N0}）" : "";
                c.Float($"交租 -{e.Amount:N0}{note}", PresentationContext.Loss, c.Above(e.FromSeat), icon: ArtNames.Coin);
                c.Float($"+{e.Amount:N0}", PresentationContext.Gain, c.Above(e.ToSeat, 0.4f), 0.55f);
                c.Mood(e.FromSeat, AvatarMood.Surprised);
                c.Mood(e.ToSeat, AvatarMood.Smug);
                var from = hud.Card(e.FromSeat);
                var to = hud.Card(e.ToSeat);
                if (from != null && to != null && e.Amount > 0)
                    await hud.coins.FlyAsync(from.CoinAnchor, to.CoinAnchor, Mathf.Clamp(e.Amount / 300, 3, 10), 0.55f, ct);
                await Tween.Wait(0.1f, ct);
            });

            set.Add<RentWaivedEvent>(async (e, model, ct) =>
            {
                var source = GameText.SourceName(tables, e.SourceKind, e.SourceId);
                c.Float(string.IsNullOrEmpty(source) ? "免租！" : $"{source}：免租！", PresentationContext.Gain, c.Above(e.FromSeat),
                    icon: GameText.SourceIcon(tables, e.SourceKind, e.SourceId));
                c.Mood(e.FromSeat, AvatarMood.Smug);
                var tile = board.Tile(e.TileIndex);
                if (tile != null) await tile.FlashAsync(PresentationContext.Neutral, ct, 0.5f);
            });

            set.Add<MoneyChangedEvent>((e, model, ct) =>
            {
                // 这些原因已经由对应事件飘过字
                switch (e.Reason)
                {
                    case MoneyReason.StartReward:
                    case MoneyReason.Rent:
                    case MoneyReason.BuyProperty:
                    case MoneyReason.Upgrade:
                        return UniTask.CompletedTask;
                }
                if (e.Delta == 0) return UniTask.CompletedTask;
                var reason = GameText.MoneyReason(e.Reason);
                c.Float((string.IsNullOrEmpty(reason) ? "" : reason + " ") + (e.Delta > 0 ? "+" : "") + e.Delta.ToString("N0"),
                    e.Delta > 0 ? PresentationContext.Gain : PresentationContext.Loss, c.Above(e.Seat, 0.3f));
                if (e.Delta < 0 && e.Reason == MoneyReason.Tax) c.Mood(e.Seat, AvatarMood.Surprised);
                return UniTask.CompletedTask;
            });

            set.Add<AutoSellStartedEvent>(async (e, model, ct) =>
            {
                c.Float($"现金不足！自动变卖（还差 {e.Needed:N0}）", PresentationContext.Loss, c.Above(e.Seat, 0.8f));
                c.Mood(e.Seat, AvatarMood.Crying, 3f);
                await Tween.Wait(0.6f, ct);
            });

            // ---------------- 地产 ----------------

            set.Add<PropertyOwnerChangedEvent>(async (e, model, ct) =>
            {
                var tile = board.Tile(e.TileIndex);
                if (tile == null) return;
                var name = c.Lookup.TileName(e.TileIndex);
                switch (e.Reason)
                {
                    case OwnerChangeReason.ForceBuy:
                        c.Camera.Focus(tile.transform.position, force: false);
                        c.Float($"{name} 被强制收购！", PresentationContext.Loss, tile.transform.position + Vector3.up * 0.9f);
                        if (e.FromSeat.HasValue) c.Mood(e.FromSeat.Value, AvatarMood.Crying);
                        if (e.ToSeat.HasValue) c.Mood(e.ToSeat.Value, AvatarMood.Smug);
                        break;
                    default:
                        c.Float($"卖出 {name}" + (e.Amount > 0 ? $" +{e.Amount:N0}" : ""), PresentationContext.Neutral, tile.transform.position + Vector3.up * 0.7f);
                        break;
                }
                tile.SetOwner(e.ToSeat);
                if (!e.ToSeat.HasValue) tile.SetLevel(0);
                await tile.FlashAsync(e.ToSeat.HasValue ? GameColors.Seat(e.ToSeat.Value) : Color.white, ct, 0.45f);
            });

            set.Add<MonopolyChangedEvent>(async (e, model, ct) =>
            {
                var group = tables.TbColorGroup.GetOrDefault(e.ColorGroupId);
                var groupName = group?.Name ?? "";
                if (c.Lookup.Map != null && c.Lookup.Map.GroupTiles.TryGetValue(e.ColorGroupId, out var tiles))
                    foreach (var t in tiles)
                        board.Tile(t)?.FlashAsync(GameColors.Parse(group?.Color, Color.white), ct, 0.8f).Forget();
                if (e.Gained)
                {
                    c.Sfx("MonopolyChangedEvent.Gained");
                    hud.ShowBanner($"{c.Name(e.Seat)} 垄断了{groupName}色组！");
                    c.Mood(e.Seat, AvatarMood.Smug, 3f);
                    await Tween.Wait(0.8f, ct);
                }
                else
                {
                    c.Float($"失去{groupName}色组垄断", PresentationContext.Loss, c.Above(e.Seat, 0.9f));
                    await Tween.Wait(0.3f, ct);
                }
            });

            // ---------------- 卡牌 ----------------

            set.Add<CardDrawnEvent>(async (e, model, ct) =>
            {
                var pawn = board.Pawn(e.Seat);
                if (pawn != null) c.Camera.Follow(pawn.transform, force: false);
                var def = string.IsNullOrEmpty(e.CardId) ? null : tables.TbCard.GetOrDefault(e.CardId);
                var deck = GameText.DeckName(e.Deck);
                var caption = def == null ? $"{c.Name(e.Seat)} 抽到一张{deck}手牌"
                    : e.ToHand ? $"{c.Name(e.Seat)} 抽到{deck}卡（收入手牌）" : $"{c.Name(e.Seat)} 抽到{deck}卡";
                await hud.cardReveal.RevealAsync(e.Deck, def, caption, ct);
            });

            set.Add<CardDiscardedEvent>(async (e, model, ct) =>
            {
                if (e.Reason != CardDiscardReason.HandFull) return;
                var def = tables.TbCard.GetOrDefault(e.CardId);
                c.Float($"手牌已满，丢弃「{def?.Name ?? "手牌"}」", PresentationContext.Neutral, c.Above(e.Seat, 0.9f));
                await Tween.Wait(0.3f, ct);
            });

            set.Add<CardUsedEvent>(async (e, model, ct) =>
            {
                var def = tables.TbCard.GetOrDefault(e.CardId);
                HighlightTarget(c, e.Args, ct);
                var caption = e.Auto ? $"{c.Name(e.Seat)} 的「{def?.Name}」自动生效" : $"{c.Name(e.Seat)} 使用了「{def?.Name}」" + TargetText(c, e.Args);
                await hud.cardReveal.ShowUsedAsync(def, caption, ct);
            });

            set.Add<DeckReshuffledEvent>((e, model, ct) =>
            {
                hud.ShowBanner($"{GameText.DeckName(e.Deck)}牌堆重新洗牌", 0.5f);
                return UniTask.CompletedTask;
            });

            // ---------------- 技能 / 效果 / Buff ----------------

            set.Add<SkillUsedEvent>(async (e, model, ct) =>
            {
                var skill = tables.TbSkill.GetOrDefault(e.SkillId);
                hud.ShowBanner($"{c.Name(e.Seat)} 发动【{skill?.Name}】" + TargetText(c, e.Args), 0.8f);
                c.Float(skill?.Name ?? "", PresentationContext.Gain, c.Above(e.Seat, 0.8f), icon: skill?.Icon);
                c.Mood(e.Seat, AvatarMood.Smug);
                HighlightTarget(c, e.Args, ct);
                await Tween.Wait(0.7f, ct);
            });

            set.Add<EffectAppliedEvent>(async (e, model, ct) =>
            {
                var text = GameText.Effect(tables, e);
                var icon = GameText.SourceIcon(tables, e.SourceKind, e.SourceId);
                var seat = e.TargetSeats != null && e.TargetSeats.Count > 0 ? e.TargetSeats[0] : e.OwnerSeat ?? -1;
                var pos = seat >= 0 ? c.Above(seat, 0.9f) : e.TileIndex.HasValue ? c.AboveTile(e.TileIndex.Value) : c.Above(0);
                c.Float(text, PresentationContext.Neutral, pos, icon: icon);
                await Tween.Wait(0.4f, ct);
            });

            set.Add<BuffAddedEvent>(async (e, model, ct) =>
            {
                var def = tables.TbBuff.GetOrDefault(e.BuffId);
                var rounds = e.Rounds > 0 ? $"（{e.Rounds} 轮）" : "（本回合）";
                if (e.TileIndex.HasValue)
                {
                    board.Tile(e.TileIndex.Value)?.SetBuffIcon(def?.Icon ?? "");
                    c.Float($"{def?.Name}{rounds}", PresentationContext.Neutral, c.AboveTile(e.TileIndex.Value, 0.9f), icon: def?.Icon);
                }
                else if (e.TargetSeat.HasValue)
                {
                    c.Float($"{def?.Name}{rounds}", PresentationContext.Neutral, c.Above(e.TargetSeat.Value, 1.0f), icon: def?.Icon);
                }
                await Tween.Wait(0.3f, ct);
            });

            // ---------------- 破产 / 状态 / 结束 ----------------

            set.Add<PlayerBankruptEvent>(async (e, model, ct) =>
            {
                var pawn = board.Pawn(e.Seat);
                if (pawn != null) c.Camera.Follow(pawn.transform);
                hud.ShowBanner($"{c.Name(e.Seat)} 破产出局！第 {e.Rank} 名", 1.2f);
                c.Mood(e.Seat, AvatarMood.Crying, 10f);
                if (pawn != null)
                {
                    c.Float("破产", PresentationContext.Loss, pawn.transform.position + Vector3.up * 0.8f, icon: ArtNames.Smoke);
                    if (c.Vfx != null) c.Vfx.BankruptSmoke(pawn.transform.position + Vector3.up * 0.3f);
                    // 抖几下再变灰
                    var basePos = pawn.bodyRoot.localPosition;
                    try
                    {
                        await Tween.Run(0.6f, p =>
                        {
                            if (pawn != null) pawn.bodyRoot.localPosition = basePos + new Vector3(Mathf.Sin(p * 40) * 0.06f * (1 - p), 0, 0);
                        }, Ease.Linear, ct);
                    }
                    finally
                    {
                        if (pawn != null) pawn.bodyRoot.localPosition = basePos;
                    }
                    pawn.SetBankrupt(true);
                }
                var card = hud.Card(e.Seat);
                // 破产遮罩在事件应用后由 HUD 按场面显示
                if (card != null) await Tween.Punch(card.transform, 0.12f, 0.35f, ct);
                await Tween.Wait(0.4f, ct);
            });

            set.Add<HostingChangedEvent>((e, model, ct) =>
            {
                if (e.Seat == c.MySeat) return UniTask.CompletedTask; // 本人有托管提示条
                if (model.Snapshot.Players[e.Seat].IsAI) return UniTask.CompletedTask;
                c.Float(e.Hosted ? "托管中" : "取消托管", PresentationContext.Neutral, c.Above(e.Seat, 0.9f), icon: ArtNames.Trustee);
                return UniTask.CompletedTask;
            });

            set.Add<ConnectionChangedEvent>((e, model, ct) =>
            {
                if (e.Seat == c.MySeat) return UniTask.CompletedTask;
                c.Float(e.Online ? "重新连接" : "掉线了", e.Online ? PresentationContext.Neutral : PresentationContext.Loss, c.Above(e.Seat, 0.9f),
                    icon: e.Online ? null : ArtNames.Offline);
                return UniTask.CompletedTask;
            });

            set.Add<GameOverEvent>(async (e, model, ct) =>
            {
                c.Camera.ShowAll();
                hud.ShowBanner("对局结束", 1f);
                try
                {
                    await Tween.Wait(1.2f, ct);
                }
                finally
                {
                    // 被打断（快照、离开）也要能看到结算
                    c.GameOver?.Invoke(e);
                }
            });

            return set;
        }

        /// <summary>“（对 XX）”“（选择 3 点）”之类的目标说明</summary>
        private static string TargetText(PresentationContext c, TargetArgs args)
        {
            if (args == null) return "";
            if (args.PlayerSeat.HasValue) return $"，目标：{c.Name(args.PlayerSeat.Value)}";
            if (args.TileIndex.HasValue) return $"，目标：{c.Lookup.TileName(args.TileIndex.Value)}";
            if (args.Number.HasValue) return $"，点数 {args.Number}";
            return "";
        }

        private static void HighlightTarget(PresentationContext c, TargetArgs args, System.Threading.CancellationToken ct)
        {
            if (args?.TileIndex is int tile)
            {
                var view = c.Board.Tile(tile);
                if (view != null)
                {
                    c.Camera.Focus(view.transform.position, force: false);
                    view.FlashAsync(PresentationContext.Gain, ct, 0.9f).Forget();
                }
            }
            if (args?.PlayerSeat is int seat)
            {
                var card = c.Hud.Card(seat);
                if (card != null) Tween.Punch(card.transform, 0.1f, 0.3f, ct).Forget();
                c.Hud.SetMood(seat, AvatarMood.Surprised);
            }
        }
    }
}
