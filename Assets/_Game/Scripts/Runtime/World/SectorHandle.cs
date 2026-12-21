using System.Collections.Generic;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// A loaded sector's runtime footprint, so streaming can unload exactly what it added: the scene
    /// subtree, the world objects it registered, the tiles it blocked, and its roof cells.
    /// </summary>
    public sealed class SectorHandle
    {
        public int LightScheme;
        public int AptitudeAdjustment;
        public Vector2Int Sector;             // (dx,dy) relative to the start sector
        internal System.IDisposable Terrain;
        public GameObject Root;               // the sector's GameObject subtree
        internal List<SectorReader.SectorLight> Lights;
        internal float LightStartTime;
        public readonly List<WorldObject> Objects = new List<WorldObject>();
        public readonly List<Vector2Int> Blocked = new List<Vector2Int>();
        public readonly List<(SpriteRenderer sr, Vector2Int cell)> RoofCells = new List<(SpriteRenderer, Vector2Int)>();
    }
}
