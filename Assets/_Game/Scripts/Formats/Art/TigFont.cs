using System;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.Art
{
    /// <summary>
    /// An engine bitmap font: an interface art with one frame per character (<c>tig/font.c</c>). The
    /// frame of a character is its byte value minus 31; a value below 31 (tab, line feed) falls on the
    /// last frame and one past the end on frame 0 (<c>tig_art_id_frame_set</c>). The pen advances by the
    /// frame's hot-x. A pixel's coverage is the RED channel of its palette colour
    /// (<c>tig_color_alpha</c>), palette index 0 being empty; the ink colour comes from the caller.
    /// </summary>
    public sealed class TigFont : ITigFontMetrics
    {
        private const int FirstCharacter = 31, TabAdvance = 20;

        private readonly ArtFrame[] _frames;
        private readonly byte[] _coverage = new byte[ArtPalette.ColorCount];

        public TigFont(ArtFile art)
        {
            _frames = art.Rotations[0].Frames;
            ArtPalette palette = art.PrimaryPalette;
            for (int i = 1; i < _coverage.Length && palette != null && i < palette.Colors.Length; i++)
                _coverage[i] = palette.Colors[i].R;
        }

        /// <summary>The height of a line: every glyph of a font is as tall as the others.</summary>
        public int LineHeight => Frame(' ').Height;

        /// <summary>The last character that has a frame of its own.</summary>
        public char LastCharacter => (char)Math.Min(255, _frames.Length - 1 + FirstCharacter);

        public ArtFrame Frame(char ch)
        {
            int index = CodePage.ByteOf(ch) - FirstCharacter;
            if (index < 0) index = _frames.Length - 1;
            else if (index >= _frames.Length) index = 0;
            return _frames[index];
        }

        /// <summary>How much of the ink a palette index lets through, 0–255.</summary>
        public byte Coverage(byte paletteIndex) => _coverage[paletteIndex];

        public void Glyph(char ch, out int width, out int height, out int advance)
        {
            ArtFrame frame = Frame(ch);
            width = frame.Width;
            height = frame.Height;
            advance = frame.HotX + (ch == '\t' ? TabAdvance : 0);
        }
    }
}
