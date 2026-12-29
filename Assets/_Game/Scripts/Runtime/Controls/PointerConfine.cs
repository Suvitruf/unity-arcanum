using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcanum.Runtime.Controls
{
    /// <summary>Holds the system pointer inside the player's window, so that the art the game gives it is
    /// the art drawn: the system only draws ours over our own window, and over anything else — the strip
    /// macOS keeps above a full-screen window on a Mac — it draws its own arrow instead.
    /// <para><see cref="CursorLockMode.Confined"/> is what this would be, and macOS does not do it, so the
    /// pointer is put back by hand. Not onto the outermost row: a pointer fetched back once it is already
    /// outside has been drawn out there already, and pushing at the edge the two arrows alternate. The wall
    /// stands a couple of pixels inside instead, where the pointer never leaves at all.</para></summary>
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
            // In the editor the window is not the Game view and the pointer is the editor's own: left be.
            if (Application.isEditor) return;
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
