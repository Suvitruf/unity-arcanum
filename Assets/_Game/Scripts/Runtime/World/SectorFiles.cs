using System;
using System.Collections.Generic;
using Arcanum.Formats;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The sectors of the maps as their files tell of them: which there are and where each comes from, which are blocked
    /// (<c>map.sbf</c>), and the path of a journey over them. Nothing here is of the sectors that are loaded. Lives as long as
    /// a session.
    /// </summary>
    public sealed class SectorFiles
    {
        private readonly DatVirtualFileSystem _vfs;

        // One list per map, read from its map.sbf the first time it is asked for. A list that a script changed is kept in the
        // save, like the engine's copy of map.sbf in the save folder.
        private readonly Dictionary<string, HashSet<long>> _blocked = new Dictionary<string, HashSet<long>>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TerrainGrid> _terrain = new Dictionary<string, TerrainGrid>(StringComparer.OrdinalIgnoreCase);

        private TerrainTypes _terrainTypes;
        private WmapPath _route;
        private string _routeMap;
        private TerrainGrid _routeTerrain;

        public SectorFiles(DatVirtualFileSystem vfs) => _vfs = vfs;

        /// <summary>The terrain types of <c>terrain/terrain.mes</c>, read once.</summary>
        private TerrainTypes Types => _terrainTypes ??= TerrainTypes.FromMes(ReadTypes());

        // ── blocked sectors (engine sector_block_*, sector.c:1059-1108, 2257-2365) ────────────────────

        /// <summary><c>sector_is_blocked</c>. A blocked sector closes the world map's path and refuses the map from inside it.
        /// It never stops anyone walking.</summary>
        public bool IsBlocked(string mapFolder, int x, int y)
        {
            HashSet<long> blocks = BlockedOf(mapFolder);
            return blocks != null && blocks.Contains(SectorBlockList.Id(x >> 6, y >> 6));
        }

        /// <summary><c>SAT_TOGGLE_SECTOR_BLOCKED</c> (script.c:2519 → <c>sector_block_set</c>), for the sector that holds the
        /// tile.</summary>
        public void ToggleBlocked(string mapFolder, int x, int y)
        {
            HashSet<long> blocks = BlockedOf(mapFolder);
            if (blocks == null) return;
            long sector = SectorBlockList.Id(x >> 6, y >> 6);
            if (!blocks.Remove(sector)) blocks.Add(sector);
            _changed.Add(mapFolder);
        }

        private HashSet<long> BlockedOf(string mapFolder)
        {
            if (string.IsNullOrEmpty(mapFolder)) return null;
            if (_blocked.TryGetValue(mapFolder, out HashSet<long> blocks)) return blocks;
            blocks = new HashSet<long>();
            string path = $"{mapFolder}/map.sbf";
            if (_vfs != null && _vfs.Exists(path))
            {
                try { blocks = SectorBlockList.Read(_vfs.ReadAllBytes(path)); }
                catch (DatFormatException e) { Debug.LogWarning($"[Sector] {path} unreadable: {e.Message}"); }
            }

            _blocked[mapFolder] = blocks;
            return blocks;
        }

        public void Capture(Saves.WorldSaveData save)
        {
            Dictionary<string, string> table = null;
            foreach (string map in _changed)
                if (_blocked.TryGetValue(map, out HashSet<long> blocks))
                    (table ??= new Dictionary<string, string>())[map] = Convert.ToBase64String(SectorBlockList.Write(blocks));
            save.SectorBlocks = table;
        }

        public void Restore(Saves.WorldSaveData save)
        {
            _blocked.Clear();
            _changed.Clear();
            if (save?.SectorBlocks == null) return;
            foreach (KeyValuePair<string, string> entry in save.SectorBlocks)
            {
                try
                {
                    _blocked[entry.Key] = SectorBlockList.Read(Convert.FromBase64String(entry.Value));
                    _changed.Add(entry.Key);
                }
                catch (Exception e) when (e is FormatException || e is DatFormatException)
                {
                    Debug.LogWarning($"[Sector] unreadable blocked-sector list for '{entry.Key}' in the save.");
                }
            }
        }

        // ── sectors without a file of their own (engine sector.c:1455-1488, terrain_sector_path) ──────

        /// <summary><c>sector_load</c>: the authored file first, then the template of its terrain. A sector within the map with
        /// neither is made by <c>terrain_fill</c>: true, and no path.</summary>
        public bool TryFind(string mapFolder, long sectorId, out string path)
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
            string template = Types.SectorTemplatePath(id);
            if (template != null && _vfs.Exists(template)) path = template;
            return true;
        }

        /// <summary>A map's <c>terrain.tdf</c>, one terrain id per sector. Null when it has none.</summary>
        public TerrainGrid TerrainOf(string mapFolder)
        {
            if (string.IsNullOrEmpty(mapFolder) || _vfs == null) return null;
            if (_terrain.TryGetValue(mapFolder, out TerrainGrid grid)) return grid;
            string path = $"{mapFolder}/terrain.tdf";
            if (_vfs.Exists(path))
            {
                try { grid = TerrainGrid.Read(_vfs.ReadAllBytes(path)); }
                catch (DatFormatException e) { Debug.LogWarning($"[Sector] {path} unreadable: {e.Message}"); }
            }

            _terrain[mapFolder] = grid;
            return grid;
        }

        // ── the path of a journey (engine wmap_path_make) ─────────────────────────────────────────────

        /// <summary>The path between two sectors of a map (engine <c>wmap_path_make</c>): the directions are written to
        /// <paramref name="steps"/> from <paramref name="start"/> on. 0 = no path: a blocked sector or blocking terrain with no
        /// sector file of its own lies across the way and there is no way round, or the two sectors are the same one. The world
        /// map answers that with its line 601.</summary>
        /// <param name="terrain">That of the overland, whatever map this is.</param>
        public int FindRoute(string mapFolder, TerrainGrid terrain, Vector2Int from, Vector2Int to, byte[] steps, int start, int max)
        {
            if (terrain == null || string.IsNullOrEmpty(mapFolder)) return 0;
            if (_route == null || _routeMap != mapFolder)
            {
                _routeMap = mapFolder;
                _routeTerrain = terrain;
                _route = new WmapPath(terrain.Width, terrain.Height, IsClosed);
            }

            return _route.Make(from.x, from.y, to.x, to.y, steps, start, max);
        }

        // path.c:800 — sector_is_blocked(sec) || (!sector_exists(sec) && terrain_is_blocked(sec)).
        private bool IsClosed(int sectorX, int sectorY)
        {
            long sector = SectorBlockList.Id(sectorX, sectorY);
            HashSet<long> blocks = BlockedOf(_routeMap);
            if (blocks != null && blocks.Contains(sector)) return true;
            if (_vfs.Exists($"{_routeMap}/{sector}.sec")) return false;
            return Types.IsBlocking(_routeTerrain.TerrainId(sectorX, sectorY));
        }

        private MesFile ReadTypes()
        {
            const string Path = "terrain/terrain.mes";
            return _vfs != null && _vfs.Exists(Path) ? MesReader.Read(_vfs.ReadAllBytes(Path)) : null;
        }
    }
}
