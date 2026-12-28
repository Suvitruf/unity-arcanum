using System.Collections.Generic;

namespace Arcanum.Formats.Text
{
    /// <summary>The written-item subtypes (<c>OBJ_F_WRITTEN_SUBTYPE</c> — engine written.h:7).</summary>
    public enum WrittenType
    {
        Book = 0,
        Note = 1,
        Newspaper = 2,
        Telegram = 3,
        Image = 4,      // scripted only: the "start line" IS an interface art number
        Schematic = 5,  // never opens the reading window — it teaches its schematic instead
        Plaque = 6,
    }

    /// <summary>
    /// The written-item text mini-format (engine <c>written_ui.c</c>). A written object's text is the run
    /// of mes entries <c>[start, start + 10)</c> — <c>OBJ_F_WRITTEN_TEXT_END_LINE</c> exists in the field
    /// table but is never read; the cap is a hard <c>TEN</c> (written_ui.c:22) and a missing entry ends
    /// the run early. BOOK / NEWSPAPER / PLAQUE lines carry a prefix "<c>&lt;font&gt;&lt;c|l&gt; </c>"
    /// (interface-art font number, then <c>c</c>/<c>C</c> = centered, then one blank or end of line, if there
    /// is one — <c>written_ui_parse</c>, 0x56C9F0); NOTE and TELEGRAM lines are raw text.
    /// </summary>
    public static class WrittenText
    {
        public const int MaxEntries = 10; // written_ui.c TEN — the per-text mes-entry cap

        /// <summary>Splits a prefixed line into (font art number, centered, body) — written_ui_parse.
        /// A line with no leading digits keeps font 0 / left and returns the text untouched.</summary>
        public static string ParsePrefix(string raw, out int font, out bool centered)
        {
            font = 0;
            centered = false;
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            int i = 0;
            while (i < raw.Length && raw[i] >= '0' && raw[i] <= '9')
                font = font * 10 + (raw[i++] - '0');
            if (i == 0) return raw; // no prefix — NOTE/TELEGRAM raw text
            if (i < raw.Length && (raw[i] == 'c' || raw[i] == 'C')) centered = true;
            if (i < raw.Length) i++; // the justification character
            if (i < raw.Length && (raw[i] == ' ' || (raw[i] >= '\t' && raw[i] <= '\r'))) i++; // isspace: "37cThe Journal" has none
            return raw.Substring(i);
        }

        /// <summary>The consecutive entries <c>[start, start + 10)</c>, stopping at the first miss.</summary>
        public static List<string> Gather(MesFile mes, int start)
        {
            var lines = new List<string>();
            for (int k = start; k < start + MaxEntries; k++)
            {
                string s = mes?.Get(k);
                if (s == null) break;
                lines.Add(s);
            }
            return lines;
        }

        /// <summary>A NOTE's full text: the run joined with newlines (written_ui.c:604).</summary>
        public static string AssembleNote(MesFile mes, int start)
            => string.Join("\n", Gather(mes, start));

        /// <summary>A TELEGRAM's body: the run joined with mes {1012} — " STOP " (written_ui.c:615).</summary>
        public static string AssembleTelegram(MesFile mes, int start)
            => string.Join(mes?.Get(1012) ?? " STOP ", Gather(mes, start));

        /// <summary>The first filler-article key for a newspaper (written_ui.c:846): fillers live at keys
        /// 10…(10 + count − 1); the paper picks <c>start/10 + 10</c>, wrapping to 10 past the last.</summary>
        public static int FirstFillerKey(int start, int fillerCount)
        {
            int key = start / 10 + 10;
            return key >= fillerCount + 10 ? 10 : key;
        }

        /// <summary>A newspaper headline with its font prefix stripped and newlines flattened to spaces
        /// (<c>written_ui_newspaper_headline</c>, written_ui.c:1242) — used by float-headline and logbook.</summary>
        public static string Headline(MesFile mes, int num)
        {
            string raw = mes?.Get(num);
            if (raw == null) return string.Empty;
            return ParsePrefix(raw, out _, out _).Replace('\n', ' ');
        }
    }
}
