using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Arcanum.Formats.Art
{
    /// <summary>
    /// The letters of an engine bitmap font as one picture of distance fields, from which a text renderer draws them
    /// sharp at any size. The original's letters are a dozen pixels tall and smoothed in sixteen steps: enlarged as they
    /// are, they turn into steps or into a blur. Their steps tell where the outline runs between the pixels, so the
    /// letter is enlarged smoothly (<see cref="Texels"/> times), its outline is taken where the ink covers
    /// <see cref="Edge"/> of a pixel, and every texel keeps its distance to that outline.
    /// </summary>
    public sealed class TigFontAtlas
    {
        /// <summary>The distance, in texels, at which the field reaches 0 outside and 255 inside; as much room is
        /// left around every letter.</summary>
        public const int Spread = 8;

        private const int PictureWidth = 1024;
        private const float Edge = 0.49f; // the outlined letters have as much ink as the original's (0.47 to 0.505 by font)
        private const char NoBreakSpace = '\u00A0';

        /// <summary>One letter: its rectangle in the picture (texels, from the bottom left, without the room around it),
        /// where that lies from the pen on the base line, and how far the pen goes on. A space has no rectangle.</summary>
        public readonly struct Letter
        {
            public readonly char Character;
            public readonly int X, Y, Width, Height;
            public readonly int Left, Top;
            public readonly int Advance;

            public Letter(char character, int x, int y, int width, int height, int left, int top, int advance)
            {
                Character = character;
                X = x;
                Y = y;
                Width = width;
                Height = height;
                Left = left;
                Top = top;
                Advance = advance;
            }
        }

        private sealed class Field
        {
            public char Character;
            public byte[] Values; // the top row first
            public int Width, Height, Left, Top, Advance;
        }

        private readonly List<Letter> _letters = new List<Letter>();

        /// <summary>Texels for a pixel of the font. All sizes below but the font's own three are in texels.</summary>
        public int Texels { get; }

        public int Width => PictureWidth;
        public int Height { get; }

        /// <summary>The fields, a byte a texel, the bottom row first.</summary>
        public byte[] Picture { get; }

        public IReadOnlyList<Letter> Letters => _letters;

        /// <summary>In pixels of the font: a line, from its top to the base line, and a capital letter.</summary>
        public int LineHeight { get; }

        public int Ascent { get; }
        public int CapHeight { get; }

        public TigFontAtlas(TigFont font)
        {
            LineHeight = font.LineHeight;
            Texels = LineHeight <= 22 ? 4 : 2;
            Ink(font, 'H', out _, out int capTop, out _, out int capBottom);
            CapHeight = Math.Max(1, capBottom - capTop);
            Ascent = font.Frame('H').HotY > 0 ? font.Frame('H').HotY : capBottom; // a few fonts do not name their base line

            var fields = new Field[font.LastCharacter - ' ' + 1];
            Parallel.For(0, fields.Length, i => fields[i] = Draw(font, (char)(' ' + i)));
            Array.Sort(fields, (a, b) => b.Height != a.Height ? b.Height.CompareTo(a.Height) : a.Character.CompareTo(b.Character));

            // Row after row, the tallest first.
            var places = new (int x, int y)[fields.Length];
            int x = 0, y = 0, row = 0;
            for (int i = 0; i < fields.Length; i++)
            {
                if (x + fields[i].Width > PictureWidth)
                {
                    x = 0;
                    y += row;
                    row = 0;
                }
                places[i] = (x, y);
                x += fields[i].Width;
                row = Math.Max(row, fields[i].Height);
            }

            Height = (y + row + 3) & ~3;
            Picture = new byte[PictureWidth * Height];
            for (int i = 0; i < fields.Length; i++) Put(fields[i], places[i].x, places[i].y);
        }

        private void Put(Field field, int left, int top)
        {
            int bottom = Height - top - field.Height;
            for (int line = 0; line < field.Height; line++)
                Array.Copy(field.Values, line * field.Width, Picture, (Height - 1 - top - line) * PictureWidth + left, field.Width);
            _letters.Add(field.Width == 0 ? new Letter(field.Character, 0, 0, 0, 0, 0, 0, field.Advance)
                : new Letter(field.Character, left + Spread, bottom + Spread, field.Width - 2 * Spread, field.Height - 2 * Spread,
                    field.Left, field.Top, field.Advance));
        }

        // The part of a frame that has ink: right and bottom are the first column and row without.
        private static bool Ink(TigFont font, char ch, out int left, out int top, out int right, out int bottom)
        {
            ArtFrame frame = font.Frame(ch);
            left = frame.Width;
            top = frame.Height;
            right = bottom = 0;
            for (int y = 0; y < frame.Height; y++)
            {
                for (int x = 0; x < frame.Width; x++)
                {
                    if (font.Coverage(frame.Indices[y * frame.Width + x]) == 0) continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x + 1);
                    top = Math.Min(top, y);
                    bottom = y + 1;
                }
            }
            return right > 0;
        }

        private Field Draw(TigFont font, char ch)
        {
            char shown = ch == NoBreakSpace ? ' ' : ch;
            font.Glyph(shown, out _, out _, out int advance);
            var field = new Field { Character = ch, Advance = advance * Texels };
            if (!Ink(font, shown, out int left, out int top, out int right, out int bottom)) return field;

            // A pixel more on every side, for the outline can run a little outside of the ink.
            left--;
            top--;
            int width = right + 1 - left, height = bottom + 1 - top;
            var ink = new float[width * height];
            ArtFrame frame = font.Frame(shown);
            for (int y = 1; y < height - 1; y++)
                for (int x = 1; x < width - 1; x++)
                    ink[y * width + x] = font.Coverage(frame.Indices[(top + y) * frame.Width + left + x]) / 255f;

            field.Left = left * Texels;
            field.Top = (Ascent - top) * Texels;
            field.Width = width * Texels + 2 * Spread;
            field.Height = height * Texels + 2 * Spread;
            field.Values = Distances(Enlarge(ink, width, height, field.Width, field.Height), field.Width, field.Height);
            return field;
        }

        // Catmull-Rom in both directions; nothing but paper outside of the letter.
        private float[] Enlarge(float[] ink, int width, int height, int toWidth, int toHeight)
        {
            var rows = new float[toWidth * height];
            for (int x = 0; x < toWidth; x++)
            {
                Weights(x, out int first, out float a, out float b, out float c, out float d);
                for (int y = 0; y < height; y++)
                {
                    float At(int column) => (uint)column < (uint)width ? ink[y * width + column] : 0f;
                    rows[y * toWidth + x] = a * At(first) + b * At(first + 1) + c * At(first + 2) + d * At(first + 3);
                }
            }

            var result = new float[toWidth * toHeight];
            for (int y = 0; y < toHeight; y++)
            {
                Weights(y, out int first, out float a, out float b, out float c, out float d);
                for (int x = 0; x < toWidth; x++)
                {
                    float At(int row) => (uint)row < (uint)height ? rows[row * toWidth + x] : 0f;
                    result[y * toWidth + x] = a * At(first) + b * At(first + 1) + c * At(first + 2) + d * At(first + 3);
                }
            }
            return result;
        }

        private void Weights(int texel, out int first, out float a, out float b, out float c, out float d)
        {
            float at = (texel - Spread + 0.5f) / Texels - 0.5f;
            int whole = (int)Math.Floor(at);
            float t = at - whole;
            first = whole - 1;
            a = ((-0.5f * t + 1f) * t - 0.5f) * t;
            b = (1.5f * t - 2.5f) * t * t + 1f;
            c = ((-1.5f * t + 2f) * t + 0.5f) * t;
            d = (0.5f * t - 0.5f) * t * t;
        }

        // The outline as short lines, one through every square of four texels it crosses, and the distance of the texels
        // around to the nearest of them.
        private static byte[] Distances(float[] ink, int width, int height)
        {
            var away = new float[ink.Length]; // squared
            for (int i = 0; i < away.Length; i++) away[i] = Spread * Spread;
            var crossed = new (float x, float y)[4];
            for (int y = 0; y + 1 < height; y++)
            {
                for (int x = 0; x + 1 < width; x++)
                {
                    int i = y * width + x;
                    float a = ink[i], b = ink[i + 1], c = ink[i + width + 1], d = ink[i + width];
                    int count = 0;
                    if (a >= Edge != b >= Edge) crossed[count++] = (x + (Edge - a) / (b - a), y);
                    if (b >= Edge != c >= Edge) crossed[count++] = (x + 1, y + (Edge - b) / (c - b));
                    if (c >= Edge != d >= Edge) crossed[count++] = (x + (Edge - d) / (c - d), y + 1);
                    if (d >= Edge != a >= Edge) crossed[count++] = (x, y + (Edge - a) / (d - a));
                    if (count == 0) continue;
                    // Crossed twice, the corners a and c hang together through the middle, or b and d do.
                    int first = count == 4 && a + b + c + d >= 4 * Edge != a >= Edge ? 1 : 0;
                    for (int n = 0; n < count; n += 2)
                        Approach(away, width, height, crossed[(n + first) % count], crossed[(n + first + 1) % count]);
                }
            }

            var result = new byte[ink.Length];
            for (int i = 0; i < result.Length; i++)
            {
                double distance = Math.Sqrt(away[i]) * (ink[i] >= Edge ? 1 : -1);
                result[i] = (byte)Math.Round(255 * (0.5 + distance / (2 * Spread)));
            }
            return result;
        }

        // Every texel within the spread that is nearer to this piece of the outline than to those before.
        private static void Approach(float[] away, int width, int height, (float x, float y) from, (float x, float y) to)
        {
            float alongX = to.x - from.x, alongY = to.y - from.y;
            float length = Math.Max(1e-12f, alongX * alongX + alongY * alongY);
            int left = Math.Max(0, (int)from.x - Spread), right = Math.Min(width - 1, (int)from.x + 1 + Spread);
            int top = Math.Max(0, (int)from.y - Spread), bottom = Math.Min(height - 1, (int)from.y + 1 + Spread);
            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    float dx = x - from.x, dy = y - from.y;
                    float part = Math.Max(0f, Math.Min(1f, (dx * alongX + dy * alongY) / length));
                    dx -= part * alongX;
                    dy -= part * alongY;
                    float distance = dx * dx + dy * dy;
                    if (distance < away[y * width + x]) away[y * width + x] = distance;
                }
            }
        }
    }
}
