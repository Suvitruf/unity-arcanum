using System;

namespace Arcanum.Formats.World
{
    /// <summary>Tile-grid helpers ported from the engine's <c>location.c</c>.</summary>
    public static class LocationMath
    {
        /// <summary>
        /// The compass rotation (0–7) from one tile to another — engine <c>location_rot</c> (0x4B8D50). The
        /// minor axis is dropped when it is less than half the major one, so the result snaps to the
        /// nearest of eight directions; a zero delta gives 5.
        /// </summary>
        public static int Rotation(long fromX, long fromY, long toX, long toY)
        {
            int dx = (int)toX - (int)fromX;
            int dy = (int)toY - (int)fromY;
            int ddx = 2 * Math.Abs(dx);
            int ddy = 2 * Math.Abs(dy);
            int sx = Math.Sign(dx);
            int sy = Math.Sign(dy);

            if (ddx > ddy)
            {
                if (ddy - ddx / 2 < 0) sy = 0;
            }
            else if (ddx - ddy / 2 < 0)
            {
                sx = 0;
            }

            if (sy >= 0)
            {
                if (sx >= 0) return sy > 0 ? (sx > 0 ? 4 : 3) : 5;
                return sy > 0 ? 2 : 1;
            }

            if (sx > -1) return sx > 0 ? 6 : 7;
            return 0;
        }

        /// <summary>Tile distance — engine <c>location_dist</c> (0x4B96F0): the larger of the two axis
        /// deltas.</summary>
        public static long Distance(long fromX, long fromY, long toX, long toY)
            => Math.Max(Math.Abs(toX - fromX), Math.Abs(toY - fromY));
    }
}
