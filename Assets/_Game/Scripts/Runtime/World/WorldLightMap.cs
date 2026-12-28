using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The light of the visible ground, as the engine works it out (light.c:light_render_internal,
    /// sub_4DA360, sub_4DC210): the masks of the lights are read at one point for every 40×20 pixels, which
    /// are the corners, the edge middles and the centres of the tiles. The shaders of the world read the
    /// result (<c>Shaders/WorldLight.hlsl</c>).
    /// <para>Ten layers lie one above the other: the ground, the things standing on it, the walls along
    /// one axis and along the other, each with the colour of an indoor and of an outdoor tile under it.
    /// The last two are single pixels. The shade of a tree has one clear pixel, where it is hung: the tree
    /// itself stands on it and is not darkened. No point of the grid would tell.</para>
    /// </summary>
    internal sealed class WorldLightMap : IDisposable
    {
        internal const int CellWidth = 40, CellHeight = 20, Layers = 10;
        internal const int Ground = 0, Objects = 2, WallsX = 4, WallsY = 6, Pixels = 8; // + 1 = over an outdoor tile

        private Color32[] _pixels = Array.Empty<Color32>();
        private Color32[] _lighter = Array.Empty<Color32>(), _darker = Array.Empty<Color32>();
        private Texture2D _texture;

        /// <summary>The points covered: point (i, j) is the pixel (40i, 20j).</summary>
        public RectInt Cells { get; private set; }

        public Texture2D Texture => _texture;

        internal Color32 At(int layer, int i, int j)
            => _pixels[(layer * Cells.height + j - Cells.yMin) * Cells.width + i - Cells.xMin];

        /// <summary>Tells the lights that fall on the points covered from another set of them: most of the
        /// lights of nine sectors are out of the view, and a flame among those changes nothing here.</summary>
        public int SignatureOf(List<LightSource> lights)
        {
            int left = Cells.xMin * CellWidth, right = Cells.xMax * CellWidth, top = Cells.yMin * CellHeight, bottom = Cells.yMax * CellHeight;
            int hash = 17;
            foreach (LightSource light in lights)
            {
                if (light.Left >= right || light.Top >= bottom || light.Left + light.Frame.Width <= left || light.Top + light.Frame.Height <= top) continue;
                unchecked { hash = hash * 31 + light.Signature; }
            }
            return hash;
        }

        public void Build(RectInt cells, List<LightSource> lights, Color32 indoor, Color32 outdoor)
        {
            Cells = cells;
            int count = cells.width * cells.height;
            if (_pixels.Length != count * Layers)
            {
                _pixels = new Color32[count * Layers];
                _lighter = new Color32[count];
                _darker = new Color32[count];
            }
            else
            {
                Array.Clear(_lighter, 0, count);
                Array.Clear(_darker, 0, count);
            }

            indoor.a = outdoor.a = 255;
            for (int layer = 0; layer < Pixels; layer++)
                Array.Fill(_pixels, (layer & 1) == 0 ? indoor : outdoor, layer * count, count);
            Array.Clear(_pixels, Pixels * count, 2 * count);
            foreach (LightSource light in lights)
            {
                Lay(light, light.TintNow(indoor, outdoor), count);
                if (!light.TryPixel(light.Anchor.x, light.Anchor.y, out _)) KeepPixel(light.Anchor, lights, indoor, outdoor, count);
            }

            // The ground is lit from two sums, bright and dark, each cut at 255 on its own (sub_4DA360).
            for (int at = 0; at < count; at++)
            {
                _pixels[at] = LightSource.Subtract(LightSource.Add(indoor, _lighter[at]), _darker[at]);
                _pixels[count + at] = LightSource.Subtract(LightSource.Add(outdoor, _lighter[at]), _darker[at]);
            }
        }

        private void Lay(in LightSource light, Color32 tint, int count)
        {
            ArtFrame frame = light.Frame;
            byte[] indices = frame.Indices;
            ArtColor key = light.Palette[0];
            int left = Mathf.Max(CeilDiv(light.Left, CellWidth), Cells.xMin);
            int right = Mathf.Min(FloorDiv(light.Left + frame.Width - 1, CellWidth), Cells.xMax - 1);
            int top = Mathf.Max(CeilDiv(light.Top, CellHeight), Cells.yMin);
            int bottom = Mathf.Min(FloorDiv(light.Top + frame.Height - 1, CellHeight), Cells.yMax - 1);
            bool dark = light.IsDark;

            for (int j = top; j <= bottom; j++)
            {
                int row = (j * CellHeight - light.Top) * frame.Width - light.Left;
                for (int i = left; i <= right; i++)
                {
                    ArtColor pixel = light.Palette[indices[row + i * CellWidth]];
                    if (pixel.R == key.R && pixel.G == key.G && pixel.B == key.B) continue;
                    var given = new Color32((byte)(pixel.R * tint.r / 255), (byte)(pixel.G * tint.g / 255), (byte)(pixel.B * tint.b / 255), 255);
                    int at = (j - Cells.yMin) * Cells.width + i - Cells.xMin;
                    if (dark) _darker[at] = LightSource.Add(_darker[at], given);
                    else _lighter[at] = LightSource.Add(_lighter[at], given);
                    Mix(Objects * count + at, count, given, dark);

                    // The corners of the tiles. A wall stands on one of the two lines through a corner and is
                    // lit only from its near side: by lights on tiles from that line on.
                    if (((i + j) & 1) == 0) continue;
                    if (light.Tile.x >= (j + 1 - i) / 2) Mix(WallsX * count + at, count, given, dark);
                    if (light.Tile.y >= (i + j + 1) / 2) Mix(WallsY * count + at, count, given, dark);
                }
            }
        }

        // One for a cell of the grid is enough. The alphas say which pixel of the cell it is, 0 for none.
        private void KeepPixel(Vector2Int pixel, List<LightSource> lights, Color32 indoor, Color32 outdoor, int count)
        {
            int i = FloorDiv(pixel.x, CellWidth), j = FloorDiv(pixel.y, CellHeight);
            if (!Cells.Contains(new Vector2Int(i, j))) return;
            Color32 inside = indoor, outside = outdoor;
            foreach (LightSource light in lights)
            {
                inside = light.Apply(inside, indoor, outdoor, pixel.x, pixel.y);
                outside = light.Apply(outside, indoor, outdoor, pixel.x, pixel.y);
            }

            inside.a = (byte)(pixel.x - i * CellWidth + 1);
            outside.a = (byte)(pixel.y - j * CellHeight + 1);
            int at = Pixels * count + (j - Cells.yMin) * Cells.width + i - Cells.xMin;
            _pixels[at] = inside;
            _pixels[at + count] = outside;
        }

        private void Mix(int at, int count, Color32 given, bool dark)
        {
            _pixels[at] = dark ? LightSource.Subtract(_pixels[at], given) : LightSource.Add(_pixels[at], given);
            at += count;
            _pixels[at] = dark ? LightSource.Subtract(_pixels[at], given) : LightSource.Add(_pixels[at], given);
        }

        /// <summary>Hands the points to the graphics card. The bytes stay as they are (no sRGB).</summary>
        public void Upload()
        {
            int width = Cells.width, height = Cells.height * Layers;
            if (!_texture || _texture.width != width || _texture.height != height)
            {
                Dispose();
                _texture = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false, linear: true)
                {
                    name = "WorldLightMap",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
            }

            _texture.SetPixelData(_pixels, 0);
            _texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        public void Dispose()
        {
            if (!_texture) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(_texture);
            else UnityEngine.Object.DestroyImmediate(_texture);
            _texture = null;
        }

        internal static int FloorDiv(int value, int by) => value >= 0 ? value / by : -((-value + by - 1) / by);

        internal static int CeilDiv(int value, int by) => -FloorDiv(-value, by);
    }
}
