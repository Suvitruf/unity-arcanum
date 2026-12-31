using System;
using System.Collections.Generic;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// A parsed Arcanum dialog (one <c>.dlg</c>): all lines keyed by number, with the logic to gather the
    /// player options that follow an NPC speech line. The conversation walks it: show an NPC line's text,
    /// list <see cref="OptionsFor"/>, and on a pick jump to that option's <see cref="DialogLine.Target"/>.
    /// </summary>
    public sealed class DialogScript
    {
        private readonly SortedDictionary<int, DialogLine> _lines;
        private readonly bool _allowStatTests;

        public DialogScript(SortedDictionary<int, DialogLine> lines) : this(lines, false) { }

        internal DialogScript(SortedDictionary<int, DialogLine> lines, bool allowStatTests)
        {
            _lines = lines;
            _allowStatTests = allowStatTests;
        }

        /// <summary>The number of the script this dialog belongs to; its recordings are filed under it. 0 for a
        /// dialog that did not come from the game's files, which is never heard.</summary>
        public int Number { get; internal set; }

        /// <summary>Puts other words into the lines.</summary>
        internal void Reword(Func<DialogLine, DialogLine> change)
        {
            foreach (int num in new List<int>(_lines.Keys)) _lines[num] = change(_lines[num]);
        }

        /// <summary>An NPC line as it is said to a man or to a woman, with its recording.</summary>
        public SpeechId SpeechOf(in DialogLine line) => SpeechId.Of(Number, line);

        public bool TryGet(int num, out DialogLine line) => _lines.TryGetValue(num, out line);

        public IReadOnlyCollection<int> LineNumbers => _lines.Keys;

        /// <summary>The engine shows at most 5 responses per NPC line (dialog.c <c>DialogState.options[5]</c>).</summary>
        public const int MaxOptions = 5;

        /// <summary>
        /// The option lines that follow an NPC speech line and pass their gates — the consecutive option
        /// lines after <paramref name="npcLine"/> up to the next NPC speech line (engine <c>sub_414F50</c>),
        /// filtered by the IQ gate (positive = min INT, negative = max INT — the "dumb" branches; a dumb PC
        /// counts as INT 1), the gender gate and the line's script test; at most <see cref="MaxOptions"/>.
        /// Token options (<c>e:</c>, <c>b:</c>, <c>t:</c> …) are returned raw: <see cref="DialogConversation"/>
        /// resolves them, and may drop some afterwards — as in the engine, the cap applies before that.
        /// </summary>
        public List<DialogLine> OptionsFor(int npcLine, int playerIq = 20, IDialogContext ctx = null)
        {
            var options = new List<DialogLine>();
            if (ctx != null && playerIq > LowIntelligence && ctx.PcIsDumb) playerIq = 1;

            bool past = false;
            foreach (KeyValuePair<int, DialogLine> kv in _lines)
            {
                if (!past)
                {
                    if (kv.Key == npcLine) past = true;
                    continue; // skip everything up to and including the NPC line itself
                }

                if (options.Count >= MaxOptions) break; // engine cap: 5 responses per node
                DialogLine l = kv.Value;
                if (l.IsNpcSpeech) break;       // reached the next NPC line → this block of options ends
                // Gender gate: the option's gender field is STAT_GENDER — GENDER_FEMALE = 0, GENDER_MALE = 1
                // (stat.h; dialog.c sub_414F50 shows the option only when it matches the PC's gender).
                if (ctx != null && l.OptionGender != -1 && l.OptionGender != (ctx.PcIsMale ? 1 : 0)) continue;
                if (!IqAllows(l.Iq, playerIq)) continue;
                if (!DialogScriptEvaluator.TestPasses(l.Test, ctx, _allowStatTests)) continue; // script condition gate
                options.Add(l);
            }

            return options;
        }

        private const int LowIntelligence = 4; // LOW_INTELLIGENCE (stat.h)

        private static bool IqAllows(int iq, int playerIq)
            => iq == 0 || (iq > 0 ? playerIq >= iq : playerIq <= -iq);
    }
}
