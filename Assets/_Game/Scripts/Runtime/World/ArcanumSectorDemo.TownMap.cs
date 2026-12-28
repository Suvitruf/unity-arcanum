using System;
using System.Collections.Generic;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        /// <summary>The town map of the sector the player stands in (engine <c>townmap_get</c>); 0 = none.</summary>
        public int CurrentTownMap => TownMapAt(PlayerGlobalTile);

        /// <summary>The player stands on a town map that can be shown.</summary>
        public bool IsInTownMap => _townMaps.InfoOf(CurrentTownMap) != null;

        /// <summary>Engine <c>townmap_mark_visited</c> (called from <c>object_move</c> for the local PC):
        /// the map tile picturing the world tile the player stands on becomes known.</summary>
        public void MarkTownMapVisited(Vector2Int globalTile)
        {
            int map = TownMapAt(globalTile);
            if (map == TownMapTable.None) return;
            _townMaps.MarkVisited(map, globalTile);
        }

        /// <summary><see cref="Arcanum.Script.IScriptHost"/>: reveal a whole town map
        /// (<c>SAT_UNFOG_TOWNMAP</c> → <c>townmap_set_known(map, true)</c>).</summary>
        public void UnfogTownmap(int map) => _townMaps.Reveal(map);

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
            return _townMaps.AddMark(map, tile, obj.DisplayName);
        }

        /// <summary>The current map's width in sectors, for the coordinates under the map window.</summary>
        public int MapSectorsWide => _map.SectorsWide;

        // Engine location_limits_get().x / 64, from the map's map.prp.
        private int ReadSectorsWide(string folder)
        {
            string path = $"{folder}/map.prp";
            if (_vfs != null && _vfs.Exists(path))
            {
                try { return MapPropertiesReader.Read(_vfs.ReadAllBytes(path)).SectorsWide; }
                catch (Exception e) { Debug.LogWarning($"[TownMap] {path}: {e.Message}", this); }
            }
            return LoadedMap.DefaultSectorsWide;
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

        // Called every frame before the tile-trigger pump: reveal the tile the player moved onto.
        private void TickTownMapFog()
        {
            if (_transitioning || !_playerCtrl) return;
            Vector2Int tile = PlayerGlobalTile;
            if (tile == _map.FogTile) return;
            bool sectorChanged = (tile.x >> 6) != (_map.FogTile.x >> 6) || (tile.y >> 6) != (_map.FogTile.y >> 6);
            _map.FogTile = tile;
            MarkTownMapVisited(tile);
            // wmap_ui_notify_sector_changed (0x564F60): stepping into a sector that belongs to a town map
            // makes the area around it known and no longer "new".
            if (sectorChanged && TownMapAt(tile) != TownMapTable.None) _areas.Reach((tile.x >> 6) << 6, (tile.y >> 6) << 6);
        }
    }
}
