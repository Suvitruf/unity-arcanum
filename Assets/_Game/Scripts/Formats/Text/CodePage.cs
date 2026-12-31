using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Arcanum.Formats.Text
{
    /// <summary>
    /// How the bytes of a text become letters. The original knows none of this: it draws the glyph of a byte, and a
    /// translation brings fonts with its own letters. Here every layer of the files has the code page of its texts.
    /// </summary>
    public sealed class CodePage
    {
        // The upper half of each: 0x80 to 0xFF. A byte without a letter stays what it is.
        private const string CentralEuropeanLetters = "\u20ac\u0081\u201a\u0083\u201e\u2026\u2020\u2021\u0088\u2030\u0160\u2039\u015a\u0164\u017d\u0179"
            + "\u0090\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u0098\u2122\u0161\u203a\u015b\u0165\u017e\u017a"
            + "\u00a0\u02c7\u02d8\u0141\u00a4\u0104\u00a6\u00a7\u00a8\u00a9\u015e\u00ab\u00ac\u00ad\u00ae\u017b"
            + "\u00b0\u00b1\u02db\u0142\u00b4\u00b5\u00b6\u00b7\u00b8\u0105\u015f\u00bb\u013d\u02dd\u013e\u017c"
            + "\u0154\u00c1\u00c2\u0102\u00c4\u0139\u0106\u00c7\u010c\u00c9\u0118\u00cb\u011a\u00cd\u00ce\u010e"
            + "\u0110\u0143\u0147\u00d3\u00d4\u0150\u00d6\u00d7\u0158\u016e\u00da\u0170\u00dc\u00dd\u0162\u00df"
            + "\u0155\u00e1\u00e2\u0103\u00e4\u013a\u0107\u00e7\u010d\u00e9\u0119\u00eb\u011b\u00ed\u00ee\u010f"
            + "\u0111\u0144\u0148\u00f3\u00f4\u0151\u00f6\u00f7\u0159\u016f\u00fa\u0171\u00fc\u00fd\u0163\u02d9";

        private const string CyrillicSigns = "\u0402\u0403\u201a\u0453\u201e\u2026\u2020\u2021\u20ac\u2030\u0409\u2039\u040a\u040c\u040b\u040f"
            + "\u0452\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u0098\u2122\u0459\u203a\u045a\u045c\u045b\u045f"
            + "\u00a0\u040e\u045e\u0408\u00a4\u0490\u00a6\u00a7\u0401\u00a9\u0404\u00ab\u00ac\u00ad\u00ae\u0407"
            + "\u00b0\u00b1\u0406\u0456\u0491\u00b5\u00b6\u00b7\u0451\u2116\u0454\u00bb\u0458\u0405\u0455\u0457";

        private const int UpperHalf = 0x80, FirstLetter = 0xC0, CyrillicLetters = 0x410;

        /// <summary>English and the languages of Western Europe. Every byte keeps its number, and
        /// <see cref="Dialog.DialogText.ForDisplay"/> makes the quotation marks where a text is shown.</summary>
        public static readonly CodePage Western = new CodePage(1252, "Western European", null);

        public static readonly CodePage CentralEuropean = new CodePage(1250, "Central European", CentralEuropeanLetters);
        public static readonly CodePage Cyrillic = new CodePage(1251, "Cyrillic",
            CyrillicSigns + new string(Enumerable.Range(CyrillicLetters, 0x100 - FirstLetter).Select(letter => (char)letter).ToArray()));

        /// <summary>UTF-8, which only new tools write.</summary>
        public static readonly CodePage Unicode = new CodePage(65001, "Unicode", null);

        public static readonly IReadOnlyList<CodePage> All = new[] { Western, CentralEuropean, Cyrillic, Unicode };

        private readonly string _letters;

        private CodePage(int number, string name, string letters)
        {
            Number = number;
            Name = name;
            _letters = letters;
        }

        /// <summary>Its number in Windows.</summary>
        public int Number { get; }

        public string Name { get; }

        /// <summary>The page of a number, or null.</summary>
        public static CodePage Find(int number) => All.FirstOrDefault(page => page.Number == number);

        public string Decode(byte[] bytes)
        {
            if (this == Unicode) return Encoding.UTF8.GetString(bytes);
            var letters = new char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++) letters[i] = LetterOf(bytes[i]);
            return new string(letters);
        }

        /// <summary>The same for a text whose characters still are its bytes.</summary>
        public string Decode(string bytes)
            => this == Western || string.IsNullOrEmpty(bytes) ? bytes : Decode(bytes.Select(one => (byte)one).ToArray());

        private char LetterOf(byte value) => _letters == null || value < UpperHalf ? (char)value : _letters[value - UpperHalf];

        /// <summary>The byte of a letter, by which the fonts of the original find its picture.</summary>
        public static byte ByteOf(char letter)
        {
            if (letter <= byte.MaxValue) return (byte)letter;
            foreach (CodePage page in All)
            {
                int at = page._letters?.IndexOf(letter) ?? -1;
                if (at >= 0) return (byte)(UpperHalf + at);
            }
            return (byte)'?';
        }

        /// <summary>Tells the page by the texts themselves. A Russian text is nearly all upper half, a French one has a letter
        /// of it here and there, and UTF-8 has its own order of bytes. Korean and other pages of two bytes are not known.</summary>
        public static CodePage Guess(IEnumerable<byte[]> texts)
        {
            const double MostlyUpper = 0.5, MostlyLetters = 0.8, SomeCentral = 0.05;
            int upper = 0, latin = 0, letters = 0, central = 0, foreign = 0, unicode = 0;
            foreach (byte[] text in texts)
            {
                if (!text.Any(one => one >= UpperHalf)) continue;
                foreign++;
                if (IsUnicode(text)) unicode++;
                foreach (byte one in text)
                {
                    if (one >= UpperHalf) upper++;
                    else if (one >= 'A' && one <= 'Z' || one >= 'a' && one <= 'z') latin++;
                    if (one >= FirstLetter || one == 0xA8 || one == 0xB8 || one == 0xB3 || one == 0xBF || one == 0xBA) letters++;
                    if (one == 0xB3 || one == 0xB9 || one == 0x9A || one == 0x9E) central++; // Polish and Czech letters, rare signs in the West
                }
            }
            if (foreign == 0) return Western;
            if (unicode == foreign) return Unicode;
            if (upper > MostlyUpper * (upper + latin)) return letters > MostlyLetters * upper ? Cyrillic : Western;
            return central > SomeCentral * upper ? CentralEuropean : Western;
        }

        private static bool IsUnicode(byte[] text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                byte lead = text[i];
                if (lead < UpperHalf) continue;
                int more = lead >= 0xF0 && lead < 0xF8 ? 3 : lead >= 0xE0 ? 2 : lead >= FirstLetter ? 1 : 0;
                if (more == 0 || lead >= 0xF8 || i + more >= text.Length) return false;
                for (; more > 0; more--)
                    if ((text[++i] & 0xC0) != UpperHalf) return false;
            }
            return true;
        }
    }
}
