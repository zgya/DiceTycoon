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
    /// Lobby 场景：按 MatchService 的阶段切换 大厅 / 匹配中 / 选角 界面；
    /// 对局开始（或登录后发现有进行中的对局）时切到 Game 场景。
    /// </summary>
    public sealed class LobbyController : MonoBehaviour
    {
        public LobbyPanel lobbyPanel;
        public SettingsPanel settingsPanel;
        public MatchingPanel matchingPanel;
        public CharSelectPanel charSelectPanel;
        public ToastView toast;

        private bool _leaving;

        private void Awake()
        {
            App.EnsureInitialized();
        }

        private void Start()
        {
            lobbyPanel.LoginRequested = () => LoginAsync().Forget();
            lobbyPanel.SettingsRequested = settingsPanel.Show;
            lobbyPanel.StartMatchRequested = id => StartMatchAsync(id).Forget();
            matchingPanel.CancelRequested = () => CancelMatchAsync().Forget();
            charSelectPanel.CharacterChosen = id => SelectCharacterAsync(id).Forget();
            settingsPanel.Saved = changed =>
            {
                if (changed && App.Net.State != NetState.Offline)
                {
                    App.Net.Disconnect();
                    toast.Show("服务器地址已修改，请重新登录");
                }
            };

            App.Match.Changed += OnMatchChanged;
            App.Match.Notice += OnNotice;
            App.Session.Entered += EnterGame;
            App.Net.Kicked += OnKicked;
            App.Net.ReconnectRejected += OnReconnectRejected;

            settingsPanel.Hide();
            OnMatchChanged();
            App.Audio.PlayBgmCue("Bgm.Lobby");

            if (App.Session.Active) EnterGame();
        }

        private void OnDestroy()
        {
            if (!App.IsInitialized) return;
            App.Match.Changed -= OnMatchChanged;
            App.Match.Notice -= OnNotice;
            App.Session.Entered -= EnterGame;
            App.Net.Kicked -= OnKicked;
            App.Net.ReconnectRejected -= OnReconnectRejected;
        }

        private void OnMatchChanged()
        {
            var phase = App.Match.Phase;
            Toggle(lobbyPanel, phase == MatchPhase.Idle);
            Toggle(matchingPanel, phase == MatchPhase.Matching);
            Toggle(charSelectPanel, phase == MatchPhase.CharSelect || phase == MatchPhase.Starting);
            if (phase != MatchPhase.Idle) settingsPanel.Hide();
        }

        private static void Toggle(UIPanel panel, bool show)
        {
            if (show) panel.Show();
            else panel.Hide();
        }

        private async UniTaskVoid LoginAsync()
        {
            lobbyPanel.SetBusy(true);
            try
            {
                var resp = await App.LoginAsGuestAsync(this.GetCancellationTokenOnDestroy());
                toast.Show($"欢迎，{resp.Nickname}");
                // 有进行中的对局时，GameSession 会自动发 ReconnectReq，成功后触发 Entered
                if (!string.IsNullOrEmpty(resp.ActiveGameId)) toast.Show("正在回到进行中的对局…");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                toast.Show(ErrorText.Of(ex), 4f);
            }
            finally
            {
                if (this != null) lobbyPanel.SetBusy(false);
            }
        }

        private async UniTaskVoid StartMatchAsync(int mapId)
        {
            lobbyPanel.SetBusy(true);
            try
            {
                await App.Match.StartMatchAsync(mapId);
            }
            catch (Exception ex)
            {
                toast.Show(ErrorText.Of(ex), 3f);
            }
            finally
            {
                if (this != null) lobbyPanel.SetBusy(false);
            }
        }

        private async UniTaskVoid CancelMatchAsync()
        {
            matchingPanel.SetCancelInteractable(false);
            try
            {
                await App.Match.CancelMatchAsync();
            }
            catch (Exception ex)
            {
                toast.Show(ErrorText.Of(ex));
            }
            finally
            {
                if (this != null) matchingPanel.SetCancelInteractable(true);
            }
        }

        private async UniTaskVoid SelectCharacterAsync(int characterId)
        {
            charSelectPanel.SetRequesting(true);
            try
            {
                var error = await App.Match.SelectCharacterAsync(characterId);
                if (error != ErrorCode.Ok) toast.Show(ErrorText.Of(error));
            }
            catch (Exception ex)
            {
                toast.Show(ErrorText.Of(ex));
            }
            finally
            {
                if (this != null) charSelectPanel.SetRequesting(false);
            }
        }

        private void EnterGame()
        {
            if (_leaving) return;
            _leaving = true;
            EnterGameAsync().Forget();
        }

        private async UniTaskVoid EnterGameAsync()
        {
            // 选角结果展示一会儿再切场景；事件由 GameSession 缓存，不会丢
            if (App.Match.Phase == MatchPhase.Starting || charSelectPanel.IsVisible)
                await UniTask.Delay(TimeSpan.FromSeconds(1), DelayType.Realtime);
            await App.LoadSceneAsync(SceneNames.Game);
        }

        private void OnNotice(string message) => toast.Show(message, 3f);

        private void OnKicked(KickedPush k)
        {
            toast.Show(k.Reason == KickReason.DuplicateLogin ? "账号在其他设备登录，已断开" : "已被服务器断开：" + k.Reason, 4f);
        }

        private void OnReconnectRejected(ErrorCode code)
        {
            toast.Show("重连失败：" + ErrorText.Of(code), 4f);
        }
    }
}
