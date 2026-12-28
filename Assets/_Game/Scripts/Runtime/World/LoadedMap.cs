using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The map the party stands on, with everything that belongs to it alone. A change of map makes a new one, so nothing
    /// of the old has to be cleared: sector numbers and tiles repeat between maps, and one list forgotten would answer
    /// for the wrong place.
    /// </summary>
    internal sealed class LoadedMap
    {
        /// <summary>No sector there is: the next one asked about counts as a new one.</summary>
        public static readonly Vector2Int NoSector = new Vector2Int(int.MinValue, int.MinValue);

        /// <summary>For a map that does not say how wide it is.</summary>
        public const int DefaultSectorsWide = 2000;

        /// <summary>Its folder in the archives, such as <c>maps/tarant</c>. Null before the first map.</summary>
        public readonly string Folder;

        /// <summary>The things on it. Null before the first map.</summary>
        public readonly WorldState State;

        /// <summary>The sector at the origin of the scene. The keys of the sectors below count from it.</summary>
        public Vector2Int Centre;

        /// <summary>Its width in sectors.</summary>
        public int SectorsWide = DefaultSectorsWide;

        // ── loaded sectors ────────────────────────────────────────────────────────────────────────────

        public readonly Dictionary<Vector2Int, SectorHandle> Sectors = new Dictionary<Vector2Int, SectorHandle>();

        /// <summary>The one that is being filled. Null when none is.</summary>
        public SectorHandle Arriving;

        /// <summary>Sectors that broke off. They are not tried again before the next change of map.</summary>
        public readonly HashSet<Vector2Int> FailedSectors = new HashSet<Vector2Int>();

        /// <summary>The ground of each: the art of its tiles, by sector.</summary>
        public readonly Dictionary<Vector2Int, uint[]> Ground = new Dictionary<Vector2Int, uint[]>();

        public readonly SectorCounts Counts = new SectorCounts();

        /// <summary>Which houses are open and which walls are lowered.</summary>
        public HouseView Houses;

        /// <summary>What stands in shallow water.</summary>
        public ShallowWater Water;

        /// <summary>Sectors loaded only because an event fell due there.</summary>
        public readonly HashSet<Vector2Int> EventLoads = new HashSet<Vector2Int>();

        // ── the map as a whole ────────────────────────────────────────────────────────────────────────

        /// <summary>The mobile things of its <c>.mob</c> files, by the sector they stand in.</summary>
        public readonly Dictionary<Vector2Int, List<ObjectInstance>> Mobiles = new Dictionary<Vector2Int, List<ObjectInstance>>();

        /// <summary>Jump points of <c>map.jmp</c>, by packed tile of the whole map.</summary>
        public readonly Dictionary<long, JumpPoint> JumpPoints = new Dictionary<long, JumpPoint>();

        public readonly LocationScripts Scripts = new LocationScripts();

        /// <summary>The town map of a sector, as asked for so far.</summary>
        public readonly Dictionary<long, int> TownMaps = new Dictionary<long, int>();

        // ── where the party is on it ──────────────────────────────────────────────────────────────────

        /// <summary>The sector whose sounds were asked about last, in numbers of the whole map.</summary>
        public Vector2Int HeardSector = NoSector;

        /// <summary>The tile around which the fog of the town map was lifted last.</summary>
        public Vector2Int FogTile = NoSector;

        /// <summary>Where each follower stood when the tiles were last asked for their scripts.</summary>
        public readonly Dictionary<WorldObject, Vector2Int> FollowerTiles = new Dictionary<WorldObject, Vector2Int>();

        /// <summary>How many missiles of each shooter are still on their way.</summary>
        public readonly Dictionary<WorldObject, int> WeaponFlights = new Dictionary<WorldObject, int>();

        /// <summary>Before the first map.</summary>
        public LoadedMap()
        {
        }

        public LoadedMap(string folder, WorldState state)
        {
            Folder = folder;
            State = state;
        }
    }

    /// <summary>How much of what was put on a map, for the log.</summary>
    internal sealed class SectorCounts
    {
        public int Lights, Walls, Scenery, Portals, Critters, Containers, GroundItems, Unresolved;
    }

    /// <summary>The scripts of sectors and tiles of a map. A sector's runs when the hero enters it, a tile's when a critter
    /// steps on it. Both are registered as the sectors load.</summary>
    internal sealed class LocationScripts
    {
        public readonly Dictionary<long, int> Sectors = new Dictionary<long, int>();
        public readonly Dictionary<long, int> Tiles = new Dictionary<long, int>();
        public readonly Dictionary<long, WorldObject.ScriptSlotState> SectorSlots = new Dictionary<long, WorldObject.ScriptSlotState>();
        public readonly Dictionary<long, WorldObject.ScriptSlotState> TileSlots = new Dictionary<long, WorldObject.ScriptSlotState>();

        /// <summary>Sectors whose scripts are known, whether they have any or not.</summary>
        public readonly HashSet<Vector2Int> Known = new HashSet<Vector2Int>();

        /// <summary>The sector the hero is in, and whether its script has run since.</summary>
        public long Occupied = long.MinValue;
        public bool HasRun;

        /// <summary>The hero was set down on a tile whose script has not been asked for yet: its sector is not in.</summary>
        public bool IsArrivalPending;
    }
}
