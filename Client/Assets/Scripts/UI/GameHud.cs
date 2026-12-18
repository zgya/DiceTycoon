using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Board;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>
    /// 对局 HUD：顶部 3 个玩家栏（头像 + 倒计时圆环、现金滚动、总资产、托管/掉线）、轮数、牌堆、状态行、骰子、飘字、横幅，
    /// 以及操作界面（掷骰/技能、购买、升级、手牌、选择模式）和弹窗（格子/玩家详情、结算、托管条、重连遮罩、错误弹窗）。
    /// 全部按 EventPlayer.Presented（已播放到的场面）显示；交互逻辑在 GamePlayUI。
    /// </summary>
    public sealed class GameHud : MonoBehaviour
    {
        [Header("顶部")]
        public Text roundText;
        public Text deckText;
        public Text speedText;
        public PlayerCardView[] playerCards = new PlayerCardView[3];
        public Button overviewButton;

        [Header("底部")]
        public Text infoText;
        public DiceView dice;
        public ActionPanel actions;
        public HandBar hand;

        [Header("表现")]
        public FloatTextLayer floatText;
        public CoinFlyLayer coins;
        public CardRevealView cardReveal;
        public CanvasGroup banner;
        public Text bannerText;

        [Header("操作面板")]
        public BuyPanel buyPanel;
        public UpgradePanel upgradePanel;
        public TargetSelectBar targetBar;

        [Header("弹窗")]
        public TileInfoPopup tileInfo;
        public PlayerInfoPopup playerInfo;
        public ResultPanel result;
        public HostingBar hostingBar;
        public ReconnectOverlay reconnect;
        public MessageDialog dialog;
        public Button backButton;

        private readonly float[] _moodUntil = new float[4];
        private readonly AvatarMood[] _mood = new AvatarMood[4];
        private CancellationTokenSource _bannerCts;

        /// <summary>各座位的总资产（场面变化时由 GameController 更新）</summary>
        public int[] Assets { get; set; }

        /// <summary>当前的倒计时圆环比例（1 = 刚开始）</summary>
        public float CountdownFraction { get; private set; }

        private void Awake()
        {
            banner.alpha = 0;
        }

        public PlayerCardView Card(int seat) => seat >= 0 && seat < playerCards.Length ? playerCards[seat] : null;

        /// <summary>临时换头像表情（例如收租得意、交租惊讶），seconds 后恢复</summary>
        public void SetMood(int seat, AvatarMood mood, float seconds = 2f)
        {
            if (seat < 0 || seat >= _mood.Length) return;
            _mood[seat] = mood;
            _moodUntil[seat] = Time.unscaledTime + seconds;
        }

        // 上次刷新时的输入：文字只在这些变化时重建，避免每帧拼字符串产生 GC（提示词 ⑫）
        private ClientGame _shownModel;
        private long _shownSeq = long.MinValue;
        private int[] _shownAssets;
        private int _shownBacklog = -1;
        private readonly AvatarMood[] _shownMood = new AvatarMood[4];

        /// <summary>
        /// 每帧调用：倒计时圆环、现金滚动、头像表情每帧更新；其余文字只在场面（seq）或总资产变化时重建。
        /// </summary>
        public void Refresh(ClientGame model, Tables tables, EventPlayer player, long serverNowMs, bool cashInstant)
        {
            var snap = model?.Snapshot;
            if (snap == null)
            {
                if (_shownSeq != -1)
                {
                    _shownSeq = -1;
                    _shownModel = null;
                    roundText.text = "";
                    deckText.text = "";
                    infoText.text = "等待对局开始…";
                    foreach (var c in playerCards) c.gameObject.SetActive(false);
                }
                CountdownFraction = 0;
                return;
            }

            var full = model != _shownModel || model.LastSeq != _shownSeq || Assets != _shownAssets;
            if (full)
            {
                _shownModel = model;
                _shownSeq = model.LastSeq;
                _shownAssets = Assets;
                var map = tables.TbMap.GetOrDefault(snap.MapId);
                roundText.text = snap.Phase == Phase.GameOver ? "对局结束" : $"第 {snap.Round}/{tables.TbConstant.MaxRounds} 轮 · {map?.Name}";
                deckText.text = $"机会 {snap.ChanceDeckCount}　命运 {snap.FateDeckCount}";
            }

            var pending = snap.Pending;
            var turnMs = Mathf.Max(1, tables.TbConstant.TurnTimeoutSec) * 1000f;
            CountdownFraction = pending != null && pending.DeadlineMs > 0 ? Mathf.Clamp01((pending.DeadlineMs - serverNowMs) / turnMs) : 0;

            for (var i = 0; i < playerCards.Length; i++)
            {
                var card = playerCards[i];
                var p = PlayerAt(snap, i);
                if (card.gameObject.activeSelf != (p != null)) card.gameObject.SetActive(p != null);
                if (p == null) continue;
                var character = tables.TbCharacter.GetOrDefault(p.CharacterId);
                if (full)
                {
                    card.Seat = p.Seat;
                    card.colorBar.color = GameColors.Seat(p.Seat);
                    card.nameText.text = p.Nickname + (p.Seat == model.ViewerSeat ? "（我）" : "");
                    if (Assets != null && p.Seat < Assets.Length) card.SetAssets(Assets[p.Seat]);
                    card.handText.text = $"手牌 {p.HandCount}";
                    card.aiBadge.SetActive(p.IsAI);
                    card.hostedIcon.SetActive(p.Hosted && !p.IsAI);
                    card.offlineIcon.SetActive(!p.Online && !p.IsAI);
                    card.bankruptMask.SetActive(p.Bankrupt);
                    card.rankText.text = p.Rank.HasValue ? $"第 {p.Rank} 名" : "";
                    card.turnFrame.SetActive(snap.Phase != Phase.GameOver && p.Seat == snap.CurrentSeat && !p.Bankrupt);
                    card.statusText.text = Status(p, character);
                    card.SetBuffIcons(BuffIcons(tables, p.Buffs));
                }
                // 表情会按时间恢复：每帧比较，变了才换图
                var mood = MoodOf(p);
                if (full || mood != _shownMood[i])
                {
                    _shownMood[i] = mood;
                    card.avatar.SetArt(ArtNames.Avatar(character?.AvatarArt, mood), GameColors.Seat(p.Seat));
                }
                card.SetCash(p.Cash, cashInstant);
                var ringOn = pending != null && pending.Seat == p.Seat && CountdownFraction > 0;
                if (card.ring.gameObject.activeSelf != ringOn) card.ring.gameObject.SetActive(ringOn);
                if (ringOn)
                {
                    card.ring.fillAmount = CountdownFraction;
                    card.ring.color = CountdownFraction > 0.33f ? UITheme.Highlight : UITheme.Danger;
                }
            }

            var backlog = player.Backlog > player.SpeedUpBacklog ? player.Backlog : 0;
            if (backlog != _shownBacklog)
            {
                _shownBacklog = backlog;
                speedText.text = backlog > 0 ? $"追赶中 ×{player.Speed:0.0}（{backlog}）" : "";
            }
        }

        /// <summary>按座位找玩家（不用 Find + lambda，避免每帧分配）</summary>
        private static PlayerSnapshot PlayerAt(GameSnapshot snap, int seat)
        {
            var players = snap.Players;
            for (var i = 0; i < players.Count; i++)
                if (players[i].Seat == seat) return players[i];
            return null;
        }

        private AvatarMood MoodOf(PlayerSnapshot p)
        {
            if (p.Bankrupt) return AvatarMood.Crying;
            if (p.Seat < _moodUntil.Length && Time.unscaledTime < _moodUntil[p.Seat]) return _mood[p.Seat];
            return AvatarMood.Happy;
        }

        private static string Status(PlayerSnapshot p, CharacterDef character)
        {
            var status = character?.Name ?? "";
            if (p.JailTurns > 0) status += $" · 拘留 {p.JailTurns}";
            if (p.Hosted) status += " · 托管";
            if (!p.Online) status += " · 掉线";
            return status;
        }

        private static readonly List<string> IconBuffer = new List<string>();

        private static List<string> BuffIcons(Tables tables, List<BuffSnapshot> buffs)
        {
            IconBuffer.Clear();
            if (buffs == null) return IconBuffer;
            foreach (var b in buffs) IconBuffer.Add(tables.TbBuff.GetOrDefault(b.BuffId)?.Icon ?? "");
            return IconBuffer;
        }

        /// <summary>屏幕中央横幅（例如“第 3 轮”），不阻塞播放；新的横幅会顶掉旧的</summary>
        public void ShowBanner(string text, float hold = 0.7f)
        {
            bannerText.text = text;
            _bannerCts?.Cancel();
            _bannerCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            BannerAsync(hold, _bannerCts.Token).Forget();
        }

        private async UniTaskVoid BannerAsync(float hold, CancellationToken ct)
        {
            try
            {
                banner.alpha = 0;
                await Tween.Fade(banner, 1, 0.15f, ct);
                await UniTask.Delay(System.TimeSpan.FromSeconds(hold), DelayType.Realtime, cancellationToken: ct);
                await Tween.Fade(banner, 0, 0.3f, ct);
            }
            catch (System.OperationCanceledException)
            {
            }
        }
    }
}
