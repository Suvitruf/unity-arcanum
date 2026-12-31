using System;
using System.Collections.Generic;
using System.Text;

namespace Arcanum.Formats.Text
{
    /// <summary>
    /// The words of the game in another language. A translation holds nothing but words: <c>{number}{text}</c> for a
    /// message file, <c>{number}{text}{text for a woman}</c> for a dialog, whose conditions, targets and actions stay
    /// those of the player's install. A line takes the place of the original's only while that reads as it did when it
    /// was translated, so a module or a patch with a text of its own keeps it. The sums of the original lines are one
    /// table for all languages (documentation_unity/languages.md).
    /// </summary>
    public sealed class Translation
    {
        private readonly byte[] _originals;
        private readonly Func<string, string> _read;
        private readonly Dictionary<string, int> _places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, string> _own;

        /// <param name="originals">The sums of the original lines.</param>
        /// <param name="read">The text of a file of the translation by its name (<c>mes/intgame</c>, <c>dlg/01009</c>);
        /// null when there is none.</param>
        public Translation(byte[] originals, Func<string, string> read)
        {
            _originals = originals;
            _read = read;
            for (int at = 0; at < originals.Length;)
            {
                int length = Number(ref at);
                string name = Encoding.ASCII.GetString(originals, at, length);
                at += length;
                length = Number(ref at);
                _places[name] = at;
                at += length;
            }
        }

        /// <summary>A text of our own, which no file of the install has, by its English words; these when it has no
        /// translation. The file is <c>own</c>: <c>{English}{translation}</c>.</summary>
        internal string Own(string english)
        {
            if (_own == null)
            {
                _own = new Dictionary<string, string>();
                List<string> fields = MesReader.Fields(_read("own") ?? "");
                for (int i = 0; i + 1 < fields.Count; i += 2) _own[fields[i]] = fields[i + 1];
            }
            return _own.TryGetValue(english, out string text) ? text : english;
        }

        /// <summary>The translated words of a file; null when it has none.</summary>
        internal Words Open(string name)
        {
            if (!_places.TryGetValue(name, out int at)) return null;
            string text = _read(name.ToLowerInvariant());
            if (string.IsNullOrEmpty(text)) return null;

            var sums = new Dictionary<int, ushort>();
            int line = 0;
            for (int left = Number(ref at); left > 0; left--)
            {
                line += Number(ref at);
                sums[line] = (ushort)(_originals[at] | _originals[at + 1] << 8);
                at += 2;
            }
            return new Words(sums, MesReader.Fields(text), name.StartsWith("dlg/", StringComparison.OrdinalIgnoreCase));
        }

        // Seven bits a byte, the lowest first; the eighth says that more follow.
        private int Number(ref int at)
        {
            int value = 0, shift = 0;
            byte part;
            do
            {
                part = _originals[at++];
                value |= (part & 0x7F) << shift;
                shift += 7;
            }
            while (part >= 0x80);
            return value;
        }

        /// <summary>The lower half of the CRC-32 of the bytes of an original line, which are English and so of the western
        /// page; null for a text with a letter of another one.</summary>
        internal static ushort? Sum(string text)
        {
            uint sum = uint.MaxValue;
            foreach (char letter in text)
            {
                if (!CodePage.Western.TryCode(letter, out byte code)) return null;
                sum ^= code;
                for (int bit = 0; bit < 8; bit++) sum = (sum & 1) != 0 ? sum >> 1 ^ 0xEDB88320 : sum >> 1;
            }
            return (ushort)~sum;
        }

        /// <summary>One file of a translation.</summary>
        internal sealed class Words
        {
            private readonly Dictionary<int, ushort> _sums;
            private readonly Dictionary<int, (string Text, string WomanText)> _lines = new Dictionary<int, (string, string)>();

            internal Words(Dictionary<int, ushort> sums, List<string> fields, bool isDialog)
            {
                _sums = sums;
                int step = isDialog ? 3 : 2;
                for (int i = 0; i + step <= fields.Count; i += step)
                    if (int.TryParse(fields[i], out int number)) _lines[number] = (fields[i + 1], isDialog ? fields[i + 2] : "");
            }

            internal bool TryGet(int number, string original, out string text, out string womanText)
            {
                bool isKnown = _lines.TryGetValue(number, out var line) && _sums.TryGetValue(number, out ushort sum) && sum == Sum(original);
                text = isKnown ? line.Text : null;
                womanText = isKnown ? line.WomanText : null;
                return isKnown;
            }
        }
    }
}
