using System;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// The optional zoom of the world view. NOT in the engine, whose isometric view has one scale
    /// (<c>location_set_view_options</c>, location.c:97: the zoom belongs to the editor's view from above): a
    /// divergence, off by default. The view moves in whole levels, because the art stays sharp only at a
    /// whole number of screen pixels for one of its own, or of its own for one of the screen. Level 0 is the
    /// engine's 1:1, level 1 twice the size, level -1 half of it.
    /// </summary>
    public static class ViewZoom
    {
        /// <summary>Screen pixels for one pixel of the art at a level.</summary>
        public static float Scale(int level) => level >= 0 ? level + 1 : 1f / (1 - level);

        /// <summary>The level whose scale is nearest to <paramref name="scale"/>.</summary>
        public static int LevelOf(float scale)
            => scale >= 1f ? (int)Math.Round(scale) - 1 : 1 - (int)Math.Round(1f / Math.Max(scale, 0.01f));
    }
}
