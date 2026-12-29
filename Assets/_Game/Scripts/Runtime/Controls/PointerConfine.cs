using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcanum.Runtime.Controls
{
    /// <summary>Holds the system pointer inside the player's window, so that the art the game gives it is
    /// the art drawn: the system only draws ours over our own window, and over anything else — the menu bar
    /// a full-screen window on a Mac leaves above itself — it draws its own arrow instead.
    /// <para><see cref="CursorLockMode.Confined"/> is what this would be, and it is what macOS does not do,
    /// so the pointer is put back by hand. Not onto the outermost row, though: the system moves the pointer
    /// and draws it whenever it likes, so a pointer only fetched back once it is already outside has
    /// already been drawn out there, and pushing at the edge the two arrows alternate. The wall stands a
    /// couple of pixels inside the window instead, where ordinary movement does not cross it in one frame
    /// and the pointer never leaves at all. Well within the band <see cref="ScreenEdge"/> watches, so the
    /// view scrolls at every edge all the same.</para></summary>
    internal static class PointerConfine
    {
        // How far inside the window the pointer is held: the most the system can move it in one frame and
        // still not carry it out. Six is as far as it may stand — the pointer rests at Band - 2 from the
        // edge, and a seventh pixel would park it on the band's own boundary, where the view would no
        // longer scroll at all. A single frame's movement wider than this still shows through.
        private const int Margin = 6;

        /// <summary>Holds the pointer within the window, a little inside its edges. Costs nothing while it
        /// is already there, which is nearly always.</summary>
        public static void ToWindow(GameInput input)
        {
            int width = Screen.width, height = Screen.height;
            if (!input.PointerPresent || !Application.isFocused
                || width <= 2 * Margin || height <= 2 * Margin) return;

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
