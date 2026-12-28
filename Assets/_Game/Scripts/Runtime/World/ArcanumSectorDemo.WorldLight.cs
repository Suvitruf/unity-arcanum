using Arcanum.Formats.Tiles;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // What WorldLight and SunShadows ask of the world. What is public answers by itself.
    public sealed partial class ArcanumSectorDemo : ILitWorld
    {
        LoadedMap ILitWorld.Map => _map;

        int ILitWorld.Layer => gameObject.layer;

        bool ILitWorld.IsOutdoors(Vector2Int tile) => IsOutdoors(tile);

        private bool IsOutdoors(Vector2Int tile)
        {
            Vector2Int offset = WorldState.OffsetInSector(tile.x, tile.y);
            return _map.Ground.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out uint[] tiles)
                && TileArtId.TileType(tiles[offset.y * WorldState.SectorSize + offset.x]) != 0;
        }

        // The player's own Tile is where he came in.
        private int? ObjectSkillLuminance(WorldObject target)
            => target && _vfs != null ? _light.LuminanceOf(target, LiveTile(target)) : null;
    }
}
