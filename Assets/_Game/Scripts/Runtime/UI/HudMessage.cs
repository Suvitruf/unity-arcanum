using System;

namespace Arcanum.Runtime.UI
{
    /// <summary>The kinds of message the interface's message window knows (engine
    /// <c>UI_MSG_TYPE_*</c>, game/ui.h). The kind picks the icon, the layout and the sound, and decides
    /// whether the message is kept: <see cref="Feedback"/> … <see cref="Stat"/> are hints that are
    /// drawn and forgotten, every other kind goes into the history.</summary>
    public enum UiMessageKind
    {
        Level, Poison, Curse, Bless, Exclamation, Question, Feedback, Skill, Spell, College, Tech, Degree, Stat,
        Schematic,
    }

    /// <summary>Where the wrapped text of a message goes (the engine's rects of the bottom bar,
    /// intgame.c:624-654, here as screen rows): the whole window, under the header, or under the header
    /// and one more line.</summary>
    public enum HudMessageBody { Whole, UnderHeader, UnderSecondLine }

    /// <summary>The inks of the large line: Morph15 in white, blue, orange (intgame.c:985-998).</summary>
    public enum HudTint { White, Blue, Orange }

    /// <summary>One message for the message window, already put into words: the engine keeps the kind,
    /// a string and two numbers and looks the names up as it draws (<c>intgame_message_draw</c>,
    /// 0x5529C0); here the sender does the looking up, since the tables are the world's.</summary>
    public sealed class HudMessage
    {
        public UiMessageKind Kind;

        /// <summary>The engine's <c>str</c>: what two exclamations are compared by, and what the
        /// history cuts to 199 characters.</summary>
        public string Text = "";

        /// <summary>Interface art of the picture at the left; 0 = the kind's own
        /// (<see cref="IconOf"/>).</summary>
        public int IconArt;

        public string Header;       // the large line (Morph15, white)
        public HudTint HeaderTint;
        public string HeaderRight;  // small, at the right end of the header's row
        public bool IsHeaderRightRed;
        public string Second;       // the row under the header, left
        public string SecondRight;  // … and right
        public bool IsSecondRed;
        public string Third;        // one more row (the level message's character points)
        public string ThirdRight;   // … and right (an item's charges)
        public string Fourth;       // the last row, red: an item's weight
        public string FourthRight;  // … and its condition
        public string Body;         // the wrapped text
        public HudMessageBody BodyPlace = HudMessageBody.UnderHeader;

        // intgame_message_icons (0x5C708C); the kinds from Skill on draw the feedback picture or one of
        // their own.
        private static readonly int[] Icons = { 438, 439, 440, 441, 442, 443, 444 };

        public static int IconOf(UiMessageKind kind) => (int)kind < Icons.Length ? Icons[(int)kind] : 444;

        /// <summary>An exclamation, a question, a hint or a stat line: a first line ending in a line
        /// break is the header and the rest the text; without one the text takes the whole window
        /// (intgame.c:5643-5665, :5835-5858).</summary>
        public static HudMessage Plain(UiMessageKind kind, string text)
        {
            var message = new HudMessage { Kind = kind, Text = text ?? "" };
            message.SplitText();
            return message;
        }

        /// <summary>A header with a text under it — a discipline, a college, a blessing, a learned
        /// schematic.</summary>
        public static HudMessage Titled(UiMessageKind kind, string header, string body, int iconArt = 0)
            => new HudMessage { Kind = kind, Text = body ?? "", Header = header, Body = body, IconArt = iconArt };

        /// <summary>What the message says, row by row, without the empty ones.</summary>
        public string[] Rows()
            => Array.FindAll(new[] { Header, HeaderRight, Second, SecondRight, Third, ThirdRight, Fourth, FourthRight, Body },
                row => !string.IsNullOrEmpty(row));

        /// <summary>Cuts the text as the history does (<c>strncpy</c> into 200 bytes, intgame.c:5466)
        /// and lays it out again.</summary>
        internal void CutText(int maxLength)
        {
            if (Text == null || Text.Length <= maxLength) return;
            bool isPlain = Kind == UiMessageKind.Exclamation || Kind == UiMessageKind.Question
                || Kind == UiMessageKind.Feedback || Kind == UiMessageKind.Stat;
            // Only the row that IS the engine's str is cut; a row the engine looks up as it draws (a
            // blessing's description) is not.
            bool isBody = Body == Text, isHeader = Header == Text;
            Text = Text.Substring(0, maxLength);
            if (isPlain) SplitText();
            else if (isBody) Body = Text;
            else if (isHeader) Header = Text;
        }

        private void SplitText()
        {
            int breakAt = Text.IndexOf('\n');
            if (breakAt >= 0)
            {
                Header = Text.Substring(0, breakAt);
                Body = Text.Substring(breakAt + 1);
                BodyPlace = HudMessageBody.UnderHeader;
            }
            else
            {
                Header = null;
                Body = Text;
                BodyPlace = HudMessageBody.Whole;
            }
        }
    }

    /// <summary>
    /// The message window's memory (engine <c>sub_552770</c> 0x552770 and the two scroll routines,
    /// intgame.c:5426-5501): a ring of the last ten kept messages, and the rule that a hint is not
    /// drawn for three seconds after a kept one. Pure — the HUD draws what this hands back.
    /// </summary>
    public sealed class HudMessageLog
    {
        public const int Capacity = 10;          // MAX_MESSAGE_HISTORY_ITEMS
        public const int MaxTextLength = 199;    // MAX_MESSAGE_HISTORY_STRING_SIZE − 1
        public const float HintHoldSeconds = 3f; // tig_timer_elapsed(…) > 3000

        private readonly HudMessage[] _ring = new HudMessage[Capacity];
        private int _size, _end, _current;
        private float _keptAt = float.NegativeInfinity;

        public int Count => _size;

        /// <summary>The kept message the window is on, or null when nothing was kept yet.</summary>
        public HudMessage Current => _size > 0 ? _ring[_current] : null;

        /// <summary>Kinds 6…12 are drawn and forgotten (0x552770: <c>type &gt;= 6 &amp;&amp; type &lt;= 12</c>).</summary>
        public static bool IsHint(UiMessageKind kind) => kind >= UiMessageKind.Feedback && kind <= UiMessageKind.Stat;

        /// <summary>A hint may be drawn now: more than three seconds have passed since the last kept
        /// message.</summary>
        public bool AllowsHint(float now) => now - _keptAt > HintHoldSeconds;

        /// <summary>Takes a kept message in and returns the entry to draw. An exclamation or a question
        /// that says what the newest entry says is not stored twice — the window goes back to that
        /// entry (and sounds again).</summary>
        public HudMessage Keep(HudMessage message, float now)
        {
            if (message == null) throw new ArgumentNullException(nameof(message));
            _keptAt = now;
            int previous = _end;
            _end = _size < Capacity ? _size : (_end + 1) % Capacity;
            bool isRepeatable = message.Kind == UiMessageKind.Exclamation || message.Kind == UiMessageKind.Question;
            if (_size != 0 && isRepeatable
                && string.Equals(message.Text, _ring[previous].Text, StringComparison.OrdinalIgnoreCase))
            {
                _end = previous;
                _current = previous;
                return _ring[_current];
            }

            if (_size < Capacity) _size++;
            message.CutText(MaxTextLength);
            _ring[_end] = message;
            _current = _end;
            return message;
        }

        /// <summary>One entry back, as far as the oldest one kept.</summary>
        public HudMessage ScrollUp()
        {
            int index = (_current + Capacity - 1) % Capacity;
            if (index != _end && (_end - index + Capacity) % Capacity < _size) _current = index;
            return Current;
        }

        /// <summary>One entry forward, as far as the newest.</summary>
        public HudMessage ScrollDown()
        {
            if (_current != _end) _current = (_current + 1) % Capacity;
            return Current;
        }

        /// <summary>A new game or a loaded one starts with an empty window.</summary>
        public void Clear()
        {
            Array.Clear(_ring, 0, Capacity);
            _size = _end = _current = 0;
            _keptAt = float.NegativeInfinity;
        }
    }
}
