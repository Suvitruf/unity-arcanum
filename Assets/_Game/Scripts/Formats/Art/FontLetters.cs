using System;
using System.Collections.Generic;

namespace Arcanum.Formats.Art
{
    /// <summary>
    /// The letters that the fonts of the original lack and a translation needs: a file of the translation
    /// (documentation_unity/languages.md). For every font its number, the height of a line and the letters, each with its width, its
    /// advance and the ink of its pixels in sixteen steps, two pixels to a byte.
    /// </summary>
    public sealed class FontLetters
    {
        public readonly struct Letter
        {
            public readonly char Character;
            public readonly int Width, Advance;
            /// <summary>0 to 255 for every pixel, the top row first.</summary>
            public readonly byte[] Ink;

            public Letter(char character, int width, int advance, byte[] ink)
            {
                Character = character;
                Width = width;
                Advance = advance;
                Ink = ink;
            }
        }

        private const int Step = 17; // sixteen steps from 0 to 255

        private readonly byte[] _bytes;
        private readonly Dictionary<int, int> _places = new Dictionary<int, int>(); // font → where it begins, after its number

        public FontLetters(byte[] bytes)
        {
            _bytes = bytes;
            for (int at = 0; at < bytes.Length;)
            {
                _places[Short(at)] = at + 2;
                int line = bytes[at + 2], count = Short(at + 3);
                at += 5;
                for (; count > 0; count--) at += 4 + Packed(bytes[at + 2] * line);
            }
        }

        /// <summary>The letters for a font of the interface by its art number; none when the file has none for it, or was
        /// made for lines of another height.</summary>
        public IReadOnlyList<Letter> Of(int fontArt, int lineHeight)
        {
            if (!_places.TryGetValue(fontArt, out int at) || _bytes[at] != lineHeight) return Array.Empty<Letter>();
            var letters = new Letter[Short(at + 1)];
            at += 3;
            for (int i = 0; i < letters.Length; i++)
            {
                int width = _bytes[at + 2], advance = _bytes[at + 3];
                var ink = new byte[width * lineHeight];
                for (int p = 0; p < ink.Length; p++) ink[p] = (byte)((_bytes[at + 4 + p / 2] >> 4 * (p % 2) & 15) * Step);
                letters[i] = new Letter((char)Short(at), width, advance, ink);
                at += 4 + Packed(ink.Length);
            }
            return letters;
        }

        private static int Packed(int pixels) => (pixels + 1) / 2;

        private int Short(int at) => _bytes[at] | _bytes[at + 1] << 8;
    }
}
