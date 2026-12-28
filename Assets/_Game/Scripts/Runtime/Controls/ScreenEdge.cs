using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>The edge of the screen the pointer is pushed against. The engine tests the outermost pixel of
    /// its 800×600 screen (retail 0x401F50; arcanum-ce a band of eight).</summary>
    internal static class ScreenEdge
    {
        /// <summary>-1, 0 or 1 on each axis, x to the right and y down; zero away from the edges, outside the
        /// window and without a pointer (a finger lifted, a controller).</summary>
        public static Vector2Int UnderPointer(GameInput input)
        {
            Vector2 mouse = input.PointerPosition;
            if (!input.PointerPresent || mouse.x < 0 || mouse.y < 0 || mouse.x >= Screen.width || mouse.y >= Screen.height)
                return Vector2Int.zero;
            return new Vector2Int(mouse.x <= 1 ? -1 : mouse.x >= Screen.width - 2 ? 1 : 0,
                mouse.y <= 1 ? 1 : mouse.y >= Screen.height - 2 ? -1 : 0);
        }
    }
}
