using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcanum.Runtime.Controls
{
    /// <summary>Holds the system pointer inside the player's window, so the arrow the game hands the system
    /// is the one drawn. Anywhere outside our window the system draws its own instead.
    /// <para>Windows and Linux do this themselves when asked with <see cref="CursorLockMode.Confined"/>. macOS
    /// ignores it and is asked in its own way (<see cref="UI.MacWindow.KeepPointer"/>). This is for a macOS that
    /// does not know that: the pointer is put back by hand. The wall stands a little inside the window rather
    /// than on its outermost row. A pointer fetched back only once it is already outside has been drawn out
    /// there for a frame, so pushing at the edge the two arrows alternate.</para></summary>
    internal static class PointerConfine
    {
        // How far inside the window the pointer is held, and so the most the system can move it in one
        // frame without carrying it out. Six is the limit. The pointer rests Band - 2 from the edge, and a
        // seventh pixel would park it on the band's boundary, where the view stops scrolling. Movement
        // wider than this in one frame still shows through.
        private const int Margin = 6;

        // The system puts the pointer on a whole point, up to two pixels from where it was asked to. Without the
        // slack a pointer at rest by the upper edge was put back in every frame.
        private const int Slack = 2;

        /// <summary>How wide the edge of the screen is where the pointer is held off it, in pixels.</summary>
        public const int Band = Margin + 2;

        /// <summary>The pointer has to be held here: a full-screen window on a Mac that does not do it. A window the pointer may not
        /// leave is no way to treat a desktop, and in the editor the pointer is the editor's own.</summary>
        public static bool IsNeeded
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            => Screen.fullScreen && !UI.MacWindow.CanKeepPointer;
#else
            => false;
#endif

        /// <summary>Holds the pointer within the window, a little inside its edges. Costs nothing while it
        /// is already there, which is nearly always.</summary>
        public static void ToWindow(GameInput input)
        {
            if (!IsNeeded || !input.PointerPresent || !Application.isFocused) return;
            // A drag of the view measures how far the pointer itself went (IsoCameraController), so putting
            // it back in the middle of one would slide the world out from under the hand.
            if (input.Held(PointerButton.Tertiary) || input.Held(PointerButton.Secondary)) return;

            if (!MustMove(input.PointerPosition, Screen.width, Screen.height, out Vector2 place)) return;
            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.enabled) return;
            mouse.WarpCursorPosition(place);
            MacPointer.Reassociate(); // or the pointer, put back every frame, would stop moving at all
        }

        /// <summary>Whether a pointer is too near an edge of the window or past it, and the place it goes to.</summary>
        internal static bool MustMove(Vector2 pointer, int width, int height, out Vector2 place)
        {
            place = pointer;
            if (width <= 2 * Margin || height <= 2 * Margin) return false;
            place = new Vector2(Mathf.Clamp(pointer.x, Margin, width - 1f - Margin), Mathf.Clamp(pointer.y, Margin, height - 1f - Margin));
            return Mathf.Abs(place.x - pointer.x) > Slack || Mathf.Abs(place.y - pointer.y) > Slack;
        }
    }
}
