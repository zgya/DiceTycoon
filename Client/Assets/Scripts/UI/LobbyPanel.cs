using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DiceTycoon.Client.AssetLoading;
using DiceTycoon.Client.Core;
using DiceTycoon.Client.Net;
using DiceTycoon.Client.Services;
using UnityEngine;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>大厅主界面：游客登录、选地图、开始匹配</summary>
    public sealed class LobbyPanel : UIPanel
    {
        public Text statusText;
        public Text playerText;
        public Text versionText;
        public Button loginButton;
        public Button startButton;
        public Button settingsButton;
        public RectTransform mapList;
        public MapItemView mapItemTemplate;

        /// <summary>由 LobbyController 设置</summary>
        public Action<int> StartMatchRequested;
        public Action LoginRequested;
        public Action SettingsRequested;

        private readonly List<(int id, MapItemView view)> _maps = new List<(int, MapItemView)>();
        private int _selectedMap;
        private bool _busy;

        public int SelectedMapId => _selectedMap;

        private void Awake()
        {
            mapItemTemplate.gameObject.SetActive(false);
            loginButton.onClick.AddListener(() => LoginRequested?.Invoke());
            startButton.onClick.AddListener(() => StartMatchRequested?.Invoke(_selectedMap));
            settingsButton.onClick.AddListener(() => SettingsRequested?.Invoke());
            versionText.text = "v" + Application.version;
        }

        private void Start()
        {
            BuildMaps();
        }

        private void BuildMaps()
        {
            foreach (var m in _maps) Destroy(m.view.gameObject);
            _maps.Clear();
            foreach (var def in App.Tables.TbMap.DataList)
            {
                if (!def.Enabled) continue;
                var view = Instantiate(mapItemTemplate, mapList);
                view.name = "Map_" + def.Id;
                view.gameObject.SetActive(true);
                view.nameText.text = def.Name;
                view.descText.text = def.Desc;
                view.thumb.SetArt(def.ThumbArt, Placeholder.ColorFor(def.ThumbArt));
                var id = def.Id;
                view.button.onClick.AddListener(() => SelectMap(id));
                _maps.Add((id, view));
            }
            var last = App.Settings.LastMapId;
            SelectMap(_maps.Exists(m => m.id == last) ? last : (_maps.Count > 0 ? _maps[0].id : 0));
        }

        private void SelectMap(int id)
        {
            _selectedMap = id;
            App.Settings.LastMapId = id;
            foreach (var m in _maps) m.view.selectedFrame.SetActive(m.id == id);
        }

        /// <summary>登录或开始匹配的请求进行中时，按钮不可点</summary>
        public void SetBusy(bool busy)
        {
            _busy = busy;
            Refresh();
        }

        private void Update() => Refresh();

        private void Refresh()
        {
            if (!App.IsInitialized) return;
            var net = App.Net;
            var online = net.State == NetState.Online;
            loginButton.gameObject.SetActive(!online && net.State != NetState.Reconnecting);
            loginButton.interactable = !_busy && net.State == NetState.Offline;
            startButton.interactable = !_busy && online && _maps.Count > 0;

            switch (net.State)
            {
                case NetState.Offline: statusText.text = "未连接 · " + App.Settings.ServerUrl; break;
                case NetState.Connecting: statusText.text = "正在连接 " + net.ServerUrl; break;
                case NetState.LoggingIn: statusText.text = "正在登录…"; break;
                case NetState.Online: statusText.text = $"已连接 · 延迟 {net.Clock.LastRttMs} ms"; break;
                case NetState.Reconnecting: statusText.text = "正在重连…"; break;
            }
            playerText.text = online && net.Login != null ? $"{net.Login.Nickname}" : "游客（未登录）";
        }
    }
}
