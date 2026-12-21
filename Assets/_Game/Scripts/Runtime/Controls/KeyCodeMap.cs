using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// The game names keys with Unity's <see cref="KeyCode"/> (bindings are stored that way); the Input
    /// System names them with <see cref="Key"/>. This is the table between the two, for the keys of a
    /// keyboard. A <see cref="Key"/> is a position on the keyboard, so a binding follows the key, not the
    /// letter printed on it in another layout.
    /// </summary>
    public static class KeyCodeMap
    {
        private static readonly Key[] ByCode = new Key[512];
        private static readonly KeyCode[] ByKey = new KeyCode[256]; // the first code given to a key names it

        static KeyCodeMap()
        {
            for (int i = 0; i < 26; i++) Set(KeyCode.A + i, Key.A + i);
            Set(KeyCode.Alpha0, Key.Digit0);
            for (int i = 1; i <= 9; i++) Set(KeyCode.Alpha0 + i, Key.Digit1 + (i - 1));
            for (int i = 0; i <= 9; i++) Set(KeyCode.Keypad0 + i, Key.Numpad0 + i);
            for (int i = 0; i < 12; i++) Set(KeyCode.F1 + i, Key.F1 + i);
            for (int i = 0; i < 3; i++) Set(KeyCode.F13 + i, Key.F13 + i);

            Set(KeyCode.Backspace, Key.Backspace);
            Set(KeyCode.Tab, Key.Tab);
            Set(KeyCode.Return, Key.Enter);
            Set(KeyCode.Pause, Key.Pause);
            Set(KeyCode.Escape, Key.Escape);
            Set(KeyCode.Space, Key.Space);
            Set(KeyCode.Quote, Key.Quote);
            Set(KeyCode.Comma, Key.Comma);
            Set(KeyCode.Minus, Key.Minus);
            Set(KeyCode.Period, Key.Period);
            Set(KeyCode.Slash, Key.Slash);
            Set(KeyCode.Semicolon, Key.Semicolon);
            Set(KeyCode.Equals, Key.Equals);
            Set(KeyCode.LeftBracket, Key.LeftBracket);
            Set(KeyCode.Backslash, Key.Backslash);
            Set(KeyCode.RightBracket, Key.RightBracket);
            Set(KeyCode.BackQuote, Key.Backquote);
            Set(KeyCode.Delete, Key.Delete);
            Set(KeyCode.KeypadPeriod, Key.NumpadPeriod);
            Set(KeyCode.KeypadDivide, Key.NumpadDivide);
            Set(KeyCode.KeypadMultiply, Key.NumpadMultiply);
            Set(KeyCode.KeypadMinus, Key.NumpadMinus);
            Set(KeyCode.KeypadPlus, Key.NumpadPlus);
            Set(KeyCode.KeypadEnter, Key.NumpadEnter);
            Set(KeyCode.KeypadEquals, Key.NumpadEquals);
            Set(KeyCode.UpArrow, Key.UpArrow);
            Set(KeyCode.DownArrow, Key.DownArrow);
            Set(KeyCode.RightArrow, Key.RightArrow);
            Set(KeyCode.LeftArrow, Key.LeftArrow);
            Set(KeyCode.Insert, Key.Insert);
            Set(KeyCode.Home, Key.Home);
            Set(KeyCode.End, Key.End);
            Set(KeyCode.PageUp, Key.PageUp);
            Set(KeyCode.PageDown, Key.PageDown);
            Set(KeyCode.Numlock, Key.NumLock);
            Set(KeyCode.CapsLock, Key.CapsLock);
            Set(KeyCode.ScrollLock, Key.ScrollLock);
            Set(KeyCode.RightShift, Key.RightShift);
            Set(KeyCode.LeftShift, Key.LeftShift);
            Set(KeyCode.RightControl, Key.RightCtrl);
            Set(KeyCode.LeftControl, Key.LeftCtrl);
            Set(KeyCode.RightAlt, Key.RightAlt);
            Set(KeyCode.LeftAlt, Key.LeftAlt);
            Set(KeyCode.AltGr, Key.RightAlt);
            // One key, two names: it is called by the one its platform prints on it.
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            Set(KeyCode.LeftCommand, Key.LeftMeta);
            Set(KeyCode.RightCommand, Key.RightMeta);
            Set(KeyCode.LeftWindows, Key.LeftMeta);
            Set(KeyCode.RightWindows, Key.RightMeta);
#else
            Set(KeyCode.LeftWindows, Key.LeftMeta);
            Set(KeyCode.RightWindows, Key.RightMeta);
            Set(KeyCode.LeftCommand, Key.LeftMeta);
            Set(KeyCode.RightCommand, Key.RightMeta);
#endif
            Set(KeyCode.Print, Key.PrintScreen);
            Set(KeyCode.Menu, Key.ContextMenu);
        }

        /// <summary>Whether the key code names a key of the keyboard this table knows.</summary>
        public static bool IsMapped(KeyCode code) => TryGetKey(code, out _);

        public static bool TryGetKey(KeyCode code, out Key key)
        {
            int index = (int)code;
            key = index >= 0 && index < ByCode.Length ? ByCode[index] : Key.None;
            return key != Key.None;
        }

        /// <summary>The game's name for a key; false for a key it has none for.</summary>
        public static bool TryGetCode(Key key, out KeyCode code)
        {
            int index = (int)key;
            code = index >= 0 && index < ByKey.Length ? ByKey[index] : KeyCode.None;
            return code != KeyCode.None;
        }

        private static void Set(KeyCode code, Key key)
        {
            ByCode[(int)code] = key;
            if (ByKey[(int)key] == KeyCode.None) ByKey[(int)key] = code;
        }
    }
}
