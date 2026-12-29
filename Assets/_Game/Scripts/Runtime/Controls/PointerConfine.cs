using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcanum.Runtime.Controls
{
    /// <summary>Holds the system pointer inside the player's window, so the arrow the game hands the system
    /// is the one drawn. Anywhere outside our window the system draws its own instead.
    /// <para>Windows and Linux do this themselves when asked with <see cref="CursorLockMode.Confined"/>. macOS
    /// ignores it, so there the pointer is put back by hand. The wall stands a little inside the window rather
    /// than on its outermost row. A pointer fetched back only once it is already outside has been drawn out
    /// there for a frame, so pushing at the edge the two arrows alternate.</para></summary>
    internal static class PointerConfine
    {
        // How far inside the window the pointer is held, and so the most the system can move it in one
        // frame without carrying it out. Six is the limit. The pointer rests Band - 2 from the edge, and a
        // seventh pixel would park it on the band's boundary, where the view stops scrolling. Movement
        // wider than this in one frame still shows through.
        private const int Margin = 6;

        /// <summary>How wide the edge of the screen is where the pointer is held off it, in pixels.</summary>
        public const int Band = Margin + 2;

        /// <summary>The pointer has to be held here: a full-screen window on a Mac. A window the pointer may not
        /// leave is no way to treat a desktop, and in the editor the pointer is the editor's own.</summary>
        public static bool IsNeeded
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            => Screen.fullScreen;
#else
            => false;
#endif

        /// <summary>Holds the pointer within the window, a little inside its edges. Costs nothing while it
        /// is already there, which is nearly always.</summary>
        public static void ToWindow(GameInput input)
        {
            if (!IsNeeded || !input.PointerPresent || !Application.isFocused) return;
            int width = Screen.width, height = Screen.height;
            if (width <= 2 * Margin || height <= 2 * Margin) return;
            // A drag of the view measures how far the pointer itself went (IsoCameraController), so putting
            // it back in the middle of one would slide the world out from under the hand.
            if (input.Held(PointerButton.Tertiary) || input.Held(PointerButton.Secondary)) return;

            Vector2 at = input.PointerPosition;
            float x = Mathf.Clamp(at.x, Margin, width - 1f - Margin);
            float y = Mathf.Clamp(at.y, Margin, height - 1f - Margin);
            if (x == at.x && y == at.y) return;

            Mouse mouse = Mouse.current;
            if (mouse == null || !mouse.enabled) return;
            mouse.WarpCursorPosition(new Vector2(x, y));
            MacPointer.Reassociate(); // or the pointer, put back every frame, would stop moving at all
        }
    }
}
