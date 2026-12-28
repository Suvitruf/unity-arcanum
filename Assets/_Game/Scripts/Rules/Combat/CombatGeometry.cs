using System;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// Tile-space helpers for reach and line of sight, so the same "in attack range?" test covers melee
    /// (range 1 = adjacent) and ranged (range N, with a clear line). LOS uses the walkability grid as a
    /// see-through proxy (walls block both movement and sight) — good enough until a dedicated sight grid.
    /// </summary>
    public static class CombatGeometry
    {
        /// <summary>Chebyshev tile distance (8-direction), matching the adjacency rule used elsewhere.</summary>
        public static int TileDistance(Vector2Int a, Vector2Int b) => Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));

        /// <summary>True if no blocking tile sits between <paramref name="a"/> and <paramref name="b"/>
        /// (endpoints excluded). Bresenham line over the walkability grid (<c>walkable(gx, gy)</c>).</summary>
        public static bool LineOfSight(Vector2Int a, Vector2Int b, Func<int, int, bool> walkable)
        {
            int x0 = a.x, y0 = a.y, x1 = b.x, y1 = b.y;
            int dx = Mathf.Abs(x1 - x0), dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx - dy;

            while (true)
            {
                bool endpoint = (x0 == a.x && y0 == a.y) || (x0 == b.x && y0 == b.y);
                if (!endpoint && !walkable(x0, y0)) return false;
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
            }
            return true;
        }

        /// <summary>The length of a straight path on the screen: pixels along the longer axis.</summary>
        public static int PathPixels(Vector2Int way) => Mathf.Max(40 * Mathf.Abs(way.y - way.x), 20 * Mathf.Abs(way.x + way.y));

        /// <summary>The original keeps a path in 200 bytes, two for every ten pixels (0x420330). A longer one is none, and
        /// nobody shoots or casts so far (0x4ADE82).</summary>
        public static bool HasStraightPath(Vector2Int a, Vector2Int b) => PathPixels(b - a) < 1000;

        /// <summary>Within <paramref name="range"/> tiles and a clear line — the attack-reach test for any weapon (0x429960).</summary>
        public static bool InAttackRange(Vector2Int a, Vector2Int b, int range, Func<int, int, bool> walkable)
            => TileDistance(a, b) <= Mathf.Max(1, range) && (range <= 1 || (HasStraightPath(a, b) && LineOfSight(a, b, walkable)));
    }
}
