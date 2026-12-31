using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.Art
{
    /// <summary>
    /// An engine bitmap font: an interface art with one frame per character (<c>tig/font.c</c>). The
    /// frame of a character is its byte value minus 31; a value below 31 (tab, line feed) falls on the
    /// last frame and one past the end on frame 0 (<c>tig_art_id_frame_set</c>). The pen advances by the
    /// frame's hot-x. A pixel's coverage is the RED channel of its palette colour
    /// (<c>tig_color_alpha</c>), palette index 0 being empty; the ink colour comes from the caller.
    /// Characters are given in Unicode; the <see cref="CodePage"/> of the install tells which frame is theirs.
    /// </summary>
    public sealed class TigFont : ITigFontMetrics
    {
        private const int FirstCharacter = 31, TabAdvance = 20;
        private const char Yo = '\u0451', CapitalYo = '\u0401', Ye = '\u0435', CapitalYe = '\u0415'; // Cyrillic
        private const char WesternYo = '\u00EB', CapitalWesternYo = '\u00CB'; // e with two dots: the same picture

        private readonly ArtFrame[] _frames;
        private readonly CodePage _page;
        private readonly Dictionary<char, ArtFrame> _added = new Dictionary<char, ArtFrame>();
        private readonly char _yo = Yo, _capitalYo = CapitalYo; // the characters whose pictures are taken for these two
        private readonly byte[] _coverage = new byte[ArtPalette.ColorCount];

        /// <param name="page">Which letters the pictures from 0x80 on show; the western ones when left out.</param>
        public TigFont(ArtFile art, CodePage page = null)
        {
            _page = page ?? CodePage.Western;
            _frames = art.Rotations[0].Frames;
            ArtPalette palette = art.PrimaryPalette;
            for (int i = 1; i < _coverage.Length && palette != null && i < palette.Colors.Length; i++)
                _coverage[i] = palette.Colors[i].R;
            if (_page.TryCode(WesternYo, out _)) (_yo, _capitalYo) = (WesternYo, CapitalWesternYo);
            // Russian fonts often have a cedilla in the place of this letter still.
            else if (InkHeight(Yo) <= InkHeight(Ye)) (_yo, _capitalYo) = (Ye, CapitalYe);
        }

        /// <summary>Gives the font letters that its pictures do not have. Those it has stay.</summary>
        public void Add(IReadOnlyList<FontLetters.Letter> letters)
        {
            foreach (FontLetters.Letter letter in letters)
            {
                if (_page.TryCode(letter.Character, out _)) continue;
                var indices = new byte[letter.Ink.Length];
                for (int i = 0; i < indices.Length; i++) indices[i] = Nearest(letter.Ink[i]);
                _added[letter.Character] = new ArtFrame(letter.Width, LineHeight, letter.Advance, 0, 0, 0, indices);
            }
        }

        // The colour of the font's palette with this much ink.
        private byte Nearest(byte ink)
        {
            int best = 0;
            for (int i = 1; i < _coverage.Length; i++)
                if (Math.Abs(_coverage[i] - ink) < Math.Abs(_coverage[best] - ink)) best = i;
            return (byte)best;
        }

        /// <summary>The height of a line: every glyph of a font is as tall as the others.</summary>
        public int LineHeight => Frame(' ').Height;

        /// <summary>The height of a capital letter.</summary>
        public int CapHeight => Ink('H', out _, out int top, out _, out int bottom) ? bottom - top : 1;

        /// <summary>From the top of a line to its base line. A few fonts do not name it; there it is where a capital ends.</summary>
        public int Ascent
        {
            get
            {
                if (Frame('H').HotY > 0) return Frame('H').HotY;
                Ink('H', out _, out _, out _, out int bottom);
                return bottom;
            }
        }

        /// <summary>The characters that have a frame of their own, from the space on.</summary>
        public IEnumerable<char> Characters
        {
            get
            {
                for (int code = ' '; code <= Math.Min(byte.MaxValue, _frames.Length - 1 + FirstCharacter); code++) yield return _page.CharAt(code);
                foreach (char letter in _added.Keys) yield return letter;
                if (_added.Count > 0)
                {
                    yield return Yo;
                    yield return CapitalYo;
                }
            }
        }

        /// <summary>The font has a picture for the character, not just one it draws in its place.</summary>
        public bool Has(char ch) => _added.ContainsKey(ch) || ((ch == Yo || ch == CapitalYo) && _added.Count > 0) || _page.TryCode(ch, out _);

        public ArtFrame Frame(char ch)
        {
            if (_added.TryGetValue(ch, out ArtFrame added)) return added;
            return OwnFrame(ch == Yo ? _yo : ch == CapitalYo ? _capitalYo : ch);
        }

        private ArtFrame OwnFrame(char ch)
        {
            int index = (_page.TryCode(ch, out byte code) ? code : CodePage.ByteOf(ch)) - FirstCharacter;
            if (index < 0) index = _frames.Length - 1;
            else if (index >= _frames.Length) index = 0;
            return _frames[index];
        }

        private int InkHeight(char ch) => Ink(OwnFrame(ch), out _, out int top, out _, out int bottom) ? bottom - top : 0;

        /// <summary>The part of a character's frame that has ink: right and bottom are the first column and row without.
        /// False when there is none.</summary>
        internal bool Ink(char ch, out int left, out int top, out int right, out int bottom) => Ink(Frame(ch), out left, out top, out right, out bottom);

        private bool Ink(ArtFrame frame, out int left, out int top, out int right, out int bottom)
        {
            left = frame.Width;
            top = frame.Height;
            right = bottom = 0;
            for (int y = 0; y < frame.Height; y++)
            {
                for (int x = 0; x < frame.Width; x++)
                {
                    if (_coverage[frame.Indices[y * frame.Width + x]] == 0) continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x + 1);
                    top = Math.Min(top, y);
                    bottom = y + 1;
                }
            }
            return right > 0;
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
