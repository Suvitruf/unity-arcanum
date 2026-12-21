using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// Turns the fingers on a touch screen into the pointer and its buttons (documentation_unity/controls.md). Fed once a
    /// frame with how many fingers are down and where the first two are; plain C#, so tests feed it by
    /// hand.
    /// <para>A touch that begins on the interface is a held primary button, from the moment it lands to
    /// the moment it lifts — windows drag and scroll with it. A touch that begins on the world commits
    /// to nothing until it is known what it is: lifted in place it is a <b>tap</b>, a click of the
    /// primary button made as the finger leaves; resting in place it becomes a click of the secondary
    /// button (<see cref="TouchSecondary.LongPress"/>); joined by a second finger and lifted, a click of
    /// the secondary button between the two (<see cref="TouchSecondary.TwoFingerTap"/>). A finger that
    /// slides away is no click at all. A click is the button down in one frame and up in the next.</para>
    /// </summary>
    public sealed class TouchGestures
    {
        /// <summary>How long a finger rests in place before its touch is the secondary button.</summary>
        public const double HoldSeconds = 0.3;

        private enum State
        {
            Idle,
            Interface,  // began on the interface: a held primary button
            Waiting,    // began on the world: not known yet what it is
            TwoFingers, // a second finger joined: a tap of two, unless they slide
            Spent,      // said what it had to say, or nothing; over when every finger is up
        }

        private State _state;
        private Vector2 _origin, _secondOrigin, _point;
        private double _began;
        private PointerButton _clicked;
        private bool _isClickHeld;

        /// <summary>The stand-in for the secondary button the player chose.</summary>
        public TouchSecondary Secondary { get; set; }

        /// <summary>How far, in pixels, a finger may wander and still be in place.</summary>
        public float Slop { get; set; } = 16f;

        /// <summary>No finger is down: the next one begins a touch, and where it lands matters
        /// (the <c>onInterface</c> of <see cref="Update"/>).</summary>
        public bool IsIdle => _state == State.Idle;

        /// <param name="fingers">How many fingers are down.</param>
        /// <param name="first">Where the first of them is; where it was, when none is down.</param>
        /// <param name="second">Where the second is, when two are down.</param>
        /// <param name="onInterface">The first finger is on the interface. Read only as a touch begins.</param>
        /// <param name="time">A clock in seconds that the game cannot stop.</param>
        public void Update(int fingers, Vector2 first, Vector2 second, bool onInterface, double time, InputFrame frame)
        {
            // The click made in the frame before lets go.
            if (_isClickHeld)
            {
                _isClickHeld = false;
                frame.SetPointer(_point, false);
                frame.SetButton(_clicked, false, false, true);
            }

            switch (_state)
            {
                case State.Idle:
                    if (fingers == 0) return;
                    _origin = _point = first;
                    _began = time;
                    frame.MarkActive();
                    if (onInterface)
                    {
                        _state = State.Interface;
                        frame.SetPointer(first, false);
                        frame.SetButton(PointerButton.Primary, true, true, false);
                        return;
                    }
                    _state = State.Waiting;
                    if (fingers > 1) Join(first, second);
                    else frame.SetPointer(first, false);
                    return;

                case State.Interface:
                    if (fingers == 0)
                    {
                        _state = State.Idle;
                        frame.SetPointer(_point, false);
                        frame.SetButton(PointerButton.Primary, false, false, true);
                        return;
                    }
                    frame.SetPointer(first, first != _point);
                    frame.SetButton(PointerButton.Primary, false, true, false);
                    _point = first;
                    return;

                case State.Waiting:
                    if (fingers == 0)
                    {
                        _state = State.Idle;
                        Click(PointerButton.Primary, _point, frame);
                        return;
                    }
                    if (fingers > 1)
                    {
                        Join(first, second);
                        return;
                    }
                    if (IsAway(first, _origin))
                    {
                        _state = State.Spent;
                        return;
                    }
                    frame.SetPointer(first, first != _point);
                    _point = first;
                    if (Secondary != TouchSecondary.LongPress || time - _began < HoldSeconds) return;
                    _state = State.Spent;
                    Click(PointerButton.Secondary, first, frame);
                    return;

                case State.TwoFingers:
                    if (fingers == 0)
                    {
                        _state = State.Idle;
                        Click(PointerButton.Secondary, _point, frame);
                        return;
                    }
                    if (fingers < 2) return; // one is up already, the other follows
                    if (IsAway(first, _origin) || IsAway(second, _secondOrigin)) _state = State.Spent;
                    else _point = (first + second) * 0.5f;
                    return;

                case State.Spent:
                    if (fingers == 0) _state = State.Idle;
                    return;
            }
        }

        // A second finger landed beside the first.
        private void Join(Vector2 first, Vector2 second)
        {
            if (Secondary != TouchSecondary.TwoFingerTap)
            {
                _state = State.Spent;
                return;
            }
            _state = State.TwoFingers;
            _origin = first;
            _secondOrigin = second;
            _point = (first + second) * 0.5f;
        }

        private void Click(PointerButton button, Vector2 at, InputFrame frame)
        {
            _clicked = button;
            _isClickHeld = true;
            _point = at;
            frame.SetPointer(at, false);
            frame.SetButton(button, true, true, false);
            frame.MarkActive();
        }

        private bool IsAway(Vector2 point, Vector2 origin) => (point - origin).sqrMagnitude > Slop * Slop;
    }
}
