using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Board;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Client.Presentation;
using DiceTycoon.Client.UI;
using DiceTycoon.Shared.Protocol;
using UnityEngine;

namespace DiceTycoon.Client.Scenes
{
    /// <summary>
    /// Game 场景：把棋盘、镜头、HUD、操作界面接到 EventPlayer 上。
    /// 画面一律按 EventPlayer.Presented 显示：每播完一个事件刷新一次，快照时整体重建。
    /// 交互逻辑在 GamePlayUI；事件表现在 BoardPresenters / PlayPresenters。
    /// </summary>
    public sealed class GameController : MonoBehaviour
    {
        public BoardView board;
        public BoardCamera boardCamera;
        public GameHud hud;
        public ToastView toast;

        private GamePlayUI _ui;
        private ClientLookup _lookup;
        private bool _lost;
        private bool _leaving;
        private bool _cashInstant = true;
        private GameOverEvent _gameOver;
        private VfxService _vfx;
        private bool _resultMusic;

        private void Awake()
        {
            App.EnsureInitialized();
            // 先盖住画面，等棋盘和界面的图片都加载完再揭开
            LoadingCover.Show();
        }

        private void Start()
        {
            // 已进入对局，匹配/选角状态用完了
            App.Match.Reset();
            board.Init(App.Tables);
            boardCamera.ArtBoundsSource = () => board.BackgroundBounds;
            _lookup = new ClientLookup(App.Tables);
            _ui = new GamePlayUI(hud, board, boardCamera, toast, App.Tables, _lookup);
            hud.backButton.onClick.AddListener(BackToLobby);
            hud.overviewButton.onClick.AddListener(boardCamera.ShowAll);
            hud.result.LobbyRequested = BackToLobby;
            hud.result.ReplayRequested = Rematch;

            _vfx = new GameObject("Vfx").AddComponent<VfxService>();

            var player = App.Player;
            player.EventStarted += App.Audio.PlayEvent;
            player.EventFinished += OnEventFinished;
            player.Rebuilt += OnRebuilt;
            App.Session.Lost += OnLost;
            App.Net.Kicked += OnKicked;
            App.Net.ReconnectRejected += OnReconnectRejected;

            if (!App.Session.Active || player.Presented == null)
            {
                BackToLobby();
                return;
            }

            OnRebuilt();
            var context = new PresentationContext
            {
                Board = board,
                Camera = boardCamera,
                Hud = hud,
                Tables = App.Tables,
                Lookup = _lookup,
                MySeat = App.Session.MySeat,
                GameOver = ShowResult,
                Audio = App.Audio,
                Vfx = _vfx,
            };
            player.Attach(PlayPresenters.AddTo(BoardPresenters.Create(context), context));
        }

        private void OnDestroy()
        {
            GameArtPreloader.Release();
            if (!App.IsInitialized) return;
            var player = App.Player;
            player.Detach();
            player.EventStarted -= App.Audio.PlayEvent;
            player.EventFinished -= OnEventFinished;
            player.Rebuilt -= OnRebuilt;
            App.Session.Lost -= OnLost;
            App.Net.Kicked -= OnKicked;
            App.Net.ReconnectRejected -= OnReconnectRejected;
        }

        private void OnEventFinished(GameEvent e)
        {
            var model = App.Player.Presented;
            board.SyncFrom(model);
            // 总资产只在会变的事件之后重算（要从快照生成一份视图）
            if (e is MoneyChangedEvent || e is PropertyBoughtEvent || e is PropertyUpgradedEvent || e is PropertyDowngradedEvent ||
                e is PropertyOwnerChangedEvent || e is GameStartedEvent || e is PlayerBankruptEvent)
                UpdateAssets();
            if (e is GameOverEvent over) _gameOver = over;
            _ui.OnModelChanged();
        }

        /// <summary>开局或快照：整体重建画面</summary>
        private void OnRebuilt()
        {
            var model = App.Player.Presented;
            if (model?.Snapshot == null) return;
            hud.dice.HideImmediate();
            var firstBuild = board.Layout == null || board.Layout.MapId != model.Snapshot.MapId;
            board.SyncFrom(model, force: true);
            if (firstBuild) boardCamera.FitBoard(board.Layout.WorldBounds);
            var pawn = board.Pawn(model.Snapshot.CurrentSeat);
            if (pawn != null) boardCamera.Follow(pawn.transform);
            _cashInstant = true;
            UpdateAssets();
            if (!model.IsOver) App.Audio.PlayGameBgm(model.Snapshot.MapId);
            _lookup?.Bind(model);
            _ui?.OnModelChanged();
            // 重连时对局已经结束：直接显示结算
            if (model.IsOver) ShowResult(null);
        }

        private void UpdateAssets()
        {
            var model = App.Player.Presented;
            if (model?.Snapshot == null) return;
            try
            {
                hud.Assets = model.TotalAssetsAll();
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[Game] 计算总资产失败：" + ex.Message);
            }
        }

        private void ShowResult(GameOverEvent over)
        {
            if (this == null) return;
            var model = App.Player.Presented;
            if (model?.Snapshot == null) return;
            if (over != null) _gameOver = over;
            UpdateAssets();
            hud.result.Open(App.Tables, model, _gameOver, App.Session.Stats, hud.Assets);
            if (!_resultMusic)
            {
                _resultMusic = true;
                App.Audio.PlayBgmCue(MyRank(model) == 1 ? "Bgm.Win" : "Bgm.Lose", loop: false);
            }
        }

        private int MyRank(DiceTycoon.Shared.Client.ClientGame model)
        {
            var seat = App.Session.MySeat;
            if (_gameOver?.Rankings != null)
                foreach (var r in _gameOver.Rankings)
                    if (r.Seat == seat) return r.Rank;
            var players = model.Snapshot.Players;
            return seat >= 0 && seat < players.Count ? players[seat].Rank ?? 0 : 0;
        }

        private void OnLost()
        {
            _lost = true;
            hud.dialog.Open("对局已结束", "断线期间这局对局已经结束了。", "返回大厅", BackToLobby);
        }

        private void OnKicked(KickedPush k)
        {
            var reason = k.Reason == KickReason.DuplicateLogin ? "你的账号在其他设备登录了。" : k.Reason == KickReason.ServerShutdown ? "服务器维护中。" : "你已被移出服务器。";
            hud.dialog.Open("连接已断开", reason, "返回大厅", BackToLobby);
        }

        private void OnReconnectRejected(ErrorCode code)
        {
            hud.dialog.Open("重连失败", ErrorText.Of(code), "返回大厅", BackToLobby);
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Escape)) OnBackKey();
            var model = App.Player.Presented;
            var now = App.Net.Clock.NowMs;
            hud.Refresh(model, App.Tables, App.Player, now, _cashInstant);
            _cashInstant = false;
            _ui.Update(model, App.Player, now);
            var over = _lost || (model?.IsOver ?? false);
            hud.backButton.gameObject.SetActive((over && !hud.result.IsVisible) || App.Net.State == NetState.Offline);
        }

        /// <summary>
        /// Android 返回键（编辑器里是 Esc）：先关弹窗 / 退出选择模式；对局已结束或已断线时回大厅；
        /// 对局进行中询问是否退出游戏（回大厅不会通知服务器，所以不提供；退出后服务器按掉线托管，2 分钟内重新打开会自动回到这局）。
        /// </summary>
        private void OnBackKey()
        {
            if (hud.dialog.IsVisible)
            {
                hud.dialog.Back();
                return;
            }
            if (hud.cardReveal.DetailOpen)
            {
                hud.cardReveal.CloseDetail();
                return;
            }
            if (hud.tileInfo.IsVisible)
            {
                hud.tileInfo.Hide();
                return;
            }
            if (hud.playerInfo.IsVisible)
            {
                hud.playerInfo.Hide();
                return;
            }
            if (_ui != null && _ui.TryCancelSelection()) return;
            var over = _lost || (App.Player.Presented?.IsOver ?? false);
            if (over || App.Net.State == NetState.Offline || !App.Session.Active)
            {
                BackToLobby();
                return;
            }
            var hold = App.Tables.TbConstant.ReconnectHoldSec;
            hud.dialog.Open("退出游戏？", $"对局还在进行。退出后由 AI 托管，{hold / 60} 分钟内重新打开游戏会自动回到这局。",
                "退出游戏", Application.Quit, "继续游戏", null);
        }

        private void Rematch()
        {
            var mapId = App.Player.Presented?.Snapshot?.MapId ?? App.Session.LastMapId;
            App.RematchMapId = mapId;
            BackToLobby();
        }

        private void BackToLobby()
        {
            if (_leaving) return;
            _leaving = true;
            App.Session.Leave();
            App.Player.Clear();
            App.LoadSceneAsync(SceneNames.Lobby).Forget();
        }
    }
}
