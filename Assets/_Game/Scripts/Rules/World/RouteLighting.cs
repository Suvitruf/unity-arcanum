using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>A tile-centre sample of the original light ART masks (light.c:sub_4D89E0).
    /// Frames and source positions are fixed for the duration of a path query.</summary>
    public sealed class RouteLighting
    {
        internal delegate void AmbientAt(Vector2Int tile, out Color32 indoor, out Color32 outdoor, out bool outdoorTile);
        private readonly AmbientAt _ambient;
        private readonly Dictionary<Vector2Int, List<LightSource>> _buckets = new Dictionary<Vector2Int, List<LightSource>>();
        private readonly Dictionary<Vector2Int, int> _samples = new Dictionary<Vector2Int, int>();

        internal RouteLighting(AmbientAt ambient) => _ambient = ambient;

        internal void Add(in LightSource source)
        {
            // Index the actual mask rectangle. Bit shifts floor-divide correctly at negative coordinates.
            int lastX = (source.Left + source.Frame.Width - 1) >> 8;
            int lastY = (source.Top + source.Frame.Height - 1) >> 7;
            for (int by = source.Top >> 7; by <= lastY; by++)
            {
                for (int bx = source.Left >> 8; bx <= lastX; bx++)
                {
                    var bucket = new Vector2Int(bx, by);
                    if (!_buckets.TryGetValue(bucket, out List<LightSource> sources))
                        _buckets[bucket] = sources = new List<LightSource>();
                    sources.Add(source);
                }
            }
        }

        public int Luminance(Vector2Int tile)
        {
            if (_samples.TryGetValue(tile, out int luminance)) return luminance;
            luminance = Grayscale(ColorAt(tile, 40 * (tile.y - tile.x), 20 * (tile.y + tile.x)));
            _samples.Add(tile, luminance);
            return luminance;
        }

        internal Color32 ColorAt(Vector2Int tile, int x, int y)
        {
            _ambient(tile, out Color32 indoor, out Color32 outdoor, out bool outdoorTile);
            Color32 color = outdoorTile ? outdoor : indoor;
            if (_buckets.TryGetValue(new Vector2Int(x >> 8, y >> 7), out List<LightSource> sources))
                foreach (LightSource source in sources) color = source.Apply(color, indoor, outdoor, x, y);
            return color;
        }

        // Retail 0x4D92C3 sums three individually truncated lookup table entries (0x52C9B0).
        internal static int Grayscale(Color32 color) => color.r * 30 / 100 + color.g * 59 / 100 + color.b * 11 / 100;
    }
}
