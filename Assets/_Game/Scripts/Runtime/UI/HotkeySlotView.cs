using UnityEngine;
using UnityEngine.EventSystems;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// One slot of the hotkey bar as the pointer meets it: a click presses it, a drop fills it, and a
    /// drag with the right button (or a finger) carries what it holds — to another slot, or off the bar.
    /// The bar decides what each of these means.
    /// </summary>
    public sealed class HotkeySlotView : MonoBehaviour, IPointerClickHandler, IDropHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        [Tooltip("The slot's number, 0..9.")]
        public int Index;

        [SerializeField] private HotkeyBar Bar;

        private bool _isCarried;

        private void Awake()
        {
            gameObject.AddComponent<UiHover>().Changed += show =>
            {
                if (Bar && (!show || !_isCarried)) Bar.Hover(Index, show);
            };
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.dragging || e.button != PointerEventData.InputButton.Left || !Bar) return;
            Bar.Press(Index);
        }

        public void OnDrop(PointerEventData e)
        {
            if (Bar) Bar.Drop(Index, e);
        }

        public void OnBeginDrag(PointerEventData e)
        {
            _isCarried = Bar && Bar.Carries(e) && Bar.BeginCarry(Index);
        }

        public void OnDrag(PointerEventData e)
        {
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (_isCarried && Bar) Bar.EndCarry(Index, e);
            _isCarried = false;
        }

        private void OnDisable() => _isCarried = false; // hidden, it is not told that the drag is over
    }
}
