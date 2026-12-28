using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// Counts the turning of a wheel in whole notches, for what moves in steps — a zoom level, a row of a
    /// list. A mouse on Windows turns by one a notch; a trackpad slides by fractions, frame after frame,
    /// and goes on by itself when the fingers have left it; a mouse on a Mac turns by less than one a notch
    /// when it turns slowly. So a movement gives a step at once and another for every whole notch it goes
    /// on, and after a pause or in the other direction a new movement begins. Plain C#, fed by
    /// <see cref="GameInput"/>.
    /// </summary>
    public sealed class ScrollNotches
    {
        /// <summary>How many rows of a list with the engine's scroll bar a step moves (its default,
        /// <c>scrollbar_ui.c:898</c>, retail 0x581252): the save slots and the levelling schemes.</summary>
        public const int ListRows = 3;

        /// <summary>A movement is over when nothing turned for this long, in seconds.</summary>
        public const float Pause = 0.15f;

        private const float Tremble = 0.05f; // less than this is a finger at rest on the trackpad

        private float _turned; // since the movement began, with its sign
        private int _given;
        private float _last = float.NegativeInfinity;

        /// <summary>The movement is a swipe on a trackpad and no wheel: something in it was not a whole notch. A swipe
        /// turns by a whole one as well now and then (20 points in a frame on a Mac), so one frame does not tell.</summary>
        public bool IsSwipe { get; private set; }

        /// <summary>The steps due for what the wheel turned in this frame, positive away from the player.</summary>
        public int Take(float notches, float time)
        {
            if (notches == 0f) return 0;
            if (time - _last > Pause || notches > 0f != _turned > 0f)
            {
                _turned = 0f;
                _given = 0;
                IsSwipe = false;
            }
            IsSwipe |= notches != Mathf.Round(notches);
            _last = time;
            _turned += notches;
            int due = Mathf.Max(_given, Mathf.CeilToInt(Mathf.Abs(_turned) - Tremble));
            int steps = due - _given;
            _given = due;
            return _turned > 0f ? steps : -steps;
        }
    }
}
