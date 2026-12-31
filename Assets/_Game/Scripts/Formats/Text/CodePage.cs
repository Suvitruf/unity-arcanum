using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Arcanum.Formats.Text
{
    /// <summary>
    /// How the bytes of a text become letters. The original knows none of this: a byte is the number of a picture in the
    /// font, and a translation brings fonts with other pictures. Here every layer of the files has the code page of its
    /// texts and of its fonts, and all that is read through it is Unicode.
    /// </summary>
    public sealed class CodePage
    {
        private const int UpperHalf = 0x80, FirstLetter = 0xC0;

        /// <summary>English and the languages of Western Europe. Its codes from 0xA0 on are Unicode's.</summary>
        public static readonly CodePage Western = new CodePage(1252, "Western European",
            "\u20AC\u0081\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u008D\u017D\u008F"
            + "\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178");

        public static readonly CodePage CentralEuropean = new CodePage(1250, "Central European",
            "\u20AC\u0081\u201A\u0083\u201E\u2026\u2020\u2021\u0088\u2030\u0160\u2039\u015A\u0164\u017D\u0179"
            + "\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u0098\u2122\u0161\u203A\u015B\u0165\u017E\u017A"
            + "\u00A0\u02C7\u02D8\u0141\u00A4\u0104\u00A6\u00A7\u00A8\u00A9\u015E\u00AB\u00AC\u00AD\u00AE\u017B"
            + "\u00B0\u00B1\u02DB\u0142\u00B4\u00B5\u00B6\u00B7\u00B8\u0105\u015F\u00BB\u013D\u02DD\u013E\u017C"
            + "\u0154\u00C1\u00C2\u0102\u00C4\u0139\u0106\u00C7\u010C\u00C9\u0118\u00CB\u011A\u00CD\u00CE\u010E"
            + "\u0110\u0143\u0147\u00D3\u00D4\u0150\u00D6\u00D7\u0158\u016E\u00DA\u0170\u00DC\u00DD\u0162\u00DF"
            + "\u0155\u00E1\u00E2\u0103\u00E4\u013A\u0107\u00E7\u010D\u00E9\u0119\u00EB\u011B\u00ED\u00EE\u010F"
            + "\u0111\u0144\u0148\u00F3\u00F4\u0151\u00F6\u00F7\u0159\u016F\u00FA\u0171\u00FC\u00FD\u0163\u02D9");

        public static readonly CodePage Cyrillic = new CodePage(1251, "Cyrillic",
            "\u0402\u0403\u201A\u0453\u201E\u2026\u2020\u2021\u20AC\u2030\u0409\u2039\u040A\u040C\u040B\u040F"
            + "\u0452\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u0098\u2122\u0459\u203A\u045A\u045C\u045B\u045F"
            + "\u00A0\u040E\u045E\u0408\u00A4\u0490\u00A6\u00A7\u0401\u00A9\u0404\u00AB\u00AC\u00AD\u00AE\u0407"
            + "\u00B0\u00B1\u0406\u0456\u0491\u00B5\u00B6\u00B7\u0451\u2116\u0454\u00BB\u0458\u0405\u0455\u0457"
            + "\u0410\u0411\u0412\u0413\u0414\u0415\u0416\u0417\u0418\u0419\u041A\u041B\u041C\u041D\u041E\u041F"
            + "\u0420\u0421\u0422\u0423\u0424\u0425\u0426\u0427\u0428\u0429\u042A\u042B\u042C\u042D\u042E\u042F"
            + "\u0430\u0431\u0432\u0433\u0434\u0435\u0436\u0437\u0438\u0439\u043A\u043B\u043C\u043D\u043E\u043F"
            + "\u0440\u0441\u0442\u0443\u0444\u0445\u0446\u0447\u0448\u0449\u044A\u044B\u044C\u044D\u044E\u044F");

        /// <summary>UTF-8, which only new tools write.</summary>
        public static readonly CodePage Unicode = new CodePage(65001, "Unicode", "");

        public static readonly IReadOnlyList<CodePage> All = new[] { Western, CentralEuropean, Cyrillic, Unicode };

        private readonly string _letters; // from UpperHalf on; a code past the end is its own letter
        private readonly Dictionary<char, byte> _codes = new Dictionary<char, byte>();

        private CodePage(int number, string name, string letters)
        {
            Number = number;
            Name = name;
            _letters = letters;
            for (int code = UpperHalf; code <= byte.MaxValue; code++) _codes[CharAt(code)] = (byte)code;
        }

        /// <summary>Its number in Windows.</summary>
        public int Number { get; }

        public string Name { get; }

        /// <summary>The page of a number, or null.</summary>
        public static CodePage Find(int number) => All.FirstOrDefault(page => page.Number == number);

        /// <summary>The letter of a code, 0 to 255.</summary>
        public char CharAt(int code)
        {
            int at = code - UpperHalf;
            return at >= 0 && at < _letters.Length ? _letters[at] : (char)code;
        }

        /// <summary>The code of a letter; false when this page does not have it.</summary>
        public bool TryCode(char letter, out byte code)
        {
            code = (byte)letter;
            return letter < UpperHalf || _codes.TryGetValue(letter, out code);
        }

        /// <summary>The byte a letter was in the text it came from, whatever page that had. The original draws the picture of
        /// this number, also when the font is one of other letters.</summary>
        public static byte ByteOf(char letter)
        {
            if (letter <= byte.MaxValue) return (byte)letter;
            foreach (CodePage page in All)
                if (page.TryCode(letter, out byte code)) return code;
            return (byte)'?';
        }

        public string Decode(byte[] bytes)
        {
            if (this == Unicode) return Encoding.UTF8.GetString(bytes);
            var letters = new char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++) letters[i] = CharAt(bytes[i]);
            return new string(letters);
        }

        /// <summary>The same for a text whose characters still are its bytes. What is Unicode already stays as it is.</summary>
        public string Decode(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return raw;
            if (this == Unicode) return raw.Any(ch => ch > byte.MaxValue) ? raw : Decode(raw.Select(ch => (byte)ch).ToArray());
            char[] letters = null;
            for (int i = 0; i < raw.Length; i++)
            {
                char letter = raw[i] <= byte.MaxValue ? CharAt(raw[i]) : raw[i];
                if (letter != raw[i]) (letters ??= raw.ToCharArray())[i] = letter;
            }
            return letters == null ? raw : new string(letters);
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
