using Arcanum.Formats.Art;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// A transparent pixel surface the engine's bitmap-font text is drawn on, glyph by glyph, the way
    /// <c>tig_font_write</c> blits them (constant ink colour, coverage from the glyph). Coordinates are
    /// pixels from the top-left corner. Shown through a point-filtered <see cref="Texture"/> laid 1:1
    /// over the window art.
    /// </summary>
    public sealed class TigTextCanvas
    {
        private readonly int _width, _height;
        private readonly Color32[] _pixels;

        public TigTextCanvas(int width, int height)
        {
            _width = width;
            _height = height;
            _pixels = new Color32[width * height];
            Texture = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false)
            {
                name = "TigTextCanvas",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
        }

        public Texture2D Texture { get; }

        public void Clear()
        {
            var empty = new Color32(0, 0, 0, 0);
            for (int i = 0; i < _pixels.Length; i++) _pixels[i] = empty;
        }

        /// <summary>Blits one glyph with its frame's top-left corner at (<paramref name="x"/>,
        /// <paramref name="y"/>), clipped to the surface. <paramref name="opaque"/> is the engine's
        /// <c>TIG_FONT_NO_ALPHA_BLEND</c>: every covered pixel is written solid, the ink scaled by the
        /// coverage, over whatever was there.</summary>
        public void DrawGlyph(TigFont font, char ch, int x, int y, Color32 ink, bool opaque = false)
        {
            ArtFrame frame = font.Frame(ch);
            byte[] indices = frame.Indices;
            for (int gy = 0; gy < frame.Height; gy++)
            {
                int py = y + gy;
                if (py < 0 || py >= _height) continue;
                int row = (_height - 1 - py) * _width; // the texture is bottom-up
                int src = gy * frame.Width;
                for (int gx = 0; gx < frame.Width; gx++)
                {
                    int px = x + gx;
                    if (px < 0 || px >= _width) continue;
                    byte coverage = font.Coverage(indices[src + gx]);
                    if (coverage == 0) continue;
                    if (opaque)
                    {
                        _pixels[row + px] = new Color32((byte)(ink.r * coverage / 255),
                            (byte)(ink.g * coverage / 255), (byte)(ink.b * coverage / 255), 255);
                        continue;
                    }
                    Color32 old = _pixels[row + px];
                    if (coverage > old.a) _pixels[row + px] = new Color32(ink.r, ink.g, ink.b, coverage);
                }
            }
        }

        public void Apply()
        {
            Texture.SetPixels32(_pixels);
            Texture.Apply(updateMipmaps: false);
        }

        public void Destroy()
        {
            if (Texture) Object.Destroy(Texture);
        }
    }
}
