using DiceTycoon.Client.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DiceTycoon.Client.UI
{
    /// <summary>按钮点击音效（配表 TbSound 的 Ui.Tap）。UIFactory.CreateButton 创建的按钮都会带上</summary>
    [DisallowMultipleComponent]
    public sealed class UiClickSound : MonoBehaviour, IPointerClickHandler
    {
        public string cue = "Ui.Tap";

        private Selectable _selectable;

        private void Awake()
        {
            _selectable = GetComponent<Selectable>();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_selectable != null && !_selectable.IsInteractable()) return;
            if (App.IsInitialized && App.Audio != null) App.Audio.Play(cue);
        }
    }
}
