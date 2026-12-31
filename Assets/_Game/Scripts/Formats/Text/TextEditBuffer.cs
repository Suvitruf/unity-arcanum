namespace Arcanum.Formats.Text
{
    /// <summary>The editing keys of <see cref="TextEditBuffer"/>.</summary>
    public enum TextEditKey
    {
        Home,
        Left,
        Right,
        PageLeft,  // the Up arrow
        PageRight, // the Down arrow
        Insert,
        Delete,
        Backspace,
    }

    /// <summary>
    /// The engine's one-line text field (<c>textedit_ui.c</c>, <c>textedit_ui_process_message</c>
    /// 0x566F00): a buffer of <c>size</c> bytes — so <c>size − 1</c> characters — a cursor, insert and
    /// overwrite modes, and a backup of the text the editing started from.
    /// </summary>
    public sealed class TextEditBuffer
    {
        private const int PageStep = 40;

        private readonly int _size;
        private readonly System.Text.StringBuilder _text = new System.Text.StringBuilder();
        private string _backup = "";

        public TextEditBuffer(int size) => _size = size;

        public string Text => _text.ToString();

        public int Position { get; private set; }

        public bool IsOverwriting { get; private set; }

        /// <summary><c>textedit_ui_focus</c> (0x566E50): the cursor goes to the end, insert mode, and the
        /// text is remembered for <see cref="Restore"/>.</summary>
        public void Focus(string text)
        {
            _text.Clear();
            _text.Append(text ?? "");
            if (_text.Length > _size - 1) _text.Length = _size - 1;
            Position = _text.Length;
            IsOverwriting = false;
            _backup = _text.ToString();
        }

        /// <summary>Types one character; false when it is refused — a control character, half of a pair, or no
        /// room left. The engine takes the single bytes of its code page; here it is any letter, so that a
        /// player can write in the language the game speaks.</summary>
        public bool Type(char ch)
        {
            if (ch < ' ' || char.IsSurrogate(ch) || Position >= _size - 1) return false;
            if (IsOverwriting && Position < _text.Length)
            {
                _text[Position] = ch;
            }
            else
            {
                if (_text.Length >= _size - 1) return false;
                _text.Insert(Position, ch);
            }
            Position++;
            return true;
        }

        public void Press(TextEditKey key)
        {
            switch (key)
            {
                case TextEditKey.Home:
                    Position = 0;
                    break;
                case TextEditKey.Left:
                    if (Position > 0) Position--;
                    break;
                case TextEditKey.Right:
                    if (Position < _text.Length) Position++;
                    break;
                case TextEditKey.PageLeft:
                    if (Position - PageStep >= 0) Position -= PageStep;
                    break;
                case TextEditKey.PageRight:
                    if (Position + PageStep < _text.Length) Position += PageStep;
                    break;
                case TextEditKey.Insert:
                    IsOverwriting = !IsOverwriting;
                    break;
                case TextEditKey.Delete:
                    if (Position < _text.Length) _text.Remove(Position, 1);
                    break;
                case TextEditKey.Backspace:
                    if (Position > 0) _text.Remove(--Position, 1);
                    break;
            }
        }

        /// <summary><c>textedit_ui_clear</c> (0x5672A0).</summary>
        public void Clear()
        {
            _text.Clear();
            Position = 0;
        }

        /// <summary><c>textedit_ui_restore</c> (0x5672D0): the text the editing started from. The cursor
        /// is not moved by the engine; it is kept inside the text here.</summary>
        public void Restore()
        {
            _text.Clear();
            _text.Append(_backup);
            if (Position > _text.Length) Position = _text.Length;
        }
    }
}
