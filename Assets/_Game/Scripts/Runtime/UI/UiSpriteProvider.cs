using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Runtime.Art;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Loads UI sprites from the player's installed game data at runtime (e.g. <c>art/interface/*.art</c>),
    /// so no original art ships in the build — windows reference art by path and this fills them in.
    /// Sprites are cached by (path, frame, border). Backed by the same VFS the world rendering uses.
    /// </summary>
    public sealed class UiSpriteProvider : IDisposable
    {
        private readonly DatVirtualFileSystem _vfs;
        private readonly FontLetters _letters;
        private readonly Func<int, Font> _openFonts;
        private readonly Dictionary<Sprite, Vector2> _hotspots = new Dictionary<Sprite, Vector2>();

        internal Vector2 Hotspot(Sprite sprite) => sprite && _hotspots.TryGetValue(sprite, out var point) ? point : default;

        private readonly Dictionary<(string, int, Vector4), Sprite> _cache = new Dictionary<(string, int, Vector4), Sprite>();
        private Formats.Text.MesFile _interfaceMes; // interface.mes: art number → file name (lazy)

        /// <param name="letters">Letters for the fonts that lack them.</param>
        /// <param name="openFonts">What stands for a font of the original in <see cref="GetTextFont"/>, by its art number;
        /// the original's own letters when left out.</param>
        public UiSpriteProvider(DatVirtualFileSystem vfs, FontLetters letters = null, Func<int, Font> openFonts = null)
        {
            _vfs = vfs;
            _letters = letters;
            _openFonts = openFonts;
        }

        /// <summary>Sprite for an interface-art NUMBER (the engine's <c>tig_art_interface_id_create</c> ids,
        /// resolved through <c>art/interface/interface.mes</c>) — for art chosen at runtime, e.g. the spell
        /// icons per selected college. Builders bake paths instead; this is the dynamic path.</summary>
        public Sprite GetInterfaceSprite(int artNum, int frame = 0)
        {
            if (_vfs == null) return null;
            if (_interfaceMes == null && _vfs.Exists("art/interface/interface.mes"))
                _interfaceMes = Formats.Text.MesReader.Read(_vfs.ReadAllBytes("art/interface/interface.mes"));
            string name = _interfaceMes?.Get(artNum)?.Trim();
            return string.IsNullOrEmpty(name) ? null : GetSprite("art/interface/" + name, frame);
        }

        /// <summary>The engine bitmap font kept in an interface art (one frame per character) — the
        /// written-item window's fonts; null when the art is missing.</summary>
        public TigFont GetInterfaceFont(int artNum)
        {
            if (_fonts.TryGetValue(artNum, out TigFont font)) return font;
            try
            {
                if (_vfs != null && _interfaceMes == null && _vfs.Exists("art/interface/interface.mes"))
                    _interfaceMes = Formats.Text.MesReader.Read(_vfs.ReadAllBytes("art/interface/interface.mes"));
                string name = _interfaceMes?.Get(artNum)?.Trim();
                string path = string.IsNullOrEmpty(name) ? null
                    : "art/interface/" + (name.EndsWith(".art", StringComparison.OrdinalIgnoreCase) ? name : name + ".art");
                if (path != null && _vfs.Exists(path))
                {
                    font = new TigFont(ArtReader.Read(_vfs.ReadAllBytes(path)), _vfs.CodePageOf(path)) /* whoever brings a font has drawn his letters */;
                    if (_letters != null) font.Add(_letters.Of(artNum, font.LineHeight));
                }
            }
            catch (Exception ex) { Debug.LogWarning($"UI font {artNum} failed to load: {ex.Message}"); }
            _fonts[artNum] = font;
            return font;
        }

        private readonly Dictionary<int, TigFont> _fonts = new Dictionary<int, TigFont>();

        /// <summary>The font for a TextMeshPro text, or the open one in its place; null when the art is missing.</summary>
        public UiFont GetTextFont(int artNum)
        {
            if (_textFonts.TryGetValue(artNum, out UiFont text)) return text;
            TigFont font = GetInterfaceFont(artNum);
            if (font != null)
            {
                Font open = _openFonts?.Invoke(artNum);
                text = open ? new UiFont(open, font, open.name + " for " + artNum) : new UiFont(new TigFontAtlas(font), "Font" + artNum);
            }
            _textFonts[artNum] = text;
            return text;
        }

        private readonly Dictionary<int, UiFont> _textFonts = new Dictionary<int, UiFont>();

        public void Dispose()
        {
            foreach (UiFont font in _textFonts.Values) font?.Dispose();
            _textFonts.Clear();
        }

        /// <summary>The art path of an interface-art NUMBER (through <c>interface.mes</c>), or null.</summary>
        public string InterfacePath(int artNum)
        {
            if (_vfs == null) return null;
            if (_interfaceMes == null && _vfs.Exists("art/interface/interface.mes"))
                _interfaceMes = Formats.Text.MesReader.Read(_vfs.ReadAllBytes("art/interface/interface.mes"));
            string name = _interfaceMes?.Get(artNum)?.Trim();
            return string.IsNullOrEmpty(name) ? null : "art/interface/" + name;
        }

        /// <summary>The frame an engine button shows in a state (tig button.c:263-272): 0 at rest, the
        /// art's frame 1 while pressed, frame 2 with the pointer inside — and a frame the art does not
        /// have is frame 0 (<c>tig_art_id_frame_inc</c> wraps, art.c:979). So a two-frame button looks
        /// at rest under the pointer, and a one-frame button never changes.</summary>
        public Sprite GetButtonSprite(string artPath, int state)
        {
            int frames = FrameCount(artPath);
            return frames == 0 ? null : GetSprite(artPath, state < frames ? state : 0);
        }

        /// <summary>The number of frames of an art (its first rotation); 0 when it cannot be read.</summary>
        public int FrameCount(string artPath)
        {
            if (string.IsNullOrEmpty(artPath) || _vfs == null) return 0;
            if (_frameCounts.TryGetValue(artPath, out int count)) return count;
            try
            {
                string path = artPath.EndsWith(".art", StringComparison.OrdinalIgnoreCase) ? artPath : artPath + ".art";
                if (_vfs.Exists(path)) count = ArtReader.Read(_vfs.ReadAllBytes(path)).Rotations[0].Frames.Length;
            }
            catch (Exception ex) { Debug.LogWarning($"UI art '{artPath}' failed to load: {ex.Message}"); }
            _frameCounts[artPath] = count;
            return count;
        }

        private readonly Dictionary<string, int> _frameCounts = new Dictionary<string, int>();

        /// <summary>One character of an engine bitmap font as a white sprite whose alpha is the glyph's
        /// coverage — for the fonts that are pictures (the discipline icons of fonts 300 and 370): an
        /// <c>Image</c> tints it to the ink. Null when the font is missing or the glyph is empty.</summary>
        public Sprite GetGlyphSprite(int fontArtNum, char ch)
        {
            if (_glyphs.TryGetValue((fontArtNum, ch), out Sprite cached)) return cached;
            Sprite sprite = null;
            TigFont font = GetInterfaceFont(fontArtNum);
            ArtFrame frame = font?.Frame(ch);
            if (frame != null && frame.Width > 0 && frame.Height > 0)
            {
                var pixels = new Color32[frame.Width * frame.Height];
                for (int y = 0; y < frame.Height; y++)
                {
                    int row = (frame.Height - 1 - y) * frame.Width; // textures are bottom row first
                    for (int x = 0; x < frame.Width; x++)
                        pixels[row + x] = new Color32(255, 255, 255, font.Coverage(frame.Indices[y * frame.Width + x]));
                }

                var texture = new Texture2D(frame.Width, frame.Height, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    name = $"Glyph{fontArtNum}_{(int)ch}",
                };
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                sprite = Sprite.Create(texture, new Rect(0, 0, frame.Width, frame.Height), new Vector2(0.5f, 0.5f), 100f);
            }

            _glyphs[(fontArtNum, ch)] = sprite;
            return sprite;
        }

        private readonly Dictionary<(int, char), Sprite> _glyphs = new Dictionary<(int, char), Sprite>();

        /// <summary>A sprite with its colours made gray the engine's way
        /// (<c>tig_color_rgb_to_grayscale</c>, tig color.c:85: <c>(77·r + 150·g + 28·b) / 255</c>) — what
        /// <c>TIG_PALETTE_MODIFY_GRAYSCALE</c> does to an art's palette. The sprite itself when its
        /// texture cannot be read.</summary>
        public Sprite Grayscale(Sprite sprite)
        {
            if (!sprite) return sprite;
            if (_gray.TryGetValue(sprite, out Sprite cached)) return cached;
            Sprite gray = sprite;
            try
            {
                Rect area = sprite.textureRect;
                int width = Mathf.RoundToInt(area.width), height = Mathf.RoundToInt(area.height);
                Color[] source = sprite.texture.GetPixels(Mathf.RoundToInt(area.x), Mathf.RoundToInt(area.y), width, height);
                var pixels = new Color32[source.Length];
                for (int i = 0; i < source.Length; i++)
                {
                    Color32 c = source[i];
                    byte level = (byte)((c.r * 77 + c.g * 150 + c.b * 28) / 255);
                    pixels[i] = new Color32(level, level, level, c.a);
                }

                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
                {
                    filterMode = sprite.texture.filterMode,
                    wrapMode = TextureWrapMode.Clamp,
                    name = sprite.texture.name + "Gray",
                };
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                gray = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), sprite.pixelsPerUnit);
            }
            catch (Exception ex) { Debug.LogWarning($"UI sprite '{sprite.name}' cannot be made gray: {ex.Message}"); }

            _gray[sprite] = gray;
            return gray;
        }

        private readonly Dictionary<Sprite, Sprite> _gray = new Dictionary<Sprite, Sprite>();

        /// <summary>Sprite for an art path (".art" optional). <paramref name="border"/> = 9-slice in pixels (L,B,R,T).</summary>
        public Sprite GetSprite(string artPath, int frame = 0, Vector4 border = default)
        {
            if (string.IsNullOrEmpty(artPath) || _vfs == null) return null;

            var key = (artPath, frame, border);
            if (_cache.TryGetValue(key, out Sprite cached)) return cached;

            Sprite sprite = null;
            try
            {
                string path = artPath.EndsWith(".art", StringComparison.OrdinalIgnoreCase) ? artPath : artPath + ".art";
                if (_vfs.Exists(path))
                {
                    ArtFile art = ArtReader.Read(_vfs.ReadAllBytes(path));
                    ArtFrame[] frames = art.Rotations[0].Frames;
                    ArtFrame f = frames[Mathf.Clamp(frame, 0, frames.Length - 1)];
                    Texture2D tex = ArtTextureFactory.CreateTexture(f, art.PrimaryPalette, keepsPixels: true); // the pointer and Grayscale read them
                    var rect = new Rect(0, 0, tex.width, tex.height);
                    sprite = Sprite.Create(tex, rect, new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
                    _hotspots[sprite] = new Vector2(f.HotX, f.HotY);
                }
            }
            catch (Exception ex) { Debug.LogWarning($"UI sprite '{artPath}' failed to load: {ex.Message}"); }

            _cache[key] = sprite; // cache misses too (null) so we don't retry a bad path every frame
            return sprite;
        }
    }
}
