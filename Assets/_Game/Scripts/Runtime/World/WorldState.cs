using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The runtime world: every <see cref="WorldObject"/>, indexed by tile, plus the per-tile
    /// walkability grid (sector block mask + wall/object blockers) and loaded bounds. Single source
    /// of truth queried by pathfinding, hover, and interaction — object state lives here, not in the
    /// immutable file data.
    /// </summary>
    public sealed class WorldState
    {
        private static readonly ProfilerMarker HoverMarker = new ProfilerMarker("Arcanum.Sector.Hover");
        private readonly Dictionary<Vector2Int, List<WorldObject>> _pickBuckets = new Dictionary<Vector2Int, List<WorldObject>>();
        private long _nextPickOrder;
        private static readonly ProfilerMarker RemoveObjectMarker = new ProfilerMarker("Arcanum.Sector.RemoveObject");

        internal System.Func<WorldObject, int, int> StatAdjustment;
        private readonly List<WorldObject> _objects = new List<WorldObject>();
        private readonly List<WorldObject> _groundItems = new List<WorldObject>();
        internal IReadOnlyList<WorldObject> GroundItems => _groundItems;
        private readonly List<WorldObject> _lightEmitters = new List<WorldObject>();
        internal IReadOnlyList<WorldObject> LightEmitters => _lightEmitters;
        internal int LightRevision { get; private set; }
        private readonly Dictionary<Vector2Int, List<WorldObject>> _byTile = new Dictionary<Vector2Int, List<WorldObject>>();
        private readonly Dictionary<Vector2Int, List<WorldObject>> _sectorCritters = new Dictionary<Vector2Int, List<WorldObject>>();
        private WorldObject _sectorPlayer;
        private Vector2Int _playerSector, _sectorPlayerTile;
        private readonly Dictionary<string, WorldObject> _byOid = new Dictionary<string, WorldObject>();
        private readonly HashSet<Vector2Int> _blocked = new HashSet<Vector2Int>();
        private readonly HashSet<Vector2Int> _hardTerrainBlocked = new HashSet<Vector2Int>();
        private readonly HashSet<Vector2Int> _tileArtBlocked = new HashSet<Vector2Int>();
        private readonly HashSet<Vector2Int> _loadedSectors = new HashSet<Vector2Int>(); // (dx,dy) in render-sector space
        private int _minX = int.MaxValue, _minY = int.MaxValue, _maxX = int.MinValue, _maxY = int.MinValue;

        /// <summary>Tiles per sector edge, from the format itself. Public so a caller that pairs
        /// <see cref="SectorOf"/> with a within-sector offset uses the SAME number — a second copy of the
        /// constant at the call site would disagree silently if the format ever changed.</summary>
        public const int SectorSize = Formats.World.SectorTerrain.Size;

        /// <summary>Pixels-per-unit the world is rendered at — lets <see cref="ObjectUnder"/> cheaply estimate
        /// each object's world position (via <see cref="IsoProjection.TileToWorld(int,int,float)"/>) for broad-phase
        /// culling before the expensive native sprite-bounds test. Set by the world setup after construction.</summary>
        public float PixelsPerUnit = 100f;

        /// <summary>The render-sector (dx,dy) a render-space tile belongs to (floor-divide, negatives ok).</summary>
        public static Vector2Int SectorOf(int gx, int gy)
            => new Vector2Int(Mathf.FloorToInt(gx / (float)SectorSize), Mathf.FloorToInt(gy / (float)SectorSize));

        /// <summary>A tile's offset WITHIN its sector, 0..<see cref="SectorSize"/>-1. Correct for negative
        /// tile coordinates, where a plain <c>%</c> would give a negative remainder.</summary>
        public static Vector2Int OffsetInSector(int gx, int gy)
        {
            Vector2Int sector = SectorOf(gx, gy);
            return new Vector2Int(gx - sector.x * SectorSize, gy - sector.y * SectorSize);
        }

        private int _removalDepth;
        private bool _needsCompaction;

        public IReadOnlyList<WorldObject> Objects
        {
            get
            {
                CompactObjects();
                return _objects;
            }
        }

        // Sector retirement is synchronous. Only defer the linear list shifts. All indexes
        // change immediately and any reader or re-registration sees the compacted order.
        internal readonly struct RemovalBatch : System.IDisposable
        {
            private readonly WorldState _world;

            internal RemovalBatch(WorldState world)
            {
                _world = world;
                world._removalDepth++;
            }

            public void Dispose()
            {
                if (--_world._removalDepth == 0) _world.CompactObjects();
            }
        }

        private void CompactObjects()
        {
            if (!_needsCompaction) return;
            using (RemoveObjectMarker.Auto()) _objects.RemoveAll(o => o.IndexedWorld != this);
            _needsCompaction = false;
        }

        public bool HasBounds => _maxX >= _minX;
        public int MinX => _minX;
        public int MinY => _minY;
        public int MaxX => _maxX;
        public int MaxY => _maxY;

        public void Register(WorldObject o)
        {
            if (o.IndexedWorld == this) return;
            o.IndexedWorld?.Deregister(o);
            CompactObjects();
            o.IndexedWorld = this;
            o.PickOrder = ++_nextPickOrder;
            AddPick(o, Bucket(o.Tile));
            _objects.Add(o);
            if (IsGroundItemOrPile(o)) _groundItems.Add(o);
            if (o.LightArtId != 0)
            {
                _lightEmitters.Add(o);
                LightRevision++;
            }
            AddToIndex(o, o.Tile);
            if (IsCritter(o)) AttachCritter(o, SectorOf(o.Tile.x, o.Tile.y));
        }

        internal static bool IsGroundItemOrPile(WorldObject obj)
            => ArcanumSectorDemo.IsItem(obj.Type)
               || (obj.Type == Formats.Objects.ObjectType.Container && obj.PrototypeNumber == ArcanumSectorDemo.JunkPilePrototype);

        private static bool IsCritter(WorldObject obj) => obj.Type == Formats.Objects.ObjectType.Pc || obj.Type == Formats.Objects.ObjectType.Npc;

        private void AttachCritter(WorldObject obj, Vector2Int sector)
        {
            if (!_sectorCritters.TryGetValue(sector, out var list)) _sectorCritters.Add(sector, list = new List<WorldObject>());
            obj.StatWorld = this;
            list.Add(obj);
        }

        private void DetachCritter(WorldObject obj, Vector2Int sector)
        {
            if (!_sectorCritters.TryGetValue(sector, out var list)) return;
            if (obj.StatWorld == this) obj.StatWorld = null;
            list.Remove(obj);
            if (list.Count == 0) _sectorCritters.Remove(sector);
        }

        // The local PC has its own controller and is not in the map-object/picking index.
        internal void TrackPlayerSector(WorldObject player, Vector2Int tile)
        {
            Vector2Int sector = SectorOf(tile.x, tile.y);
            _sectorPlayerTile = tile;
            if (_sectorPlayer == player && _playerSector == sector) return;
            if (_sectorPlayer) DetachCritter(_sectorPlayer, _playerSector);
            _sectorPlayer = player;
            _playerSector = sector;
            AttachCritter(player, sector);
        }

        // object_list_rect walks sectors row-major; obj_find_node_attach prepends new arrivals.
        internal void CollectTurnActors(Vector2Int center, int radius, List<Character.Critter> result, int limit = int.MaxValue)
        {
            Vector2Int first = SectorOf(center.x - radius, center.y - radius), last = SectorOf(center.x + radius, center.y + radius);
            for (int y = first.y; y <= last.y; y++)
                for (int x = first.x; x <= last.x; x++)
                {
                    if (!_sectorCritters.TryGetValue(new Vector2Int(x, y), out var list)) continue;
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        WorldObject obj = list[i];
                        if (!obj || obj.Off || (obj.ObjectFlags & 0x1003) != 0) continue;
                        Vector2Int tile = obj == _sectorPlayer ? _sectorPlayerTile : obj.Tile;
                        if (Mathf.Abs(tile.x - center.x) <= radius && Mathf.Abs(tile.y - center.y) <= radius)
                        {
                            result.Add(obj.EnsureCritter());
                            if (result.Count >= limit) return;
                        }
                    }
                }
        }

        // Floor division by eight also covers negative sector coordinates.
        private static Vector2Int Bucket(Vector2Int tile) => new Vector2Int(tile.x >> 3, tile.y >> 3);

        private void AddPick(WorldObject obj, Vector2Int key)
        {
            if (!_pickBuckets.TryGetValue(key, out var bucket))
                _pickBuckets[key] = bucket = new List<WorldObject>();
            obj.PickIndex = bucket.Count;
            bucket.Add(obj);
        }

        private void RemovePick(WorldObject obj, Vector2Int key)
        {
            var bucket = _pickBuckets[key];
            int last = bucket.Count - 1;
            WorldObject moved = bucket[last];
            bucket[obj.PickIndex] = moved;
            moved.PickIndex = obj.PickIndex;
            bucket.RemoveAt(last);
            if (last == 0) _pickBuckets.Remove(key);
        }

        private void AddToIndex(WorldObject o, Vector2Int tile)
        {
            if (!_byTile.TryGetValue(tile, out var list)) { list = new List<WorldObject>(); _byTile[tile] = list; }
            list.Add(o);
        }

        private void RemoveFromIndex(WorldObject o, Vector2Int tile)
        {
            if (!_byTile.TryGetValue(tile, out var list)) return;
            list.Remove(o);
            if (list.Count == 0) _byTile.Remove(tile);
        }

        internal void MoveIndex(WorldObject o, Vector2Int from, Vector2Int to)
        {
            if (o.LightArtId != 0) LightRevision++;
            Vector2Int before = Bucket(from), after = Bucket(to);
            if (before != after)
            {
                RemovePick(o, before);
                AddPick(o, after);
            }
            RemoveFromIndex(o, from);
            AddToIndex(o, to);
            if (!IsCritter(o)) return;
            Vector2Int oldSector = SectorOf(from.x, from.y), newSector = SectorOf(to.x, to.y);
            if (oldSector == newSector) return;
            DetachCritter(o, oldSector);
            AttachCritter(o, newSector);
        }

        /// <summary>Remove an object (sector unload). Reverses <see cref="Register"/> + <see cref="RegisterByOid"/>.</summary>
        public void Deregister(WorldObject o)
        {
            if (o.IndexedWorld == this)
            {
                RemovePick(o, Bucket(o.Tile));
                o.IndexedWorld = null;
                if (_removalDepth > 0) _needsCompaction = true;
                else
                {
                    using (RemoveObjectMarker.Auto()) _objects.Remove(o);
                }
                if (IsCritter(o)) DetachCritter(o, SectorOf(o.Tile.x, o.Tile.y));
                if (IsGroundItemOrPile(o)) _groundItems.Remove(o);
                if (o.LightArtId != 0 && _lightEmitters.Remove(o)) LightRevision++;
                RemoveFromIndex(o, o.Tile);
            }
            if (!string.IsNullOrEmpty(o.Oid) && _byOid.TryGetValue(o.Oid, out var byo) && byo == o) _byOid.Remove(o.Oid);
        }

        // ── loaded sectors (streaming) ──
        public void MarkSectorLoaded(Vector2Int sector) => _loadedSectors.Add(sector);
        public void MarkSectorUnloaded(Vector2Int sector) => _loadedSectors.Remove(sector);
        public bool IsSectorLoaded(Vector2Int sector) => _loadedSectors.Contains(sector);

        // The player is deliberately absent from the picking index. A sight ray between
        // two NPCs must still see that body. The caller consumes this list synchronously.
        private readonly List<WorldObject> _sightTile = new List<WorldObject>();

        internal IReadOnlyList<WorldObject> SightObjectsAt(Vector2Int tile)
        {
            List<WorldObject> objects = ObjectsAt(tile);
            if (tile != _sectorPlayerTile || !_sectorPlayer || objects?.Contains(_sectorPlayer) == true) return objects;
            _sightTile.Clear();
            if (objects != null) _sightTile.AddRange(objects);
            _sightTile.Add(_sectorPlayer);
            return _sightTile;
        }

        /// <summary>Objects whose tile is exactly <paramref name="tile"/> (null if none).</summary>
        public List<WorldObject> ObjectsAt(Vector2Int tile) => _byTile.TryGetValue(tile, out var l) ? l : null;

        /// <summary>Index any object (map or inventory) by its OID, for parent/inventory linking.</summary>
        public void RegisterByOid(WorldObject o)
        {
            if (!string.IsNullOrEmpty(o.Oid)) _byOid[o.Oid] = o;
        }

        /// <summary>The object with this OID key, or null.</summary>
        public WorldObject ByOid(string oidKey) => oidKey != null && _byOid.TryGetValue(oidKey, out var o) ? o : null;

        // Broad-phase cull window (world units) around an object's tile position. Must comfortably exceed any
        // interactive sprite's extent so the cheap pre-check never rejects a true hit: sprites anchor near their
        // hotspot and extend mostly upward, so the window is wider above (Up) than below (Down).
        private const float CullHalfW = 4f, CullUp = 6f, CullDown = 3f;

        /// <summary>Top-most object whose sprite bounds contain <paramref name="world"/> (for hover/click), or null.
        /// <paramref name="passesThrough"/> names more objects the pointer goes through for this pick, the
        /// way the engine's picker sets <c>OF_CLICK_THROUGH</c> for the length of one (target.c
        /// <c>sub_4F28A0</c>): what is behind them is picked.</summary>
        public WorldObject ObjectUnder(Vector3 world, System.Func<WorldObject, bool> passesThrough = null)
        {
            using var sample = HoverMarker.Auto();
            // The inverse projection is affine. The four corners bound every tile origin
            // that can pass the original screen-space cull, including the asymmetric Y range.
            float left = world.x - CullHalfW, right = world.x + CullHalfW;
            float bottom = world.y - CullUp, top = world.y + CullDown;
            Vector2Int Tile(float x, float y) => IsoProjection.WorldToTile(new Vector3(x, y), PixelsPerUnit);
            Vector2Int first = Bucket(new Vector2Int(Tile(right, top).x - 1, Tile(left, top).y - 1));
            Vector2Int last = Bucket(new Vector2Int(Tile(left, bottom).x + 1, Tile(right, bottom).y + 1));
            WorldObject best = null;
            int bestOrder = int.MinValue;
            for (int y = first.y; y <= last.y; y++)
                for (int x = first.x; x <= last.x; x++)
                {
                    if (!_pickBuckets.TryGetValue(new Vector2Int(x, y), out var bucket)) continue;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        WorldObject o = bucket[i];
                        Vector3 at = IsoProjection.TileToWorld(o.Tile.x, o.Tile.y, PixelsPerUnit);
                        if (world.x < at.x - CullHalfW || world.x > at.x + CullHalfW ||
                            world.y < at.y - CullDown || world.y > at.y + CullUp) continue;
                        if (!o || o.ClickThrough || !o.View || !o.View.enabled || !o.gameObject.activeInHierarchy) continue;
                        if (passesThrough != null && passesThrough(o)) continue;
                        Bounds b = o.View.bounds;
                        if (world.x < b.min.x || world.x > b.max.x || world.y < b.min.y || world.y > b.max.y) continue;
                        int order = o.View.sortingOrder;
                        if (order < bestOrder || (order == bestOrder && best && best.PickOrder > o.PickOrder)) continue;
                        bestOrder = order;
                        best = o;
                    }
                }
            return best;
        }

        // ── walkability ──
        public int BlockedCount
        {
            get
            {
                int count = _blocked.Count;
                foreach (Vector2Int tile in _hardTerrainBlocked)
                    if (!_blocked.Contains(tile)) count++;
                foreach (Vector2Int tile in _tileArtBlocked)
                    if (!_blocked.Contains(tile) && !_hardTerrainBlocked.Contains(tile)) count++;
                return count;
            }
        }
        /// <summary>Dynamic object blocking, independent of the terrain under that object.</summary>
        public void Block(Vector2Int tile) => _blocked.Add(tile);
        public void Unblock(Vector2Int tile) => _blocked.Remove(tile);

        /// <summary>Records native tile blocking separately from objects. Only TNT TF_BLOCK is bypassable
        /// by tile_is_blocking's explicit terrain-mode argument; sector masks and facades always block.</summary>
        public void BlockTerrain(Vector2Int tile, bool isTileArtBlock = false)
        {
            if (isTileArtBlock) _tileArtBlocked.Add(tile);
            else _hardTerrainBlocked.Add(tile);
        }

        public void UnblockTerrain(Vector2Int tile)
        {
            _hardTerrainBlocked.Remove(tile);
            _tileArtBlocked.Remove(tile);
        }

        public bool IsTerrainBlocked(Vector2Int tile, bool ignoreTileArt = false)
            => _hardTerrainBlocked.Contains(tile) || (!ignoreTileArt && _tileArtBlocked.Contains(tile));

        /// <summary>Grow the walkable region to include a loaded sector's tile range.</summary>
        public void ExpandBounds(int minX, int minY, int maxX, int maxY)
        {
            _minX = Mathf.Min(_minX, minX); _minY = Mathf.Min(_minY, minY);
            _maxX = Mathf.Max(_maxX, maxX); _maxY = Mathf.Max(_maxY, maxY);
        }

        public bool IsWalkable(int gx, int gy)
        {
            // Gate on the tile's sector being fully loaded (not just within bounds) so the player can't
            // path into a not-yet-streamed or already-unloaded sector.
            if (!_loadedSectors.Contains(SectorOf(gx, gy))) return false;
            var tile = new Vector2Int(gx, gy);
            return !_blocked.Contains(tile) && !IsTerrainBlocked(tile);
        }

        /// <summary>Nearest walkable tile to <paramref name="tile"/> (outward ring search), or the tile itself.</summary>
        public Vector2Int FindNearestWalkable(Vector2Int tile, ActorTraversal movement = null)
        {
            bool CanStand(int x, int y) => movement == null ? IsWalkable(x, y) : movement.CanStand(x, y);
            if (CanStand(tile.x, tile.y) || !HasBounds) return tile;
            int span = Mathf.Max(_maxX - _minX, _maxY - _minY) + 1;
            for (int r = 1; r < span; r++)
                for (int dy = -r; dy <= r; dy++)
                {
                    int y = tile.y + dy;
                    if (y < _minY || y > _maxY) continue;
                    int stride = dy == -r || dy == r ? 1 : 2 * r;
                    for (int dx = -r; dx <= r; dx += stride)
                    {
                        int x = tile.x + dx;
                        if (x >= _minX && x <= _maxX && CanStand(x, y)) return new Vector2Int(x, y);
                    }
                }
            return tile;
        }
    }
}
