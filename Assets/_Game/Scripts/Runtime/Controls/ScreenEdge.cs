using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>The edge of the screen the pointer is pushed against. The engine tests the outermost pixel of
    /// its 800×600 screen (retail 0x401F50; arcanum-ce a band of eight).</summary>
    internal static class ScreenEdge
    {
        private const int LeastBand = 2;

        /// <summary>-1, 0 or 1 on each axis, x to the right and y down; zero away from the edges and with no
        /// pointer of our own (a finger lifted, a controller, another window holding it).</summary>
        public static Vector2Int UnderPointer(GameInput input)
        {
            if (!input.PointerPresent || !Application.isFocused) return Vector2Int.zero;
            return At(input.PointerPosition, Screen.width, Screen.height, Screen.fullScreen,
                PointerConfine.IsNeeded ? PointerConfine.Band : BandOf(Screen.width, Screen.height));
        }

        /// <summary>How wide the edge is: that one pixel of 800×600 in the size it has here. On a Retina display a
        /// pointer at the very bottom is reported two pixels above it, so less would not do.</summary>
        internal static int BandOf(int width, int height)
            => Mathf.Max(LeastBand, Mathf.RoundToInt(Mathf.Min(width / 800f, height / 600f)));

        /// <summary>The edge a position touches.
        /// <para>A pointer outside the window has left for the desktop and the view stands still. In full
        /// screen it is held inside, so a position past an edge is one frame's overshoot and counts as that
        /// edge — the top of a Mac's screen especially, where the pointer pushed off it carries on into the
        /// strip macOS keeps above a full-screen window.</para></summary>
        internal static Vector2Int At(Vector2 pointer, int width, int height, bool isFullScreen, int band)
        {
            if (width <= 0 || height <= 0) return Vector2Int.zero;
            bool isOutside = pointer.x < 0f || pointer.y < 0f || pointer.x >= width || pointer.y >= height;
            if (isOutside && !isFullScreen) return Vector2Int.zero;
            return new Vector2Int(pointer.x < band ? -1 : pointer.x >= width - band ? 1 : 0,
                pointer.y < band ? 1 : pointer.y >= height - band ? -1 : 0);
        }
    }
}
