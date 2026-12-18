using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.Board;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Client.UI;
using DiceTycoon.Config;
using DiceTycoon.Shared.Client;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.Scenes
{
    /// <summary>
    /// 对局的交互（提示词⑩）：按“已播放到的场面”决定显示哪些操作界面，把玩家的点击变成 Intent 发给服务器。
    /// - 只在轮到自己、动画播完（EventPlayer.InputLocked 为 false）、没有请求在途时允许操作；
    /// - 可选项（可买的格子和价格、可升级的地产、可用的手牌和技能及其目标）全部来自服务器的 AwaitOptions，客户端不判断规则；
    /// - 发出的 Intent 被接受后，在收到新事件之前不再允许操作，防止连点。
    /// </summary>
    public sealed class GamePlayUI
    {
        private sealed class Selection
        {
            public bool IsSkill;
            public int InstanceId;
            public string SkillId;
            public string Name;
            public TargetSpec Spec;
            public List<TargetArgs> Targets;
        }

        private static readonly Color SelectColor = new Color32(0x7C, 0xF0, 0x9A, 0xFF);
        private static readonly Color UpgradeColor = new Color32(0xFF, 0xE0, 0x66, 0xFF);

        private readonly GameHud _hud;
        private readonly BoardView _board;
        private readonly ToastView _toast;
        private readonly Tables _tables;
        private readonly ClientLookup _lookup;

        private bool _busy;
        private bool _cancelHostingBusy;
        /// <summary>上次滴答时剩余的秒数（倒计时最后 5 秒每秒响一下）</summary>
        private long _lastTick = -1;
        /// <summary>已发出并被接受的操作：在最新场面的 seq 超过它之前不再允许操作</summary>
        private long _waitSeq = -1;
        private Selection _sel;
        private string _selectableKey;
        private long _buyBoundSeq = -1;

        public GamePlayUI(GameHud hud, BoardView board, BoardCamera cam, ToastView toast, Tables tables, ClientLookup lookup)
        {
            _hud = hud;
            _board = board;
            _toast = toast;
            _tables = tables;
            _lookup = lookup;

            var a = hud.actions;
            a.rollButton.onClick.AddListener(() => Send(new RollDiceIntent()));
            a.skillButton.onClick.AddListener(OnSkillClicked);
            hud.buyPanel.buyButton.onClick.AddListener(() => Send(new BuyPropertyIntent { TileIndex = hud.buyPanel.TileIndex }));
            hud.buyPanel.skipButton.onClick.AddListener(() => Send(new SkipBuyIntent()));
            hud.upgradePanel.UpgradeRequested = tile => Send(new UpgradeIntent { TileIndex = tile });
            hud.upgradePanel.endTurnButton.onClick.AddListener(() => Send(new EndTurnIntent()));
            hud.hand.CardClicked = OnCardClicked;
            hud.targetBar.CancelRequested = ExitSelection;
            hud.hostingBar.CancelRequested = () => CancelHostingAsync().Forget();
            foreach (var card in hud.playerCards)
            {
                var c = card;
                c.button.onClick.AddListener(() => OnPlayerClicked(c.Seat));
            }
            cam.Tapped += OnBoardTapped;

            hud.buyPanel.Hide();
            hud.upgradePanel.Hide();
            hud.targetBar.Hide();
            hud.tileInfo.Hide();
            hud.playerInfo.Hide();
            hud.result.Hide();
            hud.dialog.Hide();
        }

        // ================= 每帧刷新 =================

        /// <summary>决定界面内容的全部输入；没变就不重建（每帧拼字符串、建集合会产生 GC，提示词 ⑫）</summary>
        private struct Stamp
        {
            public ClientGame Model;
            public long Seq;
            public long LatestSeq;
            public NetState Net;
            public int Attempts;
            public bool Resuming;
            public bool Busy;
            public long WaitSeq;
            public Selection Sel;
            public bool Locked;
            public long Remain;
            public bool CancelBusy;

            public bool Same(in Stamp o) =>
                Model == o.Model && Seq == o.Seq && LatestSeq == o.LatestSeq && Net == o.Net && Attempts == o.Attempts &&
                Resuming == o.Resuming && Busy == o.Busy && WaitSeq == o.WaitSeq && Sel == o.Sel && Locked == o.Locked &&
                Remain == o.Remain && CancelBusy == o.CancelBusy;
        }

        private Stamp _stamp;
        private bool _hasStamp;

        public void Update(ClientGame model, EventPlayer player, long serverNowMs)
        {
            var latestGame = App.Session.Game;
            if (_waitSeq >= 0 && (latestGame == null || latestGame.LastSeq > _waitSeq)) _waitSeq = -1;
            var stamp = new Stamp
            {
                Model = model,
                Seq = model?.LastSeq ?? -1,
                LatestSeq = latestGame?.LastSeq ?? -1,
                Net = App.Net.State,
                Attempts = App.Net.ReconnectAttempts,
                Resuming = App.Session.Resuming,
                Busy = _busy,
                WaitSeq = _waitSeq,
                Sel = _sel,
                Locked = player.InputLocked,
                Remain = Remain(model?.Snapshot?.Pending, serverNowMs),
                CancelBusy = _cancelHostingBusy,
            };
            if (!_hasStamp || !stamp.Same(_stamp))
            {
                _hasStamp = true;
                _stamp = stamp;
                FullRefresh(model, player, serverNowMs);
            }
            RefreshCountdownFills();
        }

        /// <summary>Android 返回键：在选择目标时退出选择模式；返回是否处理了</summary>
        public bool TryCancelSelection()
        {
            if (_sel == null) return false;
            ExitSelection();
            return true;
        }

        /// <summary>倒计时进度条 / 圆环：每帧更新（不分配内存）</summary>
        private void RefreshCountdownFills()
        {
            var f = _hud.CountdownFraction;
            var a = _hud.actions;
            if (a.rollButton.gameObject.activeInHierarchy)
            {
                a.rollRing.fillAmount = f;
                a.rollRing.color = f > 0.33f ? UITheme.Highlight : UITheme.Danger;
            }
            if (_hud.buyPanel.IsVisible) _hud.buyPanel.SetCountdownFill(f);
            if (_hud.upgradePanel.IsVisible) _hud.upgradePanel.SetCountdownFill(f);
        }

        /// <summary>重建界面内容：只在 Stamp 变化时调用（场面、网络、选择、剩余秒数…）</summary>
        private void FullRefresh(ClientGame model, EventPlayer player, long serverNowMs)
        {
            _lookup.Bind(model);
            var snap = model?.Snapshot;
            var latest = App.Session.Game;
            var online = App.Net.State == NetState.Online && !App.Session.Resuming;
            var me = snap?.Players.Find(p => p.Seat == model.ViewerSeat);
            var over = model?.IsOver ?? false;
            var pending = snap?.Pending;
            var myTurn = pending != null && me != null && pending.Seat == me.Seat && !over;
            var ready = myTurn && !player.InputLocked;
            var waiting = _waitSeq >= 0 && latest != null && latest.LastSeq <= _waitSeq;
            if (!waiting) _waitSeq = -1;
            var canAct = ready && online && !_busy && !waiting;
            var phase = ready ? pending.Phase : Phase.TurnStart;
            var opts = ready ? pending.Options : null;

            // 选择模式只在“轮到我掷骰前”有效；短暂的输入锁（例如别人掉线的事件在播放）不打断选择
            if (_sel != null && !(myTurn && pending.Phase == Phase.PreRoll && online)) ExitSelection();

            RefreshActions(snap, me, myTurn, ready, canAct, phase, opts, over);
            RefreshBuy(snap, me, canAct, phase, opts);
            RefreshUpgrade(me, canAct, phase, opts);
            _hud.hand.Bind(_tables, me?.Hand, canAct && phase == Phase.PreRoll && _sel == null ? opts?.UsableCardInstanceIds : null);
            RefreshSelectable(phase, opts);
            _hud.infoText.text = Info(snap, me, pending, myTurn, player.InputLocked, serverNowMs, over);

            // 托管条按最新状态显示（取消托管要及时）
            var latestMe = latest?.Snapshot?.Players?.Find(p => p.Seat == latest.ViewerSeat);
            _hud.hostingBar.Set(latestMe != null && latestMe.Hosted && !latestMe.Bankrupt && !(latest.IsOver), _cancelHostingBusy);

            RefreshReconnect();
            RefreshTick(pending, myTurn && online, serverNowMs);
        }

        /// <summary>轮到我操作时，倒计时最后 5 秒每秒“滴答”一声</summary>
        private void RefreshTick(PendingSnapshot pending, bool mine, long serverNowMs)
        {
            var secs = mine ? Remain(pending, serverNowMs) : -1;
            if (secs == _lastTick) return;
            _lastTick = secs;
            if (secs > 0 && secs <= 5) App.Audio.Play("Ui.Tick");
        }

        private void RefreshActions(GameSnapshot snap, PlayerSnapshot me, bool myTurn, bool ready, bool canAct, Phase phase, AwaitOptions opts, bool over)
        {
            var a = _hud.actions;
            var show = snap != null && me != null && !me.Bankrupt && !over;
            if (a.gameObject.activeSelf != show) a.gameObject.SetActive(show);
            if (!show) return;

            var rollPhase = myTurn && snap.Pending.Phase == Phase.PreRoll;
            a.rollButton.gameObject.SetActive(rollPhase);
            a.rollButton.interactable = canAct && phase == Phase.PreRoll && _sel == null;
            a.rollRing.fillAmount = _hud.CountdownFraction;
            a.rollRing.color = _hud.CountdownFraction > 0.33f ? UITheme.Highlight : UITheme.Danger;
            a.rollCountdown.text = rollPhase ? SecondsLeft(snap.Pending, App.Net.Clock.NowMs) : "";

            var character = _tables.TbCharacter.GetOrDefault(me.CharacterId);
            var skill = character != null ? _tables.TbSkill.GetOrDefault(character.ActiveSkillId) : null;
            a.skillButton.gameObject.SetActive(skill != null);
            if (skill != null)
            {
                // 用过置灰；没轮到时也能点开看说明
                var usable = canAct && phase == Phase.PreRoll && opts != null && opts.CanUseSkill && _sel == null;
                a.SetSkill(skill.Name, skill.Icon, me.ActiveSkillUsed, !me.ActiveSkillUsed && (usable || !ready));
            }
        }

        private void RefreshBuy(GameSnapshot snap, PlayerSnapshot me, bool canAct, Phase phase, AwaitOptions opts)
        {
            var panel = _hud.buyPanel;
            var show = phase == Phase.AwaitBuy && opts?.BuyTileIndex != null;
            if (!show)
            {
                panel.Hide();
                _buyBoundSeq = -1;
                return;
            }
            var tile = opts.BuyTileIndex.Value;
            if (_buyBoundSeq != snap.Seq)
            {
                _buyBoundSeq = snap.Seq;
                panel.Bind(_tables, _lookup.Tile(tile), _lookup.Property(tile), opts.BuyPrice ?? _lookup.Property(tile)?.Price ?? 0, me.Cash);
            }
            if (!panel.IsVisible) panel.Show();
            panel.SetCountdown(_hud.CountdownFraction, Remain(snap.Pending, App.Net.Clock.NowMs));
            panel.skipButton.interactable = canAct;
            panel.buyButton.interactable = canAct && me.Cash >= (opts.BuyPrice ?? int.MaxValue);
        }

        private void RefreshUpgrade(PlayerSnapshot me, bool canAct, Phase phase, AwaitOptions opts)
        {
            var panel = _hud.upgradePanel;
            if (phase != Phase.Manage || opts == null)
            {
                panel.Hide();
                return;
            }
            if (!panel.IsVisible) panel.Show();
            panel.Bind(_tables, _lookup, opts.Upgrades ?? new List<UpgradeOption>(), canAct ? me.Cash : -1);
            panel.endTurnButton.interactable = canAct;
            panel.SetCountdown(_hud.CountdownFraction, Remain(_lookup.Snapshot.Pending, App.Net.Clock.NowMs));
        }

        /// <summary>棋盘高亮：选择模式下高亮候选格子，整理阶段高亮可升级的地产</summary>
        private void RefreshSelectable(Phase phase, AwaitOptions opts)
        {
            HashSet<int> tiles = null;
            var color = SelectColor;
            if (_sel != null)
            {
                foreach (var t in _sel.Targets)
                    if (t.TileIndex.HasValue) (tiles ?? (tiles = new HashSet<int>())).Add(t.TileIndex.Value);
            }
            else if (phase == Phase.Manage && opts?.Upgrades != null && opts.Upgrades.Count > 0)
            {
                tiles = new HashSet<int>();
                foreach (var u in opts.Upgrades) tiles.Add(u.TileIndex);
                color = UpgradeColor;
            }
            var seats = _sel == null ? "" : string.Join(",", _sel.Targets.FindAll(t => t.PlayerSeat.HasValue).ConvertAll(t => t.PlayerSeat.Value));
            var key = (tiles == null ? "" : color + string.Join(",", tiles)) + "|" + seats;
            if (key == _selectableKey) return;
            _selectableKey = key;
            _board.SetSelectable(tiles, color);

            // 选对手：高亮可选的玩家栏
            foreach (var card in _hud.playerCards)
            {
                var on = _sel != null && _sel.Targets.Exists(t => t.PlayerSeat == card.Seat);
                card.selectGlow.SetActive(on);
            }
        }

        private void RefreshReconnect()
        {
            var net = App.Net;
            var session = App.Session;
            string message = null;
            if (session.Active && (net.State == NetState.Reconnecting || net.State == NetState.Connecting || net.State == NetState.LoggingIn))
                message = $"网络中断，正在重连…（第 {Math.Max(1, net.ReconnectAttempts)} 次）";
            else if (session.Resuming)
                message = "正在恢复对局…";
            _hud.reconnect.Set(message != null, message);
        }

        private static long Remain(PendingSnapshot pending, long nowMs)
            => pending == null || pending.DeadlineMs <= 0 ? 0 : Math.Max(0, (pending.DeadlineMs - nowMs + 999) / 1000);

        private static string SecondsLeft(PendingSnapshot pending, long nowMs)
        {
            var s = Remain(pending, nowMs);
            return s > 0 ? s.ToString() : "";
        }

        private string Info(GameSnapshot snap, PlayerSnapshot me, PendingSnapshot pending, bool myTurn, bool locked, long nowMs, bool over)
        {
            if (snap == null) return "等待对局开始…";
            if (over) return "对局已结束";
            if (me != null && me.Bankrupt) return "你已破产，正在观战";
            if (pending == null) return "";
            var remain = Remain(pending, nowMs);
            var countdown = remain > 0 ? $"（{remain} 秒）" : "";
            if (!myTurn) return $"等待 {_lookup.Nickname(pending.Seat)} {PhaseText(pending.Phase)}{countdown}";
            if (locked) return "播放中…";
            if (_sel != null) return $"「{_sel.Name}」：{GameText.TargetHint(_sel.Spec)}{countdown}";
            switch (pending.Phase)
            {
                case Phase.PreRoll: return $"轮到你：掷骰，或先使用手牌 / 技能{countdown}";
                case Phase.AwaitBuy: return $"要买下 {_lookup.TileName(pending.Options?.BuyTileIndex ?? -1)} 吗？{countdown}";
                case Phase.Manage: return $"可以升级地产，或结束回合{countdown}";
                default: return countdown;
            }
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

        // ================= 点击 =================

        private ClientGame Model => App.Player.Presented;

        private AwaitOptions ReadyOptions(Phase phase)
        {
            var model = Model;
            var pending = model?.Snapshot?.Pending;
            if (pending == null || pending.Seat != model.ViewerSeat || pending.Phase != phase || App.Player.InputLocked) return null;
            return pending.Options;
        }

        private void OnCardClicked(int instanceId)
        {
            var me = Model?.Snapshot?.Players.Find(p => p.Seat == Model.ViewerSeat);
            var card = me?.Hand?.Find(h => h.InstanceId == instanceId);
            if (card == null) return;
            var def = _tables.TbCard.GetOrDefault(card.CardId);
            if (def == null) return;
            var opts = ReadyOptions(Phase.PreRoll);
            var canUse = opts?.UsableCardInstanceIds != null && opts.UsableCardInstanceIds.Contains(instanceId) && !_busy && _waitSeq < 0;
            string hint;
            if (def.UseMode == CardUseMode.HandAuto) hint = "满足条件时自动生效，不需要手动使用";
            else if (canUse) hint = "";
            else if (opts != null) hint = "现在没有可选的目标";
            else hint = "轮到你、掷骰之前可以使用";
            _hud.cardReveal.ShowDetail(def, canUse, hint, () => BeginCard(instanceId, def));
        }

        private void BeginCard(int instanceId, CardDef def)
        {
            var opts = ReadyOptions(Phase.PreRoll);
            if (opts == null)
            {
                _toast.Show("现在不能使用");
                return;
            }
            var option = opts.CardTargets?.Find(c => c.InstanceId == instanceId);
            var targets = option?.Targets ?? new List<TargetArgs> { new TargetArgs() };
            if (targets.Count == 1 && !GameText.NeedsChoice(targets[0]))
            {
                Send(new UseCardIntent { CardInstanceId = instanceId, Args = targets[0] });
                return;
            }
            EnterSelection(new Selection { InstanceId = instanceId, Name = def.Name, Spec = def.Target, Targets = targets });
        }

        private void OnSkillClicked()
        {
            var model = Model;
            var me = model?.Snapshot?.Players.Find(p => p.Seat == model.ViewerSeat);
            var character = me != null ? _tables.TbCharacter.GetOrDefault(me.CharacterId) : null;
            var skill = character != null ? _tables.TbSkill.GetOrDefault(character.ActiveSkillId) : null;
            if (skill == null) return;
            var opts = ReadyOptions(Phase.PreRoll);
            if (opts == null || !opts.CanUseSkill || _busy || _waitSeq >= 0)
            {
                // 没轮到：显示技能说明
                _toast.Show($"【{skill.Name}】{skill.Desc}" + (opts != null && !opts.CanUseSkill ? "（现在没有可选的目标）" : "（轮到你、掷骰之前可以使用）"), 3.5f);
                return;
            }
            var targets = opts.SkillTargets ?? new List<TargetArgs> { new TargetArgs() };
            if (targets.Count == 1 && !GameText.NeedsChoice(targets[0]))
            {
                Send(new UseSkillIntent { SkillId = skill.Id, Args = targets[0] });
                return;
            }
            EnterSelection(new Selection { IsSkill = true, SkillId = skill.Id, Name = skill.Name, Spec = skill.Target, Targets = targets });
        }

        private void EnterSelection(Selection sel)
        {
            if (sel.Targets == null || sel.Targets.Count == 0)
            {
                _toast.Show("没有可选的目标");
                return;
            }
            _sel = sel;
            var options = new List<(string, TargetArgs)>();
            foreach (var t in sel.Targets) options.Add((TargetLabel(t), t));
            var hint = GameText.TargetHint(sel.Spec);
            if (sel.Targets.Exists(t => t.TileIndex.HasValue)) hint += "（也可以直接点棋盘上高亮的格子）";
            else if (sel.Targets.Exists(t => t.PlayerSeat.HasValue)) hint += "（也可以点上方的玩家栏）";
            _hud.targetBar.Open((sel.IsSkill ? "技能 · " : "卡牌 · ") + sel.Name, hint, options, Pick);
            _selectableKey = null;
        }

        private string TargetLabel(TargetArgs t)
        {
            if (t.TileIndex.HasValue)
            {
                var i = t.TileIndex.Value;
                var owner = _lookup.Owner(i);
                var level = _lookup.Level(i);
                var prop = _lookup.Property(i);
                var levelText = prop != null && prop.Kind == PropertyKind.Land ? $" {level}级" : "";
                return _lookup.TileName(i) + levelText + (owner.HasValue && owner != Model?.ViewerSeat ? $"（{_lookup.Nickname(owner.Value)}）" : "");
            }
            if (t.PlayerSeat.HasValue) return _lookup.Nickname(t.PlayerSeat.Value);
            if (t.Number.HasValue) return t.Number + " 点";
            return "确定";
        }

        private void Pick(TargetArgs args)
        {
            var sel = _sel;
            if (sel == null) return;
            ExitSelection();
            if (sel.IsSkill) Send(new UseSkillIntent { SkillId = sel.SkillId, Args = args });
            else Send(new UseCardIntent { CardInstanceId = sel.InstanceId, Args = args });
        }

        private void ExitSelection()
        {
            if (_sel == null) return;
            _sel = null;
            _hud.targetBar.Hide();
            _selectableKey = null;
        }

        private void OnBoardTapped(Vector3 world)
        {
            if (_hud.dialog.IsVisible || _hud.result.IsVisible && _hud.result.group.blocksRaycasts) return;
            var tile = _board.TileAt(world);
            if (tile < 0) return;
            if (_sel != null)
            {
                var target = _sel.Targets.Find(t => t.TileIndex == tile);
                if (target != null) Pick(target);
                else if (_sel.Targets.Exists(t => t.TileIndex.HasValue)) _toast.Show("这块不能选，请点高亮的格子");
                return;
            }
            if (Model?.Snapshot == null) return;
            _hud.tileInfo.Open(_lookup, tile);
        }

        private void OnPlayerClicked(int seat)
        {
            if (seat < 0 || Model?.Snapshot == null) return;
            if (_sel != null)
            {
                var target = _sel.Targets.Find(t => t.PlayerSeat == seat);
                if (target != null)
                {
                    Pick(target);
                    return;
                }
            }
            _hud.playerInfo.Open(_lookup, seat, _hud.Assets);
        }

        /// <summary>场面变化：打开着的详情窗口跟着刷新</summary>
        public void OnModelChanged()
        {
            if (Model?.Snapshot == null) return;
            _lookup.Bind(Model);
            if (_hud.tileInfo.IsVisible) _hud.tileInfo.Refresh(_lookup);
            if (_hud.playerInfo.IsVisible) _hud.playerInfo.Refresh(_lookup, _hud.Assets);
        }

        // ================= 发送 =================

        private void Send(Intent intent) => SendAsync(intent).Forget();

        private async UniTaskVoid SendAsync(Intent intent)
        {
            if (_busy || _waitSeq >= 0) return;
            _busy = true;
            var seqAtSend = App.Session.Game?.LastSeq ?? 0;
            try
            {
                var error = await App.Session.SendIntentAsync(intent);
                if (error == ErrorCode.Ok)
                {
                    // 等服务器推送这次操作产生的事件之后再允许下一次操作
                    if (App.Session.Game != null && App.Session.Game.LastSeq <= seqAtSend) _waitSeq = seqAtSend;
                }
                else
                {
                    ShowIntentError(error);
                }
            }
            catch (Exception ex)
            {
                _toast.Show(ErrorText.Of(ex), 3f);
            }
            finally
            {
                _busy = false;
            }
        }

        private async UniTaskVoid CancelHostingAsync()
        {
            if (_cancelHostingBusy) return;
            _cancelHostingBusy = true;
            try
            {
                var error = await App.Session.SendIntentAsync(new CancelHostingIntent());
                if (error != ErrorCode.Ok) _toast.Show(ErrorText.Of(error));
                else _toast.Show("已取消托管");
            }
            catch (Exception ex)
            {
                _toast.Show(ErrorText.Of(ex), 3f);
            }
            finally
            {
                _cancelHostingBusy = false;
            }
        }

        private void ShowIntentError(ErrorCode error)
        {
            App.Audio.Play("Ui.Error");
            switch (error)
            {
                // 超时竞争：服务器已经替你处理了，提示一下就好
                case ErrorCode.InvalidPhase:
                case ErrorCode.NotYourTurn:
                    _toast.Show("操作超时，已由系统自动处理");
                    break;
                case ErrorCode.RateLimited:
                    _toast.Show(ErrorText.Of(error));
                    break;
                default:
                    _hud.dialog.Open("操作失败", ErrorText.Of(error));
                    break;
            }
        }
    }
}
