using Arcanum.Runtime.World;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Something that can be carried to a slot of the hotkey bar: a button of the skill bar, a spell of
    /// the spell tab, or a slot of the bar itself. The engine drags these with the RIGHT button
    /// (<c>sub_557B60</c>, <c>sub_557CF0</c>); a finger has one button, and its drag counts as well.
    /// The drop is taken by <see cref="HotkeySlotView"/>.
    /// </summary>
    public sealed class HotkeyDragSource : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        [Tooltip("What the button stands for: a skill of the skill bar or a spell.")]
        public HotkeyKind Kind;

        [Tooltip("The skill bar's button (0..3), or the spell's id. Negative: nothing to carry.")]
        public int Data = -1;
        public WorldObject Item { get; set; }

        /// <summary>The drag in progress, for the slot that takes the drop.</summary>
        public static HotkeyDragSource Current { get; private set; }

        public void OnBeginDrag(PointerEventData e)
        {
            Current = Carries(e) && Data >= 0 && Kind != HotkeyKind.None ? this : null;
        }

        // The handler must exist for the drag to be tracked; nothing follows the pointer.
        public void OnDrag(PointerEventData e)
        {
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (Current == this) Current = null;
        }

        /// <summary>Whether this pointer's drag carries things to the bar: the right button, or a finger.</summary>
        public static bool Carries(PointerEventData e)
            => e.button == PointerEventData.InputButton.Right
               || Controls.GameInput.Instance.PointerDevice == Controls.InputDeviceKind.Touch;
    }
}
