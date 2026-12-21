using System.Collections.Generic;
using Arcanum.Formats.Text;
using Arcanum.Formats.Tiles;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private int _mapLightScheme = 1;
        private MesFile _lightSchemeNames;
        private readonly Dictionary<int, Color32[,]> _hourlyLightSchemes = new Dictionary<int, Color32[,]>();

        // The local PC's sector selects one scheme for the world. The sampled tile's ART selects indoor/outdoor.
        internal void RouteAmbient(Vector2Int tile, out Color32 indoor, out Color32 outdoor, out bool outdoorTile)
        {
            Vector2Int sector = WorldState.SectorOf(tile.x, tile.y);
            Vector2Int offset = WorldState.OffsetInSector(tile.x, tile.y);
            outdoorTile = _terrainTiles.TryGetValue(sector, out uint[] tiles)
                && TileArtId.TileType(tiles[offset.y * WorldState.SectorSize + offset.x]) != 0;
            Vector2Int player = PlayerTile;
            int id = _sectors.TryGetValue(WorldState.SectorOf(player.x, player.y), out SectorHandle active)
                && active.LightScheme > 0 ? active.LightScheme : _mapLightScheme;
            if (!_hourlyLightSchemes.TryGetValue(id, out Color32[,] scheme) && _vfs != null)
            {
                _lightSchemeNames ??= LoadMesIfExists("rules/lighting schemes.mes");
                string name = _lightSchemeNames?.Get(id);
                scheme = ParseRouteLightScheme(name != null ? LoadMesIfExists("rules/" + name + ".mes") : null);
                _hourlyLightSchemes[id] = scheme;
            }
            int hour = _timeOfDay ? (int)_timeOfDay.Hour : 12;
            outdoor = scheme != null ? scheme[hour, 0] : (Color32)Color.white;
            indoor = scheme != null ? scheme[hour, 1] : (Color32)Color.white;
        }

        // light_scheme_parse uses an integer increment per channel. Discarded remainders carry into
        // subsequent interpolated intervals because the engine reuses the running color at each anchor.
        internal static Color32[,] ParseRouteLightScheme(MesFile table)
        {
            if (table == null) return null;
            var colors = new Color32[24, 2];
            int[] running = new int[6], target = new int[6];
            int previous = 0;
            for (int hour = 0; hour < 24; hour++)
            {
                string row = table.Get(hour);
                if (string.IsNullOrWhiteSpace(row)) continue;
                string[] fields = row.Split(',');
                if (fields.Length != 6) return null;
                for (int channel = 0; channel < 6; channel++)
                    if (!int.TryParse(fields[channel], out target[channel])) return null;
                for (int channel = 0; channel < 6; channel++)
                {
                    if (hour - previous > 1)
                    {
                        int delta = (target[channel] - running[channel]) / (hour - previous);
                        for (int t = previous; t < hour; t++)
                        {
                            SetChannel(t, channel, running[channel]);
                            running[channel] += delta;
                        }
                    }
                    else running[channel] = target[channel];
                    SetChannel(hour, channel, target[channel]);
                }
                previous = hour;
            }
            return colors;

            void SetChannel(int hour, int channel, int value)
            {
                ref Color32 color = ref colors[hour, channel / 3];
                color[channel % 3] = (byte)value;
                color.a = 255;
            }
        }
    }
}
