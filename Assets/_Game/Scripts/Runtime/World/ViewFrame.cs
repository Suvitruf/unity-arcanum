namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Where the engine's view has its middle. The normal interface leaves the world an area 400 high of the
    /// 600, and the engine halves that height without the 41 rows of the top bar over it
    /// (<c>location_resize</c> 0x4B8540, <c>location_calc_dist_from_screen_center</c> 0x4B8940): the tile the
    /// view is centred on has its top corner at 200, and who stands on it has the feet at 220. So the middle of
    /// the view lies above the middle of the screen, clear of the bottom bar and of the replies of a talk.
    /// <para>Everything is a share of the height of the screen; the interface keeps to that height too.</para>
    /// </summary>
    internal static class ViewFrame
    {
        private const float Height = 600f, Feet = 220f, LensMiddle = 185f; // the lens copies {311, 96, 178, 178}, 0x5C63B0

        /// <summary>The feet of the one the view is centred on, from the lower edge of the screen, 0 to 1.</summary>
        public const float Middle = 1f - Feet / Height;

        /// <summary>From the middle of the screen up to the middle of the view, for a camera of that size
        /// (half the height it shows).</summary>
        public static float Rise(float size) => size * 2f * (Middle - 0.5f);

        /// <summary>From the feet of the one the view is centred on up to the middle of the lens, the round
        /// picture of a window that shows a part of the view.</summary>
        public static float LensRise(float size) => size * 2f * (Feet - LensMiddle) / Height;

        /// <summary>The engine measures the scrolling from that top corner to the middle of the character's tile
        /// (<c>scroll_start</c>, 0x40E1D8), so many pixels of the map. The view goes that much less far up than down.</summary>
        public const int ScrollRise = 20;
    }
}
