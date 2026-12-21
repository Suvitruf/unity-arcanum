using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Arcanum.Runtime.UI
{
    /// <summary>Reports the pointer entering / leaving a UI element — for the engine's rollover messages
    /// (a window subscribes and shows / wipes the text in the HUD message window).</summary>
    public sealed class UiHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        /// <summary>Raised with <c>true</c> on enter and <c>false</c> on exit (and when disabled while hovered).</summary>
        public event Action<bool> Changed;

        private bool _inside;

        public void OnPointerEnter(PointerEventData eventData)
        {
            _inside = true;
            Changed?.Invoke(true);
        }

        public void OnPointerExit(PointerEventData eventData) => Leave();

        private void OnDisable() => Leave();

        private void Leave()
        {
            if (!_inside) return;
            _inside = false;
            Changed?.Invoke(false);
        }
    }
}
