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
        /// <para>A pointer outside the window has left for the desktop and the view stands still. In full
        /// screen it is held inside (<see cref="PointerConfine"/>), so a position past an edge is one
        /// frame's overshoot and the clamp reads it as that edge — the top especially, where the pointer
        /// pushed off it carries on into the strip macOS keeps above a full-screen window.</para></summary>
        public static Vector2Int UnderPointer(GameInput input)
        {
            int width = Screen.width, height = Screen.height;
            if (!input.PointerPresent || !Application.isFocused || width <= 0 || height <= 0)
                return Vector2Int.zero;

            Vector2 mouse = input.PointerPosition;
            bool isOutside = mouse.x < 0f || mouse.y < 0f || mouse.x > width || mouse.y > height;
            if (isOutside && !Screen.fullScreen) return Vector2Int.zero;

            float x = Mathf.Clamp(mouse.x, 0f, width), y = Mathf.Clamp(mouse.y, 0f, height);
            return new Vector2Int(x < Band ? -1 : x > width - Band ? 1 : 0,
                y < Band ? 1 : y > height - Band ? -1 : 0);
        }
    }
}
