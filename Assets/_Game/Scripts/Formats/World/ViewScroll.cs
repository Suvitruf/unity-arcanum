using System;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// How the engine scrolls the world view (<c>scroll_start</c>, scroll.c 0x40E0A0): one step of 20×10
    /// pixels, a diagonal one of 24×12, and no farther from the player's character than its Perception
    /// allows. The directions are the engine's: 0 is up, then clockwise to 7, up-left. Offsets are in map
    /// pixels, x to the right and y down.
    /// </summary>
    public static class ViewScroll
    {
        /// <summary>Steps of the view are taken no more often than this (<c>scroll_fps_set(35)</c>, 0x401392).</summary>
        public const float Interval = 0.028f;

        private const int StepX = 20, StepY = 10, DiagonalX = 4, DiagonalY = 2;
        private const int TileWidth = 80, TileHeight = 40;

        private static readonly int[] SignX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] SignY = { -1, -1, 0, 1, 1, 1, 0, -1 };

        public readonly struct Step
        {
            public readonly int X, Y;

            /// <summary>The direction taken: at the limit of one axis a diagonal turns into the other one.</summary>
            public readonly int Direction;

            /// <summary>The view may go no farther this way.</summary>
            public readonly bool IsBlocked;

            public Step(int x, int y, int direction, bool isBlocked)
            {
                X = x;
                Y = y;
                Direction = direction;
                IsBlocked = isBlocked;
            }
        }

        /// <summary>The direction of an edge or a corner, -1 for none.</summary>
        public static int DirectionOf(int x, int y)
        {
            for (int i = 0; i < 8; i++)
                if (SignX[i] == Math.Sign(x) && SignY[i] == Math.Sign(y))
                    return i;
            return -1;
        }

        /// <summary>One step from a view whose centre is <paramref name="offsetX"/>, <paramref name="offsetY"/>
        /// away from the character. <paramref name="distance"/> is the limit in tiles
        /// (<c>scroll_distance_get</c>: Perception / 2 + 3), 0 for none.</summary>
        public static Step Take(int direction, int offsetX, int offsetY, int distance)
        {
            bool isDiagonal = (direction & 1) != 0;
            int x = SignX[direction] * (StepX + (isDiagonal ? DiagonalX : 0));
            int y = SignY[direction] * (StepY + (isDiagonal ? DiagonalY : 0));
            bool isFarX = Math.Abs(offsetX + x) >= TileWidth * distance;
            bool isFarY = Math.Abs(offsetY + y) >= TileHeight * distance;
            if (distance == 0 || (!isFarX && !isFarY) || LeadsBack(direction, offsetX, offsetY))
                return new Step(x, y, direction, false);

            if (isFarX && x != 0)
            {
                if (y == 0) return new Step(0, 0, direction, true);
                direction = y < 0 ? 0 : 4;
                x = 0;
            }
            if (isFarY && y != 0)
            {
                if (x == 0) return new Step(0, 0, direction, true);
                direction = x > 0 ? 2 : 6;
                y = 0;
            }
            return new Step(x, y, direction, false);
        }

        // The character lies that way, or one of the eight directions beside it. The engine's own test misses
        // up-left for a scroll straight up: (0 - 1) % 8 is -1 there.
        private static bool LeadsBack(int direction, int offsetX, int offsetY)
        {
            double across = -offsetX / 40.0, down = -offsetY / 20.0; // tile y - x and y + x
            int rotation = LocationMath.Rotation(0, 0, (long)Math.Round((down - across) / 2), (long)Math.Round((down + across) / 2));
            return rotation == direction || rotation == (direction + 1) % 8 || rotation == (direction + 7) % 8;
        }
    }
}
