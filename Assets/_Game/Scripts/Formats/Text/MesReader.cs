using System.Collections.Generic;

namespace Arcanum.Formats.Text
{
    /// <summary>
    /// Parses Arcanum <c>.mes</c> files. The grammar is a flat sequence of
    /// brace-delimited fields; everything outside braces (whitespace, <c>//</c>
    /// comments) is ignored. Fields pair up as <c>{key}{value}</c>, where the key
    /// is an integer. Mirrors <c>parse_field</c>/<c>parse_entry</c> in
    /// alexbatalov/arcanum-ce <c>mes.c</c>. There are <b>no</b> escapes, format tokens or line continuations in
    /// the format — a value is the literal text between its braces (embedded newlines included). The engine opens the
    /// file as text (<c>mes.c:462</c>), so the end of a line is one character, whatever the file holds.
    ///
    /// <para>Key handling: a pair whose key isn't a (trimmed) integer is <b>skipped</b>. The engine instead
    /// <c>atoi</c>s the key (so non-numeric → key 0) and keeps it with a warning (<c>mes.c:526</c>); we don't
    /// inject a spurious key-0 entry. Shipped files always use clean integer keys, so the two agree on real data.</para>
    /// </summary>
    public static class MesReader
    {
        public static MesFile Read(byte[] bytes) => Read(CodePage.Western.Decode(bytes));

        /// <summary>Reads a text whose bytes have become letters already (<c>DatVirtualFileSystem.ReadText</c>).</summary>
        public static MesFile Read(string text)
        {
            List<string> fields = Fields(text);

            var entries = new List<KeyValuePair<int, string>>(fields.Count / 2);
            for (int i = 0; i + 1 < fields.Count; i += 2)
            {
                if (int.TryParse(fields[i].Trim(), out int key))
                    entries.Add(new KeyValuePair<int, string>(key, fields[i + 1]));
            }

            return new MesFile(entries);
        }

        /// <summary>What stands between the braces, one after the other.</summary>
        internal static List<string> Fields(string text)
        {
            text = text.Replace("\r\n", "\n");
            var fields = new List<string>();
            int i = 0, n = text.Length;
            while (true)
            {
                while (i < n && text[i] != '{') i++;
                if (i >= n) break;
                i++; // consume '{'

                int start = i;
                while (i < n && text[i] != '}') i++;
                if (i >= n) break; // unterminated final field — discard

                fields.Add(text.Substring(start, i - start));
                i++; // consume '}'
            }

            return fields;
        }
    }
}
