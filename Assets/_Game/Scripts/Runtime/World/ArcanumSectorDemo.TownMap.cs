using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        // Engine townmap.c: the index (rules/townmap.mes), each map's .tmi layout, and the per-map
        // "known tiles" bit arrays the engine keeps as <name>.tmf files in the save.
        private TownMapTable _townMapTable;
        private readonly Dictionary<int, TownMapInfo> _townMapInfos = new Dictionary<int, TownMapInfo>();
        private readonly Dictionary<int, TownMapFog> _townMapFogs = new Dictionary<int, TownMapFog>();
        private readonly Dictionary<int, byte[]> _savedTownMapFog = new Dictionary<int, byte[]>(); // not yet opened
        private Vector2Int _fogPrevTile = new Vector2Int(int.MinValue, int.MinValue);

        /// <summary>Raised when a town-map tile becomes known (or a whole map is revealed) — the map
        /// window redraws while it is open.</summary>
        public event Action<int> TownMapFogChanged;

        /// <summary>The town-map index (<c>rules/townmap.mes</c>), read once.</summary>
        public TownMapTable TownMaps
        {
            get
            {
                if (_townMapTable == null && _vfs != null)
                    _townMapTable = TownMapTable.FromMes(ReadMes("rules/townmap.mes"));
                return _townMapTable;
            }
        }

        /// <summary>The town map of the sector the player stands in (engine <c>townmap_get</c>); 0 = none.</summary>
        public int CurrentTownMap => TownMapAt(PlayerGlobalTile);

        /// <summary>A town map's layout (engine <c>townmap_info</c>); null when the map has no <c>.tmi</c>.</summary>
        public TownMapInfo TownMapInfoOf(int map)
        {
            if (map == TownMapTable.None || _vfs == null) return null;
            if (_townMapInfos.TryGetValue(map, out TownMapInfo info)) return info;
            string name = TownMaps?.Name(map);
            string path = name != null ? TownMapTable.InfoPath(name) : null;
            info = path != null && _vfs.Exists(path) ? TownMapInfo.Read(_vfs.ReadAllBytes(path)) : null;
            _townMapInfos[map] = info;
            return info;
        }

        /// <summary>The player's knowledge of a town map; null when the map has no layout.</summary>
        public TownMapFog TownMapFogOf(int map)
        {
            if (_townMapFogs.TryGetValue(map, out TownMapFog fog)) return fog;
            TownMapInfo info = TownMapInfoOf(map);
            if (info == null) return null;
            _savedTownMapFog.TryGetValue(map, out byte[] saved);
            _savedTownMapFog.Remove(map);
            fog = new TownMapFog(info, saved);
            _townMapFogs[map] = fog;
            return fog;
        }

        /// <summary>Engine <c>townmap_tile_known_get</c>: the tile's bit is set AND its bitmap exists.</summary>
        public bool TownMapTileKnown(int map, int index)
        {
            TownMapFog fog = TownMapFogOf(map);
            if (fog == null || !fog.IsKnown(index)) return false;
            return _vfs.Exists(TownMapTable.TilePath(TownMaps.Name(map), index));
        }

        /// <summary>Engine <c>townmap_mark_visited</c> (called from <c>object_move</c> for the local PC):
        /// the map tile picturing the world tile the player stands on becomes known.</summary>
        public void MarkTownMapVisited(Vector2Int globalTile)
        {
            int map = TownMapAt(globalTile);
            if (map == TownMapTable.None) return;
            TownMapInfo info = TownMapInfoOf(map);
            if (info == null) return;
            int index = info.TileIndexAt(globalTile.x, globalTile.y);
            if (index >= 0 && TownMapFogOf(map).SetKnown(index)) TownMapFogChanged?.Invoke(map);
        }

        /// <summary><see cref="Arcanum.Script.IScriptHost"/>: reveal a whole town map
        /// (<c>SAT_UNFOG_TOWNMAP</c> → <c>townmap_set_known(map, true)</c>).</summary>
        public void UnfogTownmap(int map)
        {
            TownMapFog fog = TownMapFogOf(map);
            if (fog == null) return;
            fog.SetAll(true);
            TownMapFogChanged?.Invoke(map);
        }

        // ── notes (engine wmap_ui_town_notes; one <name>.tmn per town map in the save) ─────────────────

        private readonly Dictionary<int, TownMapNotes> _townMapNotes = new Dictionary<int, TownMapNotes>();
        private readonly Dictionary<int, byte[]> _savedTownMapNotes = new Dictionary<int, byte[]>(); // not yet opened

        /// <summary>Raised when a town map gets a new note — the map window redraws while it is open.</summary>
        public event Action<int> TownMapNotesChanged;

        /// <summary>The notes of a town map; null for <see cref="TownMapTable.None"/>.</summary>
        public TownMapNotes TownMapNotesOf(int map)
        {
            if (map == TownMapTable.None) return null;
            if (_townMapNotes.TryGetValue(map, out TownMapNotes notes)) return notes;
            _savedTownMapNotes.TryGetValue(map, out byte[] saved);
            _savedTownMapNotes.Remove(map);
            notes = TownMapNotes.Read(saved);
            _townMapNotes[map] = notes;
            return notes;
        }

        /// <summary>Engine <c>wmap_ui_mark_townmap</c> (0x564AF0), called when the player examines a
        /// scenery object flagged <c>OSCF_MARKS_TOWNMAP</c> (shop and street signs): the town map gets a
        /// quest mark at the object's place, carrying its name. Nothing happens when the player stands on
        /// another town map, or when a note already sits within 9 map pixels.</summary>
        public bool MarkTownMap(WorldObject obj)
        {
            if (!obj || !_playerObject) return false;
            Vector2Int origin = _worldDeltas != null ? _worldDeltas.RenderOrigin : Vector2Int.zero;
            Vector2Int tile = LiveTileOf(obj) + origin;
            int map = CurrentTownMap;
            if (map == TownMapTable.None || TownMapAt(tile) != map) return false;
            TownMapInfo info = TownMapInfoOf(map);
            if (info == null) return false;
            info.TryLocToCoords(tile.x, tile.y, out int x, out int y); // outside the picture: 0,0, as the engine
            TownMapNotes notes = TownMapNotesOf(map);
            if (notes.Find(x, y) != null) return false;
            if (notes.Add(x, y, MapNoteType.Quest, obj.DisplayName, MapNote.SystemFlag) == null)
            {
                Debug.LogWarning("[TownMap] the town map's notes are full; the mark was not added.", this);
                return false;
            }
            TownMapNotesChanged?.Invoke(map);
            return true;
        }

        // ── the player's own notes on the world map (the cut "Message Quill"; GameplaySettings.PlayerMapNotes) ──

        private TownMapNotes _worldMapNotes = new TownMapNotes();

        /// <summary>Whether this profile plays with the restored note editor of the world map — a
        /// divergence from retail, off by default (documentation_unity/gameplay-options.md).</summary>
        public bool PlayerMapNotesEnabled
        {
            get => Gameplay.PlayerMapNotes;
            set
            {
                if (_saves?.Data != null) _saves.Data.Gameplay.PlayerMapNotes = value;
            }
        }

        /// <summary>Whether this profile plays with the mouse-wheel zoom of the world map — a divergence
        /// from retail, off by default (documentation_unity/gameplay-options.md).</summary>
        public bool WorldMapZoomEnabled
        {
            get => Gameplay.WorldMapZoom;
            set
            {
                if (_saves?.Data != null) _saves.Data.Gameplay.WorldMapZoom = value;
            }
        }

        /// <summary>The notes the player wrote on the world map; positions are world-map pixels from the
        /// top-left corner. Kept (and saved) whether or not the feature is switched on.</summary>
        public TownMapNotes WorldMapNotes => _worldMapNotes;

        private void CaptureTownMapNotes(Saves.WorldSaveData save)
        {
            save.WorldMapNotes = _worldMapNotes.Notes.Count > 0 ? Convert.ToBase64String(_worldMapNotes.Write()) : null;
            Dictionary<int, string> table = null;
            foreach (KeyValuePair<int, TownMapNotes> notes in _townMapNotes)
                if (notes.Value.Notes.Count > 0)
                    (table ??= new Dictionary<int, string>())[notes.Key] = Convert.ToBase64String(notes.Value.Write());
            foreach (KeyValuePair<int, byte[]> saved in _savedTownMapNotes)
                (table ??= new Dictionary<int, string>())[saved.Key] = Convert.ToBase64String(saved.Value);
            save.TownMapNotes = table;
        }

        private void RestoreTownMapNotes(Saves.WorldSaveData save)
        {
            _townMapNotes.Clear();
            _savedTownMapNotes.Clear();
            _worldMapNotes = new TownMapNotes();
            if (!string.IsNullOrEmpty(save?.WorldMapNotes))
            {
                try { _worldMapNotes = TownMapNotes.Read(Convert.FromBase64String(save.WorldMapNotes)); }
                catch (FormatException) { Debug.LogWarning("[WorldMap] unreadable world-map notes in the save.", this); }
            }
            if (save?.TownMapNotes == null) return;
            foreach (KeyValuePair<int, string> entry in save.TownMapNotes)
            {
                try { _savedTownMapNotes[entry.Key] = Convert.FromBase64String(entry.Value); }
                catch (FormatException) { Debug.LogWarning($"[TownMap] unreadable notes for town map {entry.Key} in the save.", this); }
            }
        }

        /// <summary><c>mes/WorldMap.mes</c> — the map window's rollover texts (499–512) and refusals (600–640).</summary>
        public MesFile WorldMapText => _worldMapTextMes ?? (_worldMapTextMes = ReadMes("mes/WorldMap.mes"));

        private MesFile _worldMapTextMes;
        private string _mapSectorsFolder;
        private int _mapSectorsWide;

        /// <summary>The current map's width in sectors (engine <c>location_limits_get().x / 64</c>, from the
        /// map's <c>map.prp</c>); 2000 when the file is absent.</summary>
        public int MapSectorsWide
        {
            get
            {
                if (_mapSectorsFolder == _mapFolder) return _mapSectorsWide;
                _mapSectorsFolder = _mapFolder;
                _mapSectorsWide = 2000;
                string path = $"{_mapFolder}/map.prp";
                if (_vfs != null && _vfs.Exists(path))
                {
                    try { _mapSectorsWide = MapPropertiesReader.Read(_vfs.ReadAllBytes(path)).SectorsWide; }
                    catch (Exception e) { Debug.LogWarning($"[TownMap] {path}: {e.Message}", this); }
                }
                return _mapSectorsWide;
            }
        }

        /// <summary>The GLOBAL tiles of the player's followers — the map window draws a cross for each.</summary>
        public List<Vector2Int> FollowerGlobalTiles()
        {
            var tiles = new List<Vector2Int>();
            if (!_playerObject) return tiles;
            Vector2Int origin = _worldDeltas != null ? _worldDeltas.RenderOrigin : Vector2Int.zero;
            foreach (WorldObject follower in AllFollowersOf(_playerObject))
                if (follower && !follower.Off) tiles.Add(LiveTileOf(follower) + origin);
            return tiles;
        }

        /// <summary>Global tile → this session's render tile.</summary>
        public Vector2Int GlobalToRenderTile(Vector2Int global)
            => global - (_worldDeltas != null ? _worldDeltas.RenderOrigin : Vector2Int.zero);

        /// <summary>Reads a file of the game data, or null when it is absent (the map window's tiles).</summary>
        public byte[] ReadGameFile(string path)
            => _vfs != null && _vfs.Exists(path) ? _vfs.ReadAllBytes(path) : null;

        // Called every frame before the tile-trigger pump: reveal the tile the player moved onto.
        private void TickTownMapFog()
        {
            if (_transitioning || !_playerCtrl) return;
            Vector2Int tile = PlayerGlobalTile;
            if (tile == _fogPrevTile) return;
            bool sectorChanged = (tile.x >> 6) != (_fogPrevTile.x >> 6) || (tile.y >> 6) != (_fogPrevTile.y >> 6);
            _fogPrevTile = tile;
            MarkTownMapVisited(tile);
            // wmap_ui_notify_sector_changed (0x564F60): stepping into a sector that belongs to a town map
            // makes the area around it known and no longer "new".
            if (sectorChanged && TownMapAt(tile) != TownMapTable.None) ReachArea((tile.x >> 6) << 6, (tile.y >> 6) << 6);
        }

        // ---- The party on the world map (engine wmap_ui.c) ------------------------------------------

        /// <summary>The location the world map shows the party at (engine <c>wmap_ui_create</c>,
        /// wmap_ui.c:1467-1482): its own tile on the overland; on any other map, the location of the area
        /// that map belongs to (MapList <c>Area:</c>). False when the engine would refuse the world map
        /// ("The World Map is not available.") — the map is not in the list, or its area is −1.</summary>
        public bool TryWorldMapLocation(out long tileX, out long tileY)
        {
            Vector2Int own = PlayerGlobalTile;
            tileX = own.x;
            tileY = own.y;
            if (_mapList == null || string.IsNullOrEmpty(_mapFolder)) return false;
            int slash = _mapFolder.LastIndexOf('/');
            string mapName = slash >= 0 ? _mapFolder.Substring(slash + 1) : _mapFolder;
            if (!_mapList.TryGetByName(mapName, out MapListEntry entry)) return false;
            if (entry.Type == MapType.StartMap) return true;
            if (entry.Area == -1) return false;
            tileX = tileY = 0;
            if (EnsureGameAreas() != null && _gameAreas.TryGet(entry.Area, out Area area))
            {
                tileX = area.TileX;
                tileY = area.TileY;
            }
            return true;
        }

        /// <summary>Whether a route can be plotted on the world map from here (engine
        /// <c>dword_66D880</c>, set in <c>sub_560EF0</c>): the party is on the map the world map is keyed
        /// to (<c>MapKeyedTo:</c> in <c>WorldMap/WorldMap.mes</c>) and not inside a town map.</summary>
        public bool CanPlotWorldRoute(int mapKeyedTo)
            => CurrentMapId == mapKeyedTo && CurrentTownMap == TownMapTable.None;

        /// <summary>The area the player learned most recently and has not reached (engine
        /// <c>area_get_last_known_area</c>); 0 = none.</summary>
        public int LastKnownArea => _localPlayer?.Character?.Story?.LastKnownArea ?? 0;

        /// <summary>Engine <c>area_reset_last_known_area</c> when <paramref name="area"/> is the one.</summary>
        public void ResetLastKnownArea(int area)
        {
            Character.CharacterStory story = _localPlayer?.Character?.Story;
            if (story != null && story.LastKnownArea == area) story.LastKnownArea = 0;
        }

        /// <summary>The party is at a location (engine <c>sub_564A70</c>): the nearest area whose own
        /// radius holds it (<c>area_get_nearest_area_in_range</c>, safe = false, so <c>Radius:-1</c> areas
        /// never match) becomes known and stops being the "new" one. Returns the area when it was not
        /// known before, else 0.</summary>
        public int ReachArea(long tileX, long tileY)
        {
            Character.CharacterStory story = _localPlayer?.Character?.Story;
            if (story == null) return 0;
            int nearest = NearestAreaInRange(tileX, tileY, safe: false);
            if (nearest == 0) return 0;
            bool isNew = !story.AreaKnown(nearest);
            if (isNew) story.MarkAreaKnown(nearest);
            if (story.LastKnownArea == nearest) story.LastKnownArea = 0;
            return isNew ? nearest : 0;
        }

        private void CaptureTownMapFog(Saves.WorldSaveData save)
        {
            Dictionary<int, string> table = null;
            foreach (KeyValuePair<int, TownMapFog> fog in _townMapFogs)
                (table ??= new Dictionary<int, string>())[fog.Key] = Convert.ToBase64String(fog.Value.Bits);
            foreach (KeyValuePair<int, byte[]> saved in _savedTownMapFog)
                (table ??= new Dictionary<int, string>())[saved.Key] = Convert.ToBase64String(saved.Value);
            save.TownMapFog = table;
        }

        private void RestoreTownMapFog(Saves.WorldSaveData save)
        {
            _townMapFogs.Clear();
            _savedTownMapFog.Clear();
            if (save?.TownMapFog == null) return;
            foreach (KeyValuePair<int, string> entry in save.TownMapFog)
            {
                try { _savedTownMapFog[entry.Key] = Convert.FromBase64String(entry.Value); }
                catch (FormatException) { Debug.LogWarning($"[TownMap] unreadable fog for town map {entry.Key} in the save.", this); }
            }
        }
    }
}
