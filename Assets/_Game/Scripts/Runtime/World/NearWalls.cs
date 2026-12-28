using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Where a wall is seen through: towards its left end, its right end, or all of it
    /// (<c>OWAF_TRANS_LEFT</c>, <c>OWAF_TRANS_RIGHT</c>).</summary>
    [Flags]
    internal enum SeeThrough
    {
        None = 0,
        Left = 1,
        Right = 2,
        Both = Left | Right,
    }

    /// <summary>
    /// Finds the walls that stand between the player and the viewer (arcanum-ce <c>wallcheck.c</c>). A wall runs through
    /// the middle of the 4x4 blocks that roofs are laid on. The stretches of four tiles from one middle to the next (the
    /// edges), up to 16 tiles before the player, are asked in a fixed order, and one that is walled from end to end spares
    /// others: their walls stay whole.
    /// </summary>
    internal sealed class NearWalls
    {
        private const ulong None = 0;
        private const uint Gone = 0x3; // OF_DESTROYED, OF_OFF

        // On the screen both lead to the right.
        private static readonly Vector2Int Down = new Vector2Int(0, 1), Up = new Vector2Int(-1, 0);

        // By the place in the block, [y, x]. The bits are its sides: low y, low x, high y, high x (0x5A3E94).
        private static readonly int[,] Quarters = { { 3, 1, 1, 9 }, { 2, 3, 9, 8 }, { 2, 6, 12, 8 }, { 6, 4, 4, 12 } };

        // The left end of each edge, whether it lies before the player, and which edges it spares: always, and from a
        // place at each of the four sides of the block (0x5A3EA8, 0x5A3FF0).
        private static readonly Edge[] Edges =
        {
            new Edge(4, 0, Down, true, Set(4, 6, 10, 12, 14, 20, 26, 28, 30, 32), Set(11, 31, 33), None, Set(18, 22), Set(11, 18, 22, 31, 33)),
            new Edge(4, 4, Up, true, Set(5, 7, 11, 13, 15, 21, 27, 29, 31, 33), None, Set(10, 30, 32), Set(10, 19, 23, 30, 32), Set(19, 23)),
            new Edge(4, 0, Up, false, Set(8, 17, 18, 22, 24), Set(26), Set(26)),
            new Edge(0, 0, Down, false, Set(9, 16, 19, 23, 25), Set(27), Set(27)),
            new Edge(8, 4, Up, true, Set(10, 30, 32), Set(11, 31, 33), None, None, Set(11, 31, 33)),
            new Edge(4, 4, Down, true, Set(31, 33), None, Set(10, 11, 30, 32), Set(10, 11, 30, 32)),
            new Edge(8, 0, Down, true, Set(14, 20, 28)),
            new Edge(4, 8, Up, true, Set(15, 21, 29)),
            new Edge(4, -4, Down, true, Set(18, 22), Set(26), Set(26)),
            new Edge(0, 4, Up, true, Set(19, 23), Set(27), Set(27)),
            new Edge(8, 4, Down, true, Set(30, 32)),
            new Edge(8, 8, Up, true, Set(31, 33)),
            new Edge(8, 0, Up, false, Set(26), None, None, Set(22), Set(22)),
            new Edge(0, 4, Down, false, Set(27), None, None, Set(23), Set(23)),
            new Edge(12, 0, Down, true, Set(28)),
            new Edge(4, 12, Up, true, Set(29)),
            new Edge(-4, 0, Down, false, Set(25)),
            new Edge(4, -4, Up, false, Set(24)),
            new Edge(8, -4, Up, false, Set(22)),
            new Edge(-4, 4, Down, false, Set(23)),
            new Edge(12, 4, Up, true, None, Set(30), None, None, Set(30)),
            new Edge(4, 8, Down, true, None, None, Set(31), Set(31)),
            new Edge(8, -8, Down, true),
            new Edge(-4, 8, Up, true),
            new Edge(4, -8, Down, true),
            new Edge(-4, 4, Up, true),
            new Edge(8, -4, Down, true),
            new Edge(0, 8, Up, true),
            new Edge(16, 4, Up, true),
            new Edge(4, 12, Down, true),
            new Edge(12, 4, Down, true),
            new Edge(8, 12, Up, true),
            new Edge(12, 8, Up, true),
            new Edge(8, 8, Down, true),
        };

        private readonly WorldState _world;
        private readonly Dictionary<WorldObject, SeeThrough> _found = new Dictionary<WorldObject, SeeThrough>();
        private Vector2Int _origin;
        private int _quarter; // 0: nobody has looked yet

        public NearWalls(WorldState world) => _world = world;

        public Dictionary<WorldObject, SeeThrough> Found => _found;

        /// <summary>One at a far side of its tile (<c>object_render_check_rotation</c>).</summary>
        public static bool IsFar(WorldObject wall) => RotationOf(wall) is < 2 or > 5;

        /// <summary>The player has come to a tile (<c>wallcheck_recalc</c>, 0x437E50). False if nothing changes by it: at
        /// the same side of the same block the walls stay as they were found.</summary>
        public bool LookFrom(Vector2Int tile)
        {
            int column = (tile.x - 2) & 3, row = (tile.y - 2) & 3;
            bool isAtColumn = column == 0;
            if ((isAtColumn || row == 0) && _world.ObjectsAt(tile) is List<WorldObject> here)
            {
                // A wall on the very tile parts two blocks, and the player is before it or behind it.
                foreach (WorldObject body in here)
                {
                    if (!IsWall(body)) continue;
                    int side = RotationOf(body) / 2;
                    if (side == 2 && isAtColumn)
                    {
                        column = 3;
                        tile.x--;
                    }
                    else if (side == 1)
                    {
                        row = 3;
                        tile.y--;
                    }
                }
            }

            var origin = new Vector2Int(tile.x - column, tile.y - row);
            int quarter = Quarters[row, column];
            if (origin == _origin && (quarter & _quarter) != 0) return false;
            _origin = origin;
            _quarter = quarter;
            LookAgain();
            return true;
        }

        /// <summary>From the same place: walls came or went.</summary>
        public void LookAgain()
        {
            _found.Clear();
            if (_quarter == 0) return;
            ulong spared = 0;
            for (int i = 0; i < Edges.Length; i++)
            {
                if ((spared >> i & 1) != 0) continue;
                Edge edge = Edges[i];
                Vector2Int start = _origin + edge.Start;
                int walled = 0;
                for (int step = 1; step < 4; step++)
                {
                    WorldObject wall = FirstWall(start + step * edge.Step);
                    if (!wall) continue;
                    walled++;
                    if (edge.IsBefore) Add(wall, SeeThrough.Both);
                }

                if (walled == 3) spared |= edge.SparedFrom(_quarter);
                if (walled == 0 || !edge.IsBefore) continue;
                AddEnd(start, edge.Step, SeeThrough.Right);
                AddEnd(start + 4 * edge.Step, edge.Step, SeeThrough.Left);
            }
        }

        /// <summary><c>wallcheck_reset</c>: the player is taken elsewhere.</summary>
        public void Forget()
        {
            _found.Clear();
            _quarter = 0;
        }

        private static ulong Set(params int[] edges)
        {
            ulong set = 0;
            foreach (int edge in edges) set |= 1ul << edge;
            return set;
        }

        private static int RotationOf(WorldObject wall) => (int)(wall.ArtId >> 11) & 7;

        private static bool IsWall(WorldObject body) => body.Type == ObjectType.Wall && !body.Off && (body.ObjectFlags & Gone) == 0;

        private WorldObject FirstWall(Vector2Int tile)
        {
            if (_world.ObjectsAt(tile) is not List<WorldObject> here) return null;
            foreach (WorldObject body in here)
                if (IsWall(body)) return body;
            return null;
        }

        // At a corner every wall counts that runs along the edge.
        private void AddEnd(Vector2Int tile, Vector2Int step, SeeThrough towards)
        {
            if (_world.ObjectsAt(tile) is not List<WorldObject> here) return;
            foreach (WorldObject body in here)
                if (IsWall(body) && ((RotationOf(body) & 2) == 0) == (step == Down)) Add(body, towards);
        }

        private void Add(WorldObject wall, SeeThrough towards) => _found[wall] = _found.TryGetValue(wall, out SeeThrough known) ? known | towards : towards;

        private readonly struct Edge
        {
            public readonly Vector2Int Start, Step;
            public readonly bool IsBefore;
            private readonly ulong _always, _fromLowY, _fromLowX, _fromHighY, _fromHighX;

            public Edge(int x, int y, Vector2Int step, bool isBefore, ulong always = None, ulong fromLowY = None, ulong fromLowX = None,
                ulong fromHighY = None, ulong fromHighX = None)
            {
                Start = new Vector2Int(x, y);
                Step = step;
                IsBefore = isBefore;
                _always = always;
                _fromLowY = fromLowY;
                _fromLowX = fromLowX;
                _fromHighY = fromHighY;
                _fromHighX = fromHighX;
            }

            public ulong SparedFrom(int quarter)
                => _always | ((quarter & 1) != 0 ? _fromLowY : None) | ((quarter & 2) != 0 ? _fromLowX : None)
                    | ((quarter & 4) != 0 ? _fromHighY : None) | ((quarter & 8) != 0 ? _fromHighX : None);
        }
    }
}
