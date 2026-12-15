using Cysharp.Threading.Tasks;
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
    /// Game 场景：把棋盘、镜头、HUD 接到 EventPlayer 上。
    /// 画面一律按 EventPlayer.Presented 显示：每播完一个事件刷新一次，快照时整体重建。
    /// </summary>
    public sealed class GameController : MonoBehaviour
    {
        public BoardView board;
        public BoardCamera boardCamera;
        public GameHud hud;
        public ToastView toast;

        private bool _lost;
        private bool _leaving;

        private void Awake()
        {
            App.EnsureInitialized();
        }

        private void Start()
        {
            // 已进入对局，匹配/选角状态用完了
            App.Match.Reset();
            board.Init(App.Tables);
            hud.backButton.onClick.AddListener(BackToLobby);
            hud.overviewButton.onClick.AddListener(boardCamera.ShowAll);

            var player = App.Player;
            player.EventFinished += OnEventFinished;
            player.Rebuilt += OnRebuilt;
            App.Session.Lost += OnLost;

            if (!App.Session.Active || player.Presented == null)
            {
                BackToLobby();
                return;
            }

            OnRebuilt();
            player.Attach(BoardPresenters.Create(board, boardCamera, hud, App.Tables));
        }

        private void OnDestroy()
        {
            if (!App.IsInitialized) return;
            var player = App.Player;
            player.Detach();
            player.EventFinished -= OnEventFinished;
            player.Rebuilt -= OnRebuilt;
            App.Session.Lost -= OnLost;
        }

        private void OnEventFinished(GameEvent e)
        {
            board.SyncFrom(App.Player.Presented);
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
        }

        private void OnLost()
        {
            _lost = true;
            toast.Show("对局已结束（断线期间）", 4f);
        }

        private void Update()
        {
            var model = App.Player.Presented;
            hud.Refresh(model, App.Tables, App.Player, App.Net.Clock.NowMs);
            var over = _lost || (model?.IsOver ?? false);
            hud.backButton.gameObject.SetActive(over || App.Net.State == NetState.Offline);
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
