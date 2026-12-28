using ApanasikDI;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.World;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Arcanum.Runtime.UI
{
    /// <summary>What is carried to the hotkey bar. <see cref="HotkeyKind.None"/>: nothing.</summary>
    public readonly struct HotkeyCargo
    {
        public readonly HotkeyKind Kind;
        public readonly int Data;
        public readonly WorldObject Item;

        public HotkeyCargo(HotkeyKind kind, int data, WorldObject item)
        {
            Kind = kind;
            Data = data;
            Item = item;
        }
    }

    /// <summary>
    /// Something that can be carried to a slot of the hotkey bar: a button of the skill bar or a spell of
    /// the spell tab. The engine drags these with the RIGHT button
    /// (<c>sub_557B60</c>, <c>sub_557CF0</c>); a finger has one button, and its drag counts as well.
    /// The drop is taken by <see cref="HotkeySlotView"/>.
    /// </summary>
    public sealed class HotkeyDragSource : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        [Inject] private GameInput _input;
        [Inject] private HotkeyDrag _drag;

        [Tooltip("What the button stands for: a skill of the skill bar or a spell.")]
        public HotkeyKind Kind;

        [Tooltip("The skill bar's button (0..3), or the spell's id. Negative: nothing to carry.")]
        public int Data = -1;
        public WorldObject Item { get; set; }

        /// <summary>What was taken up here and is still under way, for the slot that takes the drop. It is as it was then
        /// (stru_683950, hotkey_ui.c:700), whatever the button stands for by now, or whether its tab was closed.</summary>
        public HotkeyCargo Cargo { get; private set; }

        public void OnBeginDrag(PointerEventData e)
        {
            if (_drag.Carrier) _drag.Carrier.LetGo();
            if (!Carries(e, _input) || Data < 0 || Kind == HotkeyKind.None) return;
            _drag.Carrier = this;
            Cargo = new HotkeyCargo(Kind, Data, Item);
        }

        // The handler must exist for the drag to be tracked; nothing follows the pointer.
        public void OnDrag(PointerEventData e)
        {
        }

        public void OnEndDrag(PointerEventData e) => LetGo();

        private void OnDestroy() => LetGo();

        internal void LetGo()
        {
            if (_drag != null && _drag.Carrier == this) _drag.Carrier = null;
            Cargo = default;
        }

        /// <summary>Whether this pointer's drag carries things to the bar: the right button, or a finger.</summary>
        public static bool Carries(PointerEventData e, GameInput input)
            => e.button == PointerEventData.InputButton.Right
               || input.PointerDevice == Controls.InputDeviceKind.Touch;
    }
}
