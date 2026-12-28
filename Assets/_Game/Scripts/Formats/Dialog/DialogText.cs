using System;
using System.Text;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// Expands the inline name codes in dialog text — a port of engine dialog.c <c>sub_416B00</c>. Codes are
    /// delimited by <c>@</c>: <c>@pcname@</c> → the player's name, <c>@npcname@</c> → the speaking NPC's name.
    /// An unknown <c>@code@</c> is dropped (matching the engine); an unterminated <c>@</c> is left literal.
    /// </summary>
    public static class DialogText
    {
        // Keep byte-valued strings for script matching and bitmap glyph indices. Convert only
        // display text, including generated .mes strings, for Unicode renderers.
        private const string WindowsPunctuation = "\u20ac\u0081\u201a\u0192\u201e\u2026\u2020\u2021\u02c6\u2030\u0160\u2039\u0152\u008d\u017d\u008f"
            + "\u0090\u2018\u2019\u201c\u201d\u2022\u2013\u2014\u02dc\u2122\u0161\u203a\u0153\u009d\u017e\u0178";

        public static string ForDisplay(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            char[] chars = null;
            for (int i = 0; i < text.Length; ++i)
            {
                int index = text[i] - 0x80;
                if ((uint)index >= WindowsPunctuation.Length) continue;
                (chars ??= text.ToCharArray())[i] = WindowsPunctuation[index];
            }
            return chars == null ? text : new string(chars);
        }

        public static string Expand(string raw, IDialogContext ctx) => Expand(raw, ctx?.PcName, ctx?.NpcName);

        public static string Expand(string raw, string listener, string speaker)
        {
            if (string.IsNullOrEmpty(raw) || raw.IndexOf('@') < 0) return raw;

            var sb = new StringBuilder(raw.Length);
            int i = 0;
            while (i < raw.Length)
            {
                int at = raw.IndexOf('@', i);
                if (at < 0) { sb.Append(raw, i, raw.Length - i); break; }
                sb.Append(raw, i, at - i);                       // text before the '@'

                int end = raw.IndexOf('@', at + 1);
                if (end < 0) { sb.Append(raw, at, raw.Length - at); break; } // unterminated → leave literal

                string code = raw.Substring(at + 1, end - at - 1);
                if (string.Equals(code, "pcname", StringComparison.OrdinalIgnoreCase)) sb.Append(listener);
                else if (string.Equals(code, "npcname", StringComparison.OrdinalIgnoreCase)) sb.Append(speaker);
                // unknown code → append nothing (the engine strips it)
                i = end + 1;
            }
            return sb.ToString();
        }
    }
}
