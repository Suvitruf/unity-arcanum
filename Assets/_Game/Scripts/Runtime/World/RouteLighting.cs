using System.Collections.Generic;
using Arcanum.Formats.Art;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>A tile-centre sample of the original light ART masks (light.c:sub_4D89E0).
    /// Frames and source positions are fixed for the duration of a path query.</summary>
    public sealed class RouteLighting
    {
        private readonly struct Source
        {
            public readonly ArtFrame Frame;
            public readonly ArtColor[] Palette;
            public readonly int Left, Top;
            public readonly Color32 Tint;
            public readonly uint Flags;

            public Source(ArtFrame frame, ArtColor[] palette, int x, int y, Color32 tint, uint flags)
            {
                Frame = frame;
                Palette = palette;
                Left = x - frame.HotX;
                Top = y - frame.HotY;
                Tint = tint;
                Flags = flags;
            }

            public Color32 Apply(Color32 current, Color32 indoor, Color32 outdoor, int x, int y)
            {
                int px = x - Left, py = y - Top;
                if ((uint)px >= Frame.Width || (uint)py >= Frame.Height) return current;
                ArtColor pixel = Palette[Frame.Indices[py * Frame.Width + px]];
                ArtColor key = Palette[0];
                if (pixel.R == key.R && pixel.G == key.G && pixel.B == key.B) return current;
                Color32 tint = (Flags & 8) != 0 ? indoor : (Flags & 16) != 0 ? outdoor : Tint;
                int sign = (Flags & 2) != 0 ? -1 : 1;
                return new Color32(
                    (byte)Mathf.Clamp(current.r + sign * (pixel.R * tint.r / 255), 0, 255),
                    (byte)Mathf.Clamp(current.g + sign * (pixel.G * tint.g / 255), 0, 255),
                    (byte)Mathf.Clamp(current.b + sign * (pixel.B * tint.b / 255), 0, 255), 255);
            }
        }

        internal delegate void AmbientAt(Vector2Int tile, out Color32 indoor, out Color32 outdoor, out bool outdoorTile);
        private readonly AmbientAt _ambient;
        private readonly Dictionary<Vector2Int, List<Source>> _buckets = new Dictionary<Vector2Int, List<Source>>();
        private readonly Dictionary<Vector2Int, int> _samples = new Dictionary<Vector2Int, int>();

        internal RouteLighting(AmbientAt ambient) => _ambient = ambient;

        internal void Add(ArtFile art, uint aid, int x, int y, Color32 tint, uint flags, int frameAdvance)
        {
            if ((flags & 1) != 0 || art?.PrimaryPalette == null || art.Rotations.Count == 0) return;
            int rotation = art.Rotations.Count == 1 ? 0 : (int)(aid >> 9) & 7;
            if (rotation >= art.Rotations.Count) return;
            ArtFrame[] frames = art.Rotations[rotation].Frames;
            if (frames.Length == 0) return;
            int frame = ((int)((aid >> 12) & 127) + frameAdvance) % frames.Length;
            var source = new Source(frames[frame], art.PrimaryPalette.Colors, x, y, tint, flags);
            if (source.Frame.Width == 0 || source.Frame.Height == 0) return;
            // Index the actual mask rectangle. Bit shifts floor-divide correctly at negative coordinates.
            int lastX = (source.Left + source.Frame.Width - 1) >> 8;
            int lastY = (source.Top + source.Frame.Height - 1) >> 7;
            for (int by = source.Top >> 7; by <= lastY; by++)
            {
                for (int bx = source.Left >> 8; bx <= lastX; bx++)
                {
                    var bucket = new Vector2Int(bx, by);
                    if (!_buckets.TryGetValue(bucket, out List<Source> sources))
                        _buckets[bucket] = sources = new List<Source>();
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
            if (_buckets.TryGetValue(new Vector2Int(x >> 8, y >> 7), out List<Source> sources))
                foreach (Source source in sources) color = source.Apply(color, indoor, outdoor, x, y);
            return color;
        }

        // Retail 0x4D92C3 sums three individually truncated lookup table entries (0x52C9B0).
        internal static int Grayscale(Color32 color) => color.r * 30 / 100 + color.g * 59 / 100 + color.b * 11 / 100;
    }
}
