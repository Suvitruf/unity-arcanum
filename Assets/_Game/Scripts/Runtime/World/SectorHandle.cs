using System.Collections.Generic;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// A loaded sector's runtime footprint, so streaming can unload exactly what it added: the scene
    /// subtree, the world objects it registered, the tiles it blocked, and its roofs.
    /// </summary>
    public sealed class SectorHandle
    {
        public int LightScheme;
        public int MusicScheme;               // sounds of the sector's own; 0 and 0 = it has none
        public int AmbientScheme;
        public int AptitudeAdjustment;
        public Vector2Int Sector;             // (dx,dy) relative to the start sector
        internal System.IDisposable Terrain;
        public GameObject Root;               // the sector's GameObject subtree
        internal List<SectorReader.SectorLight> Lights;
        internal float LightStartTime;
        public readonly List<WorldObject> Objects = new List<WorldObject>();
        public readonly List<Vector2Int> Blocked = new List<Vector2Int>();
        internal readonly List<Roof> Roofs = new List<Roof>();
    }
}
