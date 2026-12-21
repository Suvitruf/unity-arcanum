using System;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// The optional zoom of the world-map view. NOT in the engine, whose world map is always drawn one
    /// map pixel per screen pixel (see <see cref="WmapView"/>): a divergence, off by default. The zoom
    /// moves in whole levels so that level 0 is exactly the engine's 1:1 view; everything else about
    /// the view (offsets in whole map pixels, the same clamping) stays the engine's.
    /// </summary>
    public static class WmapZoom
    {
        public const int MinLevel = -7, MaxLevel = 5;

        /// <summary>The largest magnification.</summary>
        public const float MaxFactor = 3f;

        private const double LevelRatio = 1.25;

        /// <summary>The scale of a zoom level: 1.25 per level, never past <see cref="MaxFactor"/> and
        /// never so small that the map stops covering the view.</summary>
        public static float Factor(int level, int viewWidth, int viewHeight, int mapWidth, int mapHeight)
        {
            if (level == 0 || mapWidth <= 0 || mapHeight <= 0) return 1f;
            double factor = Math.Pow(LevelRatio, level);
            double cover = Math.Min(1.0, Math.Max((double)viewWidth / mapWidth, (double)viewHeight / mapHeight));
            if (factor < cover) factor = cover;
            if (factor > MaxFactor) factor = MaxFactor;
            return (float)factor;
        }

        /// <summary>The lowest level that still changes the scale. Every level below it is held at the
        /// scale where the map just covers the view, so the zoom stops here (0 for a map no larger than
        /// the view, which never shrinks).</summary>
        public static int WidestLevel(int viewWidth, int viewHeight, int mapWidth, int mapHeight)
        {
            float widest = Factor(MinLevel, viewWidth, viewHeight, mapWidth, mapHeight);
            int level = MinLevel;
            while (level < 0 && Factor(level + 1, viewWidth, viewHeight, mapWidth, mapHeight) == widest) level++;
            return level;
        }

        /// <summary>How many map pixels a view of <paramref name="viewSize"/> screen pixels spans, rounded
        /// up — so a scroll offset clamped with it never shows anything beyond the map.</summary>
        public static int ViewSpan(int viewSize, float zoom)
            => zoom == 1f ? viewSize : (int)Math.Ceiling(viewSize / (double)zoom - 1e-4);

        /// <summary>A scroll step given in screen pixels, in map pixels: the view moves at the same pace
        /// on screen whatever the zoom. Keeps the sign; a non-zero step is at least one map pixel.</summary>
        public static int ScrollStep(int step, float zoom)
        {
            if (step == 0 || zoom == 1f) return step;
            int size = Math.Max(1, (int)Math.Round(Math.Abs(step) / (double)zoom));
            return step < 0 ? -size : size;
        }

        /// <summary>A hit box's half-size given in screen pixels, in map pixels: the marks keep their
        /// size on screen when the picture zooms, and so do the boxes that answer the cursor.</summary>
        public static int HitHalfSize(int half, float zoom)
            => zoom == 1f ? half : Math.Max(1, (int)Math.Round(half / (double)zoom));
    }
}
