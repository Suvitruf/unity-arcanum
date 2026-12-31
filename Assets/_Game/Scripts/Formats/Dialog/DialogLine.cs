namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// One record of an Arcanum <c>.dlg</c>: <c>{num}{text1}{text2}{iq}{test}{goto}{effect}</c>.
    /// The line's role is decided by <c>iq</c> (engine dialog.c: blank/0 = an NPC speech line, non-zero = a
    /// player option). For an NPC line, <c>text1</c> is what's said to a male PC and <c>text2</c> the variant
    /// for a female PC (the NPC addresses you by your gender; blank ⇒ reuse text1). For a player option,
    /// <c>text1</c> is the option text and <c>text2</c> is a gender gate (a number; blank = any).
    /// </summary>
    public readonly struct DialogLine
    {
        public readonly int Num;
        public readonly string Text;   // text1: NPC speech (male-PC variant) OR the player-option text
        public readonly string Text2;  // text2: NPC speech female-PC variant, OR a player-option gender gate
        public readonly int Iq;        // intelligence gate: >0 = minimum, <0 = maximum |iq|, 0 = an NPC line
        public readonly string Test;   // an option's script condition (empty = always available), or the number of an NPC line's recording (SpeechId)
        public readonly int Target;    // line to go to when chosen (0 = end of conversation)
        public readonly string Effect; // script action run when chosen (empty = none)
        /// <summary>The response token this line's display text was generated from (<c>b:</c> barter, …), or
        /// '\0' — set by <see cref="WithText"/> so the UI can still special-case the option after the raw
        /// token text has been replaced by a generated line.</summary>
        public readonly char SourceToken;
        /// <summary>A player option as a woman says it; empty when she says <see cref="Text"/>. The original has none, a
        /// translation into a language that tells the two apart does.</summary>
        public readonly string WomanText;

        public DialogLine(int num, string text, string text2, int iq, string test, int target, string effect,
            char sourceToken = '\0', string womanText = null)
        {
            Num = num;
            Text = text;
            Text2 = text2;
            Iq = iq;
            Test = test;
            Target = target;
            Effect = effect;
            SourceToken = sourceToken;
            WomanText = womanText;
        }

        /// <summary>An NPC speech line (vs a player option) — engine rule: the IQ field is blank/zero.</summary>
        public bool IsNpcSpeech => Iq == 0;

        /// <summary>NPC speech addressed to the PC's gender: text1 for a male PC, text2 for a female PC
        /// (falling back to text1 when the female variant is blank). Ports dialog.c's <c>female_str</c> pick.</summary>
        public string NpcSpeech(bool pcMale)
            => pcMale || string.IsNullOrWhiteSpace(Text2) ? Text : Text2;

        /// <summary>A player option as this player says it.</summary>
        public string OwnWords(bool pcMale) => pcMale || string.IsNullOrWhiteSpace(WomanText) ? Text : WomanText;

        /// <summary>A player option's gender gate — the raw <c>STAT_GENDER</c> value (stat.h:
        /// <c>GENDER_FEMALE = 0, GENDER_MALE = 1</c>), so 0 = female-only, 1 = male-only, -1 = any. Only an
        /// empty field means "any": the engine <c>atoi</c>s anything else (dialog.c:2703), so non-numeric
        /// text reads as 0 = female-only. Only meaningful for option lines.</summary>
        public int OptionGender
            => Iq != 0 && !string.IsNullOrEmpty(Text2) ? DlgReader.Atoi(Text2) : -1;

        /// <summary>Whether the option text is an engine token (<c>b:</c> barter, <c>e:</c> goodbye, …) rather
        /// than spoken text — a single letter + ':' prefix (dialog.c <c>sub_416C10</c>).</summary>
        public bool IsToken => !string.IsNullOrEmpty(Text) && Text.Length >= 2 && char.IsLetter(Text[0]) && Text[1] == ':';

        /// <summary>The token letter (lower-cased), or '\0' for a plain line.</summary>
        public char TokenCode => IsToken ? char.ToLowerInvariant(Text[0]) : '\0';

        /// <summary>A copy of this line with substituted display text (a resolved generated-response token) —
        /// the token letter is remembered in <see cref="SourceToken"/>.</summary>
        public DialogLine WithText(string text) => new DialogLine(Num, text, Text2, Iq, Test, Target, Effect, TokenCode);

        /// <summary>This line in another language.</summary>
        internal DialogLine WithWords(string text, string text2, string womanText)
            => new DialogLine(Num, text, text2, Iq, Test, Target, Effect, SourceToken, womanText);
    }
}
