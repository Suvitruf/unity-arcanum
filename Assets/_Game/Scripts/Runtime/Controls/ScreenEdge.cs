using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>The edge of the screen the pointer is pushed against. The engine tests the outermost pixel of
    /// its 800×600 screen (retail 0x401F50; arcanum-ce a band of eight).</summary>
    internal static class ScreenEdge
    {
        private const int Band = 8; // arcanum-ce's band, wider than retail's single outermost pixel

        /// <summary>-1, 0 or 1 on each axis, x to the right and y down; zero away from the edges and with no
        /// pointer of our own (a finger lifted, a controller, another window holding it).
        /// <para>A pointer the system reports past the edge of the window is pushed against that edge, not
        /// away from it, so the position is clamped into the window instead of being thrown away. Only the
        /// left, right and bottom edges are hard stops on a desktop — the mouse pushed off the top goes on
        /// into the menu bar above a full-screen window, and reported past <see cref="Screen.height"/> it
        /// used to read as "no edge": the one edge the view never scrolled at.</para></summary>
        public static Vector2Int UnderPointer(GameInput input)
        {
            int width = Screen.width, height = Screen.height;
            if (!input.PointerPresent || !Application.isFocused || width <= 0 || height <= 0)
                return Vector2Int.zero;

            Vector2 mouse = input.PointerPosition;
            float x = Mathf.Clamp(mouse.x, 0f, width), y = Mathf.Clamp(mouse.y, 0f, height);
            return new Vector2Int(x < Band ? -1 : x > width - Band ? 1 : 0,
                y < Band ? 1 : y > height - Band ? -1 : 0);
        }
    }
}
