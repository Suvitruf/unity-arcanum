using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// Parses an Arcanum <c>.dlg</c> (Latin-1 text) into a <see cref="DialogScript"/>. A record is seven
    /// brace fields, <c>{num}{text}{female text / gender}{iq}{test}{response}{effect}</c>.
    /// <para>
    /// Ports the engine's stream parser (dialog.c <c>dialog_parse_entry</c> 0x417860 /
    /// <c>dialog_parse_field</c> 0x417C20): the file is a stream of brace fields, not lines — a field may
    /// span lines, records need not start a line, text between fields is ignored and <c>//</c> starts a
    /// comment that runs to the end of the line. Loading stops at the first malformed record, as the
    /// engine's does: end of file inside a record, a non-blank IQ that is not a non-zero number, or a
    /// response value starting with <c>#</c>.
    /// </para>
    /// </summary>
    public static class DlgReader
    {
        private const int MaxFieldLength = 999; // dialog_parse_field's 1000-byte buffer

        public static DialogScript Read(byte[] bytes) => new DialogScript(ReadLines(bytes, null));

        internal static SortedDictionary<int, DialogLine> ReadLines(byte[] bytes, BinaryWriter rules)
        {
            string text = Latin1(bytes);
            var lines = new SortedDictionary<int, DialogLine>();
            int pos = 0;

            while (TryReadField(text, ref pos, out string numStr))
            {
                if (!TryReadField(text, ref pos, out string str)
                    || !TryReadField(text, ref pos, out string genderStr)
                    || !TryReadField(text, ref pos, out string iqStr))
                    break;

                int iq = Atoi(iqStr);
                if (iq == 0 && iqStr.Length != 0) break; // must be blank (NPC line) or non-zero (PC option)

                if (!TryReadField(text, ref pos, out string test)
                    || !TryReadField(text, ref pos, out string responseStr))
                    break;
                if (responseStr.Length != 0 && responseStr[0] == '#') break;

                if (!TryReadField(text, ref pos, out string effect)) break;

                int num = Atoi(numStr);
                var line = new DialogLine(num, str, genderStr, iq, test, Atoi(responseStr), effect);
                lines[num] = line;

                // Length-prefixed fields retain record boundaries and the raw destination (even a
                // misplaced action reads as zero). Speech is translatable. Service tokens and the
                // third field of player replies carry instructions and must match exactly.
                if (rules != null)
                {
                    rules.Write(numStr);
                    rules.Write(line.IsToken ? str : "");
                    rules.Write(line.IsNpcSpeech ? "" : genderStr);
                    rules.Write(iqStr);
                    rules.Write(test);
                    rules.Write(responseStr);
                    rules.Write(effect);
                }
            }

            return lines;
        }

        // Skips to the next '{' (ignoring stray text and // comments) and returns the text up to the
        // matching '}'. False at end of file.
        private static bool TryReadField(string text, ref int pos, out string field)
        {
            field = null;
            char prev = '\0';
            while (true)
            {
                if (pos >= text.Length) return false;
                char ch = text[pos++];
                if (ch == '{') break;
                if (ch == '\n' || ch == '}') continue; // neither updates the comment detector
                if (ch == '/' && prev == '/')
                {
                    do
                    {
                        if (pos >= text.Length) return false;
                        ch = text[pos++];
                    }
                    while (ch != '\n');
                    prev = '\0';
                }
                else prev = ch;
            }

            int end = text.IndexOf('}', pos);
            if (end < 0) return false;
            int length = end - pos;
            field = text.Substring(pos, length > MaxFieldLength ? MaxFieldLength : length);
            pos = end + 1;
            return true;
        }

        /// <summary>C <c>atoi</c>: optional leading whitespace and sign, then digits; anything else ends the
        /// number (no digits ⇒ 0). The engine reads every numeric dialog field this way.</summary>
        internal static int Atoi(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int i = 0;
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            bool negative = false;
            if (i < s.Length && (s[i] == '-' || s[i] == '+'))
            {
                negative = s[i] == '-';
                i++;
            }

            long value = 0;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9')
            {
                value = value * 10 + (s[i] - '0');
                if (value > int.MaxValue) break;
                i++;
            }

            if (value > int.MaxValue) return negative ? int.MinValue : int.MaxValue;
            return negative ? -(int)value : (int)value;
        }

        // Byte-for-byte Latin-1: every byte maps to the same code point. The engine opens the file in text
        // mode, so CRLF reads as a single '\n'.
        private static string Latin1(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length);
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] == '\r' && i + 1 < bytes.Length && bytes[i + 1] == '\n') continue;
                sb.Append((char)bytes[i]);
            }

            return sb.ToString();
        }
    }
}
