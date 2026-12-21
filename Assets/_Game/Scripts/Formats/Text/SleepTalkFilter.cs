using System;
using System.Collections.Generic;
using System.Text;

namespace Arcanum.Formats.Text
{
    /// <summary>
    /// What a character says while asleep or unconscious (engine text filter, retail 0x4F6BB0, data
    /// <c>mes/text_filter_sleep.mes</c>): the letters of the text are replaced by a running mumble, except
    /// for the listed strings, which come through. Everything that is not a letter is kept, so the
    /// <c>#</c> of a group order survives — but the order's word does not, and no follower obeys.
    /// <para>Key 0 of the file is the mumble; keys 1, 2, … (sequential) are the strings left alone. The
    /// position in the mumble carries on from one text to the next.</para>
    /// </summary>
    public sealed class SleepTalkFilter
    {
        private const int MaxKept = 16;

        private readonly string _mumble;
        private readonly List<string> _kept = new List<string>();
        private int _cursor;

        public SleepTalkFilter(MesFile mes)
        {
            _mumble = mes?.Get(0) ?? "";
            for (int key = 1; key <= MaxKept; key++)
            {
                string kept = mes?.Get(key);
                if (string.IsNullOrEmpty(kept)) break;
                _kept.Add(kept);
            }
        }

        public string Apply(string text)
        {
            if (string.IsNullOrEmpty(text) || _mumble.Length == 0) return text;
            var sb = new StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                if (!char.IsLetter(text[i]))
                {
                    sb.Append(text[i++]);
                    continue;
                }

                string kept = KeptAt(text, i);
                if (kept != null)
                {
                    sb.Append(text, i, kept.Length);
                    i += kept.Length;
                    continue;
                }

                sb.Append(_mumble[_cursor++ % _mumble.Length]);
                i++;
            }

            return sb.ToString();
        }

        private string KeptAt(string text, int index)
        {
            foreach (string kept in _kept)
                if (string.Compare(text, index, kept, 0, kept.Length, StringComparison.OrdinalIgnoreCase) == 0
                    && index + kept.Length <= text.Length) return kept;
            return null;
        }
    }
}
