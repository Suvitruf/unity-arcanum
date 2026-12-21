using UnityEngine;
using UnityEngine.EventSystems;

namespace Arcanum.Runtime.UI
{
    /// <summary>Tracks a UI element being held down with the left mouse button — for the engine's latched
    /// buttons that act for as long as they are pressed (the map window's navigate button).</summary>
    public sealed class UiPress : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public bool IsHeld { get; private set; }

        /// <summary>The frame the press was released in (-1 = never) — polled by the owning window.</summary>
        public int ReleasedFrame { get; private set; } = -1;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) IsHeld = true;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !IsHeld) return;
            IsHeld = false;
            ReleasedFrame = Time.frameCount;
        }

        private void OnDisable() => IsHeld = false;
    }
}
