using System;
using System.Collections.Generic;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What the world map asks of the world: blocked sectors (<c>map.sbf</c>), the sector path
    /// of a route, the refusals of the map window, and what a journey does to the party.</summary>
    public sealed partial class ArcanumSectorDemo
    {
        private sealed class EncounterDeparture
        {
            public Vector2Int Player;
            public readonly List<Vector2Int>[] Paths = new List<Vector2Int>[9];
        }

        // target_find_displacement_loc (0x4F4E40) tests the starting tile before walking. A failed
        // path or rotation 8 returns that tile too. OF_OFF makes the travelling PC invisible to
        // object_list_location (0x4409F9), so even the exact point of departure may be free.
        internal List<Vector2Int> EncounterPath(int direction, ActorTraversal preview = null)
        {
            const int Distance = 6;
            Vector2Int start = PlayerTile;
            var path = direction == 8 ? new List<Vector2Int>() : Pathfinding.FindCombatPath(start,
                start + IsoProjection.DirDelta[direction] * Distance, preview ?? MovementFor(_playerObject, ignoreCritters: true));
            if (path.Count >= Distance + 2) path.Clear();
            path.Insert(0, start);
            for (int i = path.Count - 1; i >= 0; i--)
                if (CritterAt(path[i], countDead: true) || _worldState.IsTerrainBlocked(path[i])) path.RemoveAt(i);
            return path;
        }

        // wmap_rnd spawns before teleport. Keep the candidate tiles in global coordinates while the
        // arrival streams in. Only a blocked slot consumes a direction roll, in spawn order.
        private EncounterDeparture CaptureEncounterPaths()
        {
            var departure = new EncounterDeparture { Player = PlayerGlobalTile };
            // Probing directions that might never be rolled must not run a door's SAP_UNLOCK.
            var preview = new ActorTraversal(this, _playerObject, ignoreCritters: true, preview: true);
            for (int direction = 0; direction < departure.Paths.Length; direction++)
            {
                List<Vector2Int> path = EncounterPath(direction, preview);
                for (int i = 0; i < path.Count; i++) path[i] += _worldDeltas.RenderOrigin;
                departure.Paths[direction] = path;
            }
            return departure;
        }

        private Vector2Int? EncounterDisplacement(EncounterDeparture departure, int direction)
        {
            if (departure == null)
            {
                List<Vector2Int> path = EncounterPath(direction);
                return path.Count == 0 ? null : path[0];
            }
            // Earlier monsters in this roll may already have taken a candidate.
            foreach (Vector2Int step in departure.Paths[direction])
            {
                Vector2Int tile = GlobalToRenderTile(step);
                if (!CritterAt(tile, countDead: true, ignoreParty: true)) return tile;
            }
            return null;
        }

        // ---- blocked sectors (engine sector_block_*, sector.c:1059-1108, 2257-2365) -------------------

        // One list per map, read from the map's map.sbf the first time it is asked for; a list a script
        // changed is kept in the save, like the engine's copy of map.sbf in the save folder.
        private readonly Dictionary<string, HashSet<long>> _sectorBlocks =
            new Dictionary<string, HashSet<long>>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _sectorBlocksChanged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private HashSet<long> SectorBlocksOf(string mapFolder)
        {
            if (string.IsNullOrEmpty(mapFolder)) return null;
            if (_sectorBlocks.TryGetValue(mapFolder, out HashSet<long> blocks)) return blocks;
            blocks = new HashSet<long>();
            string path = $"{mapFolder}/map.sbf";
            if (_vfs != null && _vfs.Exists(path))
            {
                try { blocks = SectorBlockList.Read(_vfs.ReadAllBytes(path)); }
                catch (Formats.DatFormatException e) { Debug.LogWarning($"[Sector] {path} unreadable: {e.Message}", this); }
            }
            _sectorBlocks[mapFolder] = blocks;
            return blocks;
        }

        /// <summary><see cref="Script.IScriptHost"/>: <c>SAT_TOGGLE_SECTOR_BLOCKED</c> (script.c:2519 →
        /// <c>sector_block_set</c>) — the sector of the current map that holds the tile.</summary>
        public void ToggleSectorBlocked(int x, int y)
        {
            HashSet<long> blocks = SectorBlocksOf(_mapFolder);
            if (blocks == null) return;
            long sector = SectorBlockList.Id(x >> 6, y >> 6);
            if (!blocks.Remove(sector)) blocks.Add(sector);
            _sectorBlocksChanged.Add(_mapFolder);
        }

        /// <summary><see cref="Script.IScriptHost"/>: <c>SCT_SECTOR_IS_BLOCKED</c> →
        /// <c>sector_is_blocked</c>. A blocked sector closes the world map's path and refuses the map
        /// from inside it; it never stops anyone walking.</summary>
        public bool SectorIsBlocked(int x, int y)
        {
            HashSet<long> blocks = SectorBlocksOf(_mapFolder);
            return blocks != null && blocks.Contains(SectorBlockList.Id(x >> 6, y >> 6));
        }

        private void CaptureSectorBlocks(Saves.WorldSaveData save)
        {
            Dictionary<string, string> table = null;
            foreach (string map in _sectorBlocksChanged)
                if (_sectorBlocks.TryGetValue(map, out HashSet<long> blocks))
                    (table ??= new Dictionary<string, string>())[map] = Convert.ToBase64String(SectorBlockList.Write(blocks));
            save.SectorBlocks = table;
        }

        private void RestoreSectorBlocks(Saves.WorldSaveData save)
        {
            _sectorBlocks.Clear();
            _sectorBlocksChanged.Clear();
            if (save?.SectorBlocks == null) return;
            foreach (KeyValuePair<string, string> entry in save.SectorBlocks)
            {
                try
                {
                    _sectorBlocks[entry.Key] = SectorBlockList.Read(Convert.FromBase64String(entry.Value));
                    _sectorBlocksChanged.Add(entry.Key);
                }
                catch (Exception e) when (e is FormatException || e is Formats.DatFormatException)
                {
                    Debug.LogWarning($"[Sector] unreadable blocked-sector list for '{entry.Key}' in the save.", this);
                }
            }
        }

        // ---- sectors without a file of their own (engine sector.c:1455-1488, terrain_sector_path) ----

        private readonly Dictionary<string, TerrainGrid> _mapTerrain =
            new Dictionary<string, TerrainGrid>(StringComparer.OrdinalIgnoreCase);

        // A map's terrain.tdf — one terrain id per sector — read once per map; null when it has none.
        private TerrainGrid TerrainOf(string mapFolder)
        {
            if (string.IsNullOrEmpty(mapFolder) || _vfs == null) return null;
            if (_mapTerrain.TryGetValue(mapFolder, out TerrainGrid grid)) return grid;
            string path = $"{mapFolder}/terrain.tdf";
            if (_vfs.Exists(path))
            {
                try { grid = TerrainGrid.Read(_vfs.ReadAllBytes(path)); }
                catch (Formats.DatFormatException e) { Debug.LogWarning($"[Sector] {path} unreadable: {e.Message}", this); }
            }
            _mapTerrain[mapFolder] = grid;
            return grid;
        }

        // sector_load: prefer authored sectors, then terrain templates. An in-bounds
        // sector with neither file is generated by terrain_fill (success with a null path).
        private bool TrySectorSource(string mapFolder, long sectorId, out string path)
        {
            path = null;
            if (string.IsNullOrEmpty(mapFolder) || _vfs == null || sectorId < 0) return false;
            string own = $"{mapFolder}/{sectorId}.sec";
            if (_vfs.Exists(own))
            {
                path = own;
                return true;
            }
            TerrainGrid terrain = TerrainOf(mapFolder);
            if (terrain == null) return false;
            ushort id = terrain.TerrainId(SectorBlockList.X(sectorId), SectorBlockList.Y(sectorId));
            if (id == ushort.MaxValue) return false;
            string template = Terrains.SectorTemplatePath(id);
            if (template != null && _vfs.Exists(template)) path = template;
            return true;
        }

        // sub_4EBE90 probes the highest existing variant of the normalized blend.
        private SectorReader.PreparedSector FillTerrain()
        {
            int variants = 1;
            for (int i = 7; i > 0; i--)
            {
                string name = _tileResolver.Resolve(SectorReader.FillTile | ((uint)i << 9));
                if (name == null || !_vfs.Exists(name)) continue;
                variants = i + 1;
                break;
            }
            return SectorReader.PreparedSector.Fill(variants, UnityEngine.Random.Range);
        }

        // ---- the path of a route (engine wmap_path_make) ---------------------------------------------

        private TerrainTypes _terrainTypes;
        private WmapPath _worldPath;
        private string _worldPathMap;

        /// <summary>The terrain types of <c>terrain/terrain.mes</c>, read once.</summary>
        private TerrainTypes Terrains
            => _terrainTypes ??= TerrainTypes.FromMes(_vfs != null ? LoadMesIfExists("terrain/terrain.mes") : null);

        /// <summary>The sector path between two sectors of the map the party is on (engine
        /// <c>wmap_path_make</c>): the directions are written to <paramref name="steps"/> from
        /// <paramref name="start"/> on. 0 = no path — a blocked sector (<c>map.sbf</c>) or blocking
        /// terrain with no sector file of its own lies across the way and there is no way round, or the
        /// two sectors are the same one. The world map answers that with its line 601.</summary>
        public int MakeWorldPath(Vector2Int fromSector, Vector2Int toSector, byte[] steps, int start, int max)
        {
            EnsureWmapTerrain();
            TerrainGrid terrain = _wmapRnd.Terrain;
            if (terrain == null || string.IsNullOrEmpty(_mapFolder)) return 0;
            if (_worldPath == null || _worldPathMap != _mapFolder)
            {
                _worldPathMap = _mapFolder;
                _worldPath = new WmapPath(terrain.Width, terrain.Height, WorldSectorClosed);
            }
            return _worldPath.Make(fromSector.x, fromSector.y, toSector.x, toSector.y, steps, start, max);
        }

        // path.c:800 — sector_is_blocked(sec) || (!sector_exists(sec) && terrain_is_blocked(sec)).
        private bool WorldSectorClosed(int sectorX, int sectorY)
        {
            long sector = SectorBlockList.Id(sectorX, sectorY);
            HashSet<long> blocks = SectorBlocksOf(_mapFolder);
            if (blocks != null && blocks.Contains(sector)) return true;
            if (_vfs.Exists($"{_mapFolder}/{sector}.sec")) return false;
            return Terrains.IsBlocking(_wmapRnd.Terrain.TerrainId(sectorX, sectorY));
        }

        // ---- opening the map (engine wmap_ui_open_internal, retail 0x5607E0) --------------------------

        private const int MapEncounterLine = 602;   // "You cannot access the World Map during an encounter."
        private const int MapUnavailableLine = 605; // "The World Map is not available."

        /// <summary>The engine's tests before the map window is built, in its order: no player, or the
        /// player dead or unconscious — nothing happens; an encounter in the last four seconds — line 602;
        /// the party in a blocked sector — line 605; the party under attack — line 600, otherwise the
        /// player leaves combat mode. Only that last step changes anything. True = the map may open.</summary>
        public bool MayOpenMap()
        {
            Critter pc = LocalCritter;
            if (!_playerObject || pc == null || pc.Stats.Hp <= 0 || (pc.Body && pc.Body.IsDead) || CombatStats.IsUnconscious(pc))
                return false;
            if (Time.realtimeSinceStartup < WorldMapLockedUntil)
            {
                ShowHudMessage(UI.UiMessageKind.Feedback, WorldMapLine(MapEncounterLine));
                return false;
            }
            Vector2Int at = PlayerGlobalTile;
            if (SectorIsBlocked(at.x, at.y))
            {
                ShowHudMessage(UI.UiMessageKind.Feedback, WorldMapLine(MapUnavailableLine));
                return false;
            }
            if (!LeaveCombatModeFor())
            {
                ShowHudMessage(UI.UiMessageKind.Feedback, CannotTravelInCombatText);
                return false;
            }
            return true;
        }

        /// <summary>A line of <c>mes/WorldMap.mes</c>, or "" when it is missing.</summary>
        public string WorldMapLine(int line)
            => WorldMapText != null && WorldMapText.TryGet(line, out string text) ? text : "";

        // ---- a journey over the world map (engine wmap_ui.c) -----------------------------------------

        /// <summary>Where a journey that ends at a location lands (engine <c>sub_5649F0</c>, retail
        /// 0x5649F0): on the anchor of the nearest area whose radius holds the location — known or not,
        /// and a place that travel never reveals counts with a radius of one sector — else on the
        /// location itself.</summary>
        public Vector2Int WorldArrivalTile(Vector2Int tile)
        {
            int area = NearestAreaInRange(tile.x, tile.y, safe: true);
            return area > 0 && _gameAreas.TryGet(area, out Area place)
                ? new Vector2Int((int)place.TileX, (int)place.TileY)
                : tile;
        }

        private bool _worldMapTravelActive;
        private bool _travelSwitchedPlayerOff;

        /// <summary>A journey over the world map is under way (engine <c>WMAP_UI_STATE_MOVING</c>), set by
        /// <see cref="UI.WorldMapWindow"/>. Entering it (wmap_ui.c:1683-1698) the player's object is
        /// switched off — nothing in the world it left sees or attacks it — its followers and it stop
        /// fighting, and the travel music starts; leaving it (:1714-1724) the object is switched back on
        /// before the party is put down. The walking encounter pump defers to the journey meanwhile, and
        /// the timed save waits.</summary>
        public bool WorldMapTravelActive
        {
            get => _worldMapTravelActive;
            set
            {
                if (_worldMapTravelActive == value) return;
                _worldMapTravelActive = value;
                if (value)
                {
                    if (_playerObject && !_playerObject.Off)
                    {
                        SwitchTravellingPlayer(off: true);
                        _travelSwitchedPlayerOff = true;
                        StopAttacking(_playerObject);
                    }
                }
                else if (_travelSwitchedPlayerOff)
                {
                    _travelSwitchedPlayerOff = false;
                    if (_playerObject && _playerObject.Off)
                    {
                        SwitchTravellingPlayer(off: false);
                        // wmap_ui.c:1419,1720 — leaving the moving state releases Back Off.
                        foreach (WorldObject follower in AllFollowersOf(_playerObject)) AllowAttacking(follower);
                    }
                }
                _events?.World.RaiseTravelChanged(value);
            }
        }

        // critter_toggle_on_off for the player's own object: the OF_OFF state and the picture, but the
        // GameObject stays active — it carries the controller and the camera's target.
        private void SwitchTravellingPlayer(bool off)
        {
            _playerObject.Off = off;
            _playerObject.ObjectFlags = off ? _playerObject.ObjectFlags | (uint)OF_Off : _playerObject.ObjectFlags & ~(uint)OF_Off;
            if (_playerObject.View) _playerObject.View.enabled = !off;
        }

        /// <summary>An hour of a journey passes (engine <c>sub_564EE0</c> → <c>timeevent_inc_datetime</c>,
        /// the same jump of the clock an hour slept makes): the clock moves on, and what was due
        /// meanwhile — fatigue recovery, poison — happens once.</summary>
        public void PassTravelHour()
        {
            if (_timeOfDay) _timeOfDay.Skip(1f);
            _sim?.ClockJumped(GameSecondsPerHour);
        }

        /// <summary>A journey sets out, or goes on from a waypoint (engine <c>sub_565140</c>, retail
        /// 0x565140): every spell the player keeps up is let go (<c>magictech_demaintain_spells</c>).</summary>
        public void BeginTravelLeg()
        {
            Critter pc = LocalCritter;
            if (pc != null) Casting.Maintenance?.EndAll(pc);
        }

        private Camera _routeCamera;

        /// <summary>The player took a step of a town-map route (engine animation flag 0x80000, set by the
        /// travel button — wmap_ui.c:2201, tested in anim.c:11592-11610): when the walker is more than
        /// 360 of the screen's 800 pixels to the side of its centre, or 180 of its 600 above or below,
        /// the view comes back to it. The engine jumps there; this camera follows, so it is told to
        /// follow again.</summary>
        internal void KeepRouteWalkerInView()
        {
            if (!_camController || !_playerObject) return;
            if (!_routeCamera) _routeCamera = _camController.GetComponent<Camera>();
            if (!_routeCamera) return;
            Vector3 at = _routeCamera.WorldToViewportPoint(_playerObject.transform.position);
            if (Mathf.Abs(at.x - 0.5f) > 360f / 800f || Mathf.Abs(at.y - 0.5f) > 180f / 600f) _camController.Follow = true;
        }

        /// <summary>The map the world map travels over — the one of type START_MAP
        /// (<c>map_by_type(MAP_TYPE_START_MAP)</c>, wmap_ui.c:1771); 1 when the list names none.</summary>
        public int StartMapId
        {
            get
            {
                if (_mapList != null)
                    foreach (MapListEntry entry in _mapList.Entries)
                        if (entry.Type == MapType.StartMap)
                            return entry.MapId;
                return 1;
            }
        }

        /// <summary>Whether a map transition is under way — the map window waits it out.</summary>
        public bool IsChangingMap => _transitioning || _pendingJump.HasValue;

        /// <summary>A random encounter fired while a window that the engine closes for it was up
        /// (<c>wmap_rnd_timeevent_process</c>, retail 0x559602-0x559627): the map refuses to open for the
        /// next four real seconds (<c>wmap_ui_encounter_start</c>).</summary>
        public void StartEncounterLock() => WorldMapLockedUntil = Time.realtimeSinceStartup + 4f;
    }
}
