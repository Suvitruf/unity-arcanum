using System;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>The areas of the world map (engine <c>area.c</c>, <c>mes/gamearea.mes</c>): where each lies, and which the
    /// player knows. Lives as long as a session.</summary>
    public sealed class WorldAreas
    {
        private const int SectorTiles = 64;

        private readonly GameTables _tables;
        private readonly LocalPlayer _player;

        public WorldAreas(GameTables tables, LocalPlayer player)
        {
            _tables = tables;
            _player = player;
        }

        private CharacterStory Story => _player?.Character?.Story;

        private AreaList Areas => _tables.Areas;

        /// <summary>The area the player learned of most recently and has not reached (engine
        /// <c>area_get_last_known_area</c>); 0 = none.</summary>
        public int LastKnown => Story?.LastKnownArea ?? 0;

        public bool TryGet(int id, out Area area)
        {
            area = default;
            return Areas != null && Areas.TryGet(id, out area);
        }

        /// <summary>Engine <c>area_reset_last_known_area</c> when <paramref name="area"/> is the one.</summary>
        public void ResetLastKnown(int area)
        {
            CharacterStory story = Story;
            if (story != null && story.LastKnownArea == area) story.LastKnownArea = 0;
        }

        /// <summary>Engine <c>area_get_nearest_area_in_range</c> (area.c:549): the nearest area — area 0
        /// left out — whose own radius holds the location, by <c>location_dist</c> (the larger of the two
        /// axis distances), strictly inside. With <paramref name="safe"/> a radius of 0 or less counts as
        /// 64 tiles, so a place that travel never reveals (<c>Radius:-1</c>) can still be arrived at.
        /// Retail's routine (0x4CB4D0) is written differently and gives the same answer for every sector
        /// of the shipped map (documentation/world-maps-quests.md). 0 = none.</summary>
        public int NearestInRange(long tileX, long tileY, bool safe)
        {
            if (Areas == null) return 0;
            int nearest = 0;
            long nearestDistance = 99999;
            foreach (Area area in Areas.Areas)
            {
                if (area.Id == 0) continue;
                long radius = safe && area.RadiusTiles <= 0 ? SectorTiles : area.RadiusTiles;
                long distance = Distance(area, tileX, tileY);
                if (distance >= radius || distance >= nearestDistance) continue;
                nearest = area.Id;
                nearestDistance = distance;
            }

            return nearest;
        }

        /// <summary>The nearest area, whatever its radius (engine <c>get_nearest_area</c>, area.c:483). The best distance begins
        /// with that of area 0, so whatever is farther away than the "unknown" placeholder loses to it. 0 = none.</summary>
        public int Nearest(Vector2Int tile)
        {
            if (Areas == null) return 0;
            long nearestDistance = Areas.TryGet(0, out Area zero) ? Distance(zero, tile.x, tile.y) : long.MaxValue;
            int nearest = 0;
            foreach (Area area in Areas.Areas)
            {
                if (area.Id == 0) continue;
                long distance = Distance(area, tile.x, tile.y);
                if (distance >= nearestDistance) continue;
                nearestDistance = distance;
                nearest = area.Id;
            }

            return nearest;
        }

        /// <summary>Where a journey that ends at a location lands (engine <c>sub_5649F0</c>, retail 0x5649F0): on the anchor of
        /// the nearest area whose radius holds the location, known or not, and a place that travel never reveals counts with a
        /// radius of one sector. Else on the location itself.</summary>
        public Vector2Int ArrivalTile(Vector2Int tile)
        {
            int nearest = NearestInRange(tile.x, tile.y, safe: true);
            return nearest > 0 && TryGet(nearest, out Area area) ? new Vector2Int((int)area.TileX, (int)area.TileY) : tile;
        }

        /// <summary>The party is at a location (engine <c>sub_564A70</c>): the nearest area whose own radius holds it
        /// (<c>area_get_nearest_area_in_range</c>, safe = false, so <c>Radius:-1</c> areas never match) becomes known and stops
        /// being the "new" one. Returns the area when it was not known before, else 0.</summary>
        public int Reach(long tileX, long tileY)
        {
            CharacterStory story = Story;
            if (story == null) return 0;
            int nearest = NearestInRange(tileX, tileY, safe: false);
            if (nearest == 0) return 0;
            bool isNew = !story.AreaKnown(nearest);
            if (isNew) story.MarkAreaKnown(nearest);
            if (story.LastKnownArea == nearest) story.LastKnownArea = 0;
            return isNew ? nearest : 0;
        }

        // Engine location_dist: the larger of the two axis distances.
        private static long Distance(Area area, long tileX, long tileY)
            => Math.Max(Math.Abs(area.TileX - tileX), Math.Abs(area.TileY - tileY));
    }
}
