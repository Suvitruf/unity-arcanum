using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The zoom levels of the pixel-perfect camera. A scale is screen pixels per art pixel; only whole
    /// up-scales (1x, 2x, 3x ...) and whole down-scales (1/2, 1/3 ...) draw the art without resampling.
    /// A level numbers them: 1, 2, 3 ... are the up-scales, 0 is 1/2, -1 is 1/3, and so on.
    /// </summary>
    public static class PixelPerfectZoom
    {
        public const int MinLevel = -6;
        public const int MaxLevel = 12;

        /// <summary>The nearest whole scale.</summary>
        public static float Snap(float scale) => ScaleOf(LevelOf(scale));

        /// <summary>The scale one level in (<paramref name="direction"/> &gt; 0) or out (&lt; 0) from the
        /// nearest whole scale; the end of the range returns itself.</summary>
        public static float Step(float scale, int direction)
            => ScaleOf(Mathf.Clamp(LevelOf(scale) + (direction > 0 ? 1 : direction < 0 ? -1 : 0), MinLevel, MaxLevel));

        private static int LevelOf(float scale)
        {
            if (scale <= 0f) return 1;
            if (scale >= 1f) return Mathf.Max(1, Mathf.RoundToInt(scale));
            int divisor = Mathf.RoundToInt(1f / scale);
            return divisor <= 1 ? 1 : 2 - divisor;
        }

        private static float ScaleOf(int level) => level >= 1 ? level : 1f / (2 - level);
    }
}
