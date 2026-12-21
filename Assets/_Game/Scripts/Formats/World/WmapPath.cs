using System;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// The world map's path between two sectors — engine <c>wmap_path_make</c> (path.c:782, retail
    /// 0x4207D0) with its two helpers (0x420900, 0x4209C0). One world-map pixel is one sector, and a
    /// route leg is a list of steps to a neighbouring sector, one direction (0…7) per step.
    /// <para>The walk is greedy: every step goes in the direction of the destination. When the next
    /// sector is closed — blocked in <c>map.sbf</c>, or a blocking terrain with no sector file of its
    /// own — the walk looks along the same straight line for the first open sector and searches a way
    /// round to it inside a 16×16 window; no way round, no path. The engine then says "Your path is
    /// blocked" and refuses the waypoint.</para>
    /// <para>One retail accident is not reproduced: after a way round, retail leaves one byte of its
    /// direction buffer unwritten and counts it as a step, so the party takes one step in a stale
    /// direction there (0x4208AB; documentation_unity/gameplay-options.md).</para>
    /// </summary>
    public sealed class WmapPath
    {
        /// <summary>The engine's direction buffer for a whole route (<c>byte_64E828[5000]</c>).</summary>
        public const int MaxSteps = 5000;

        private const int Window = 16;          // the way-round search works in a 16×16 block of sectors
        private const short Unreachable = short.MinValue;

        private readonly int _limitX;
        private readonly int _limitY;
        private readonly Func<int, int, bool> _closed;
        private readonly short[] _cost = new short[Window * Window];
        private readonly int[] _back = new int[Window * Window];

        /// <param name="limitX">The map's width in sectors (<c>sector_limit_x</c>).</param>
        /// <param name="limitY">The map's height in sectors.</param>
        /// <param name="closed">Whether a sector cannot be entered: <c>sector_is_blocked(sec) ||
        /// (!sector_exists(sec) &amp;&amp; terrain_is_blocked(sec))</c>.</param>
        public WmapPath(int limitX, int limitY, Func<int, int, bool> closed)
        {
            _limitX = limitX;
            _limitY = limitY;
            _closed = closed ?? throw new ArgumentNullException(nameof(closed));
        }

        /// <summary>Engine <c>sector_rot</c> (sector.c:610): the direction from sector a towards sector b —
        /// diagonal unless the shorter of the two distances is under half the longer one.</summary>
        public static int Rotation(int ax, int ay, int bx, int by)
        {
            int dx = bx - ax, dy = by - ay;
            int ddx = 2 * Math.Abs(dx), ddy = 2 * Math.Abs(dy);
            int sx = Math.Sign(dx), sy = Math.Sign(dy);
            if (ddx > ddy)
            {
                if (ddy - ddx / 2 < 0) sy = 0;
            }
            else if (ddx - ddy / 2 < 0)
            {
                sx = 0;
            }
            return Direction(sx, sy);
        }

        // The eight directions of sector_in_dir (sector.c:682): 0 = (−1,−1), then round by x−, y+, x+, y−.
        private static int Direction(int sx, int sy)
        {
            if (sy > 0) return sx < 0 ? 2 : sx > 0 ? 4 : 3;
            if (sy == 0) return sx < 0 ? 1 : 5;
            return sx < 0 ? 0 : sx > 0 ? 6 : 7;
        }

        /// <summary>The neighbour of a sector in a direction (<c>sector_in_dir</c>), without the map's
        /// limits.</summary>
        public static void Neighbour(int x, int y, int direction, out int nx, out int ny)
        {
            nx = x;
            ny = y;
            switch (direction)
            {
                case 0: nx--; ny--; break;
                case 1: nx--; break;
                case 2: nx--; ny++; break;
                case 3: ny++; break;
                case 4: nx++; ny++; break;
                case 5: nx++; break;
                case 6: nx++; ny--; break;
                case 7: ny--; break;
            }
        }

        private bool TryStep(int x, int y, int direction, out int nx, out int ny)
        {
            Neighbour(x, y, direction, out nx, out ny);
            return nx >= 0 && nx < _limitX && ny >= 0 && ny < _limitY;
        }

        private bool Closed(int x, int y) => x < 0 || x >= _limitX || y < 0 || y >= _limitY || _closed(x, y);

        /// <summary>Makes the path and writes its directions to <paramref name="steps"/> from
        /// <paramref name="start"/> on, at most <paramref name="max"/> of them. Returns the number of
        /// steps — 0 when there is no path, and also when the two sectors are the same one (the engine
        /// refuses both alike).</summary>
        public int Make(int fromX, int fromY, int toX, int toY, byte[] steps, int start, int max)
        {
            int x = fromX, y = fromY;
            int count = 0;
            while (count < max && (x != toX || y != toY))
            {
                int direction = Rotation(x, y, toX, toY);
                if (TryStep(x, y, direction, out int nx, out int ny) && !Closed(nx, ny))
                {
                    steps[start + count++] = (byte)direction;
                    x = nx;
                    y = ny;
                    continue;
                }

                int round = WayRound(x, y, toX, toY, steps, start + count, max - count, out nx, out ny);
                if (round == 0) break;
                count += round;
                x = nx;
                y = ny;
            }
            return x == toX && y == toY ? count : 0;
        }

        // sub_420900: follow the straight line through the closed sectors to the first open one, then
        // search a way round to it. 0 = the line ends in a closed destination, or there is no way round.
        private int WayRound(int fromX, int fromY, int toX, int toY, byte[] steps, int start, int max, out int endX, out int endY)
        {
            int x = fromX, y = fromY;
            endX = fromX;
            endY = fromY;
            while (x != toX || y != toY)
            {
                if (!TryStep(x, y, Rotation(x, y, toX, toY), out int nx, out int ny)) return 0;
                if (!Closed(nx, ny))
                {
                    endX = nx;
                    endY = ny;
                    return Search(fromX, fromY, nx, ny, steps, start, max);
                }
                x = nx;
                y = ny;
            }
            return 0;
        }

        // sub_4209C0: a best-first search between two sectors under 8 apart on both axes, in a 16×16
        // window centred on them. A step costs 10, a change of direction 1 more; the estimate is ten
        // times the larger axis distance. Open nodes have a positive cost, closed ones a negative one.
        private int Search(int fromX, int fromY, int toX, int toY, byte[] steps, int start, int max)
        {
            int dx = Math.Abs(fromX - toX), dy = Math.Abs(fromY - toY);
            if (dx >= 8 || dy >= 8) return 0;
            int originX = Math.Min(fromX, toX) - (Window - dx) / 2;
            int originY = Math.Min(fromY, toY) - (Window - dy) / 2;
            int startIndex = fromX - originX + (fromY - originY) * Window;
            int target = toX - originX + (toY - originY) * Window;

            Array.Clear(_cost, 0, _cost.Length);
            _cost[startIndex] = 1;
            _back[startIndex] = -1;

            while (true)
            {
                int current = -1, best = 0;
                for (int i = 0; i < _cost.Length; i++)
                {
                    if (_cost[i] <= 0) continue;
                    int estimate = _cost[i] + Estimate(i, target);
                    if (estimate / 10 > max)
                    {
                        _cost[i] = Unreachable;
                        continue;
                    }
                    if (current == -1 || estimate < best)
                    {
                        best = estimate;
                        current = i;
                    }
                }
                if (current == -1) return 0;
                if (current == target) break;

                int cx = originX + current % Window, cy = originY + current / Window;
                for (int direction = 0; direction < 8; direction++)
                {
                    if (!TryStep(cx, cy, direction, out int nx, out int ny)) continue;
                    int wx = nx - originX, wy = ny - originY;
                    if (wx < 0 || wx >= Window || wy < 0 || wy >= Window) continue;
                    int neighbour = wx + wy * Window;
                    if (_cost[neighbour] == Unreachable) continue;
                    if (Closed(nx, ny))
                    {
                        _cost[neighbour] = Unreachable;
                        continue;
                    }

                    int cost = 10 + _cost[current];
                    if (_back[current] != -1 && Between(_back[current], current) != direction) cost++;
                    short known = _cost[neighbour];
                    if (known == 0 || (known > 0 && known > cost) || (known < 0 && -known > cost))
                    {
                        _cost[neighbour] = (short)cost;
                        _back[neighbour] = current;
                    }
                }
                _cost[current] = (short)-_cost[current];
            }

            int length = 0;
            for (int at = _back[target]; at != -1; at = _back[at]) length++;
            if (length > max) return 0;
            for (int i = length - 1, at = target; i >= 0; i--)
            {
                steps[start + i] = (byte)Between(_back[at], at);
                at = _back[at];
            }
            return length;
        }

        private static int Estimate(int from, int to)
            => 10 * Math.Max(Math.Abs(from % Window - to % Window), Math.Abs(from / Window - to / Window));

        // sub_420110: the direction between two neighbouring cells of the window.
        private static int Between(int from, int to)
            => Direction(Math.Sign(to % Window - from % Window), Math.Sign(to / Window - from / Window));
    }
}
