using System;
using System.Collections.Generic;

namespace Arcanum.Runtime.UI
{
    /// <summary>The lines rising over one object (<c>tf.c</c>), in pixels of the original's screen: a box of five
    /// lines, each new line entering at its foot or waiting below for the one before it.</summary>
    public sealed class TextFloaters
    {
        /// <summary>Flare12Font (interface art 229) is 15 pixels high, and two more part the lines.</summary>
        public const int LineHeight = 17;
        public const int Lines = 5;
        public const int BoxHeight = Lines * LineHeight;

        /// <summary>Milliseconds between two moves (0x4D51A9).</summary>
        public const int StepMs = 50;

        public sealed class Line
        {
            /// <summary>Pixels from the top of the box down to the top of the line.</summary>
            public int Offset { get; internal set; }

            public string Text { get; internal set; }
            public object View;

            /// <summary>tf_entry_recalc_opacity (0x4D5AA0): full in the middle line, nothing at both ends.</summary>
            public float Opacity
            {
                get
                {
                    const int half = LineHeight / 2, middle = Lines / 2 * LineHeight;
                    int at = Offset + half;
                    if (at > middle + LineHeight) at = BoxHeight - at;
                    if (at > middle) return 1f;
                    return at > half ? (float)(at - half) / (middle - half) : 0f;
                }
            }
        }

        private readonly List<Line> _lines = new List<Line>();

        public IReadOnlyList<Line> All => _lines;

        /// <summary>tf_add (0x4D5450).</summary>
        public Line Add(string text)
        {
            var line = new Line
            {
                Text = text,
                Offset = 4 * LineHeight
            };
            if (_lines.Count > 0 && _lines[_lines.Count - 1].Offset > 3 * LineHeight)
                line.Offset = _lines[_lines.Count - 1].Offset + LineHeight;
            _lines.Add(line);
            return line;
        }

        /// <summary>tf_ping (0x4D5190): every line goes up by the speed plus one.</summary>
        public void Rise(int speed, Action<Line> gone = null)
        {
            foreach (Line line in _lines) line.Offset -= speed + 1;
            RemoveWhere(line => line.Offset < 0, gone);
        }

        /// <summary>tf_notify_killed (0x4D5620): what has not entered the box yet is never said.</summary>
        public void DropWaiting(Action<Line> gone = null) => RemoveWhere(line => line.Offset >= BoxHeight, gone);

        private void RemoveWhere(Predicate<Line> match, Action<Line> gone)
        {
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                Line line = _lines[i];
                if (!match(line)) continue;
                _lines.RemoveAt(i);
                gone?.Invoke(line);
            }
        }
    }
}
