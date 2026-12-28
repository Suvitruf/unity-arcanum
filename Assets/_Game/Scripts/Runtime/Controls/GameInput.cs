using System;
using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// The one place the game reads its devices from (documentation_unity/controls.md).
    /// Game code asks this manager where the pointer is, which of its buttons went down, how far the
    /// wheel turned and which keys are held; the manager asks its <see cref="IInputSource"/>s — a mouse
    /// with a keyboard (<see cref="MouseKeyboardSource"/>), a touch screen (<see cref="TouchSource"/>), a
    /// controller (<see cref="GamepadSource"/>) — once per frame and merges what they did. Nothing outside this folder reads a
    /// device directly.
    /// <para>The frame is collected lazily, on the first question of a frame, so every reader of that
    /// frame gets the same answers whatever order the scripts update in. The pointer belongs to the
    /// source that used it last. <see cref="InputMap"/> sits on top: it turns keys into
    /// <see cref="GameAction"/>s and decides which modal layer may hear them.</para>
    /// <para>Plain C#: tests build one with fake sources and their own clocks, the game gets its own from
    /// <see cref="GameApplication"/>.</para>
    /// </summary>
    public sealed class GameInput
    {
        // A held editing key repeats the way the operating system repeats a typed character.
        private const float RepeatDelay = 0.5f, RepeatInterval = 1f / 30f;

        private readonly Func<int> _frameClock;
        private readonly Func<float> _timeClock;
        private readonly List<IInputSource> _sources = new List<IInputSource>();
        private readonly List<InputFrame> _collected = new List<InputFrame>();
        private readonly InputFrame _frame = new InputFrame();
        private readonly Dictionary<KeyCode, Repeat> _repeats = new Dictionary<KeyCode, Repeat>();
        private readonly ScrollNotches _notches = new ScrollNotches();
        private IInputSource _pointerOwner;
        private Vector2 _lastPointer;
        private int _frameId = int.MinValue;
        private string _text = "";
        private int _scrollSteps;

        public GameInput(Func<int> frameClock, Func<float> timeClock, params IInputSource[] sources)
        {
            _frameClock = frameClock;
            _timeClock = timeClock;
            foreach (IInputSource source in sources) AddSource(source);
        }

        // ── sources ────────────────────────────────────────────────────────────────────────────────────

        public void AddSource(IInputSource source)
        {
            if (source == null || _sources.Contains(source)) return;
            _sources.Add(source);
            _collected.Add(new InputFrame());
        }

        public void RemoveSource(IInputSource source)
        {
            int index = _sources.IndexOf(source);
            if (index < 0) return;
            _sources.RemoveAt(index);
            _collected.RemoveAt(index);
            if (_pointerOwner == source) _pointerOwner = null;
            Merge();
        }

        /// <summary>The device family that did something last.</summary>
        public InputDeviceKind ActiveDevice { get; private set; }

        /// <summary>The device family the pointer and its buttons belong to this frame: a click means
        /// one thing from a mouse and may mean another from a finger (<see cref="TouchSecondary"/>).</summary>
        public InputDeviceKind PointerDevice
        {
            get
            {
                Sync();
                return _pointerOwner != null ? _pointerOwner.Kind : InputDeviceKind.None;
            }
        }

        // ── the pointer ────────────────────────────────────────────────────────────────────────────────

        /// <summary>A pointer exists and <see cref="PointerPosition"/> means something.</summary>
        public bool PointerPresent
        {
            get
            {
                Sync();
                return _frame.PointerPresent;
            }
        }

        /// <summary>Where the pointer is, in screen pixels from the bottom-left corner — where it was
        /// last, while there is none (<see cref="PointerPresent"/>).</summary>
        public Vector2 PointerPosition
        {
            get
            {
                Sync();
                return _lastPointer;
            }
        }

        /// <summary>The button went down this frame.</summary>
        public bool Down(PointerButton button)
        {
            Sync();
            return _frame.Down(button);
        }

        public bool Held(PointerButton button)
        {
            Sync();
            return _frame.Held(button);
        }

        /// <summary>The button came up this frame.</summary>
        public bool Up(PointerButton button)
        {
            Sync();
            return _frame.Up(button);
        }

        /// <summary>Wheel notches this frame; positive is away from the player (zoom in, scroll up). A
        /// trackpad turns by fractions of one: what moves in steps asks <see cref="ScrollSteps"/>.</summary>
        public float Scroll
        {
            get
            {
                Sync();
                return _frame.Scroll;
            }
        }

        /// <summary>The wheel in whole steps (<see cref="ScrollNotches"/>), for a zoom level or a row of a
        /// list: a notch of a mouse is one, and so is about a notch's worth of a swipe on a trackpad.</summary>
        public int ScrollSteps
        {
            get
            {
                Sync();
                return _scrollSteps;
            }
        }

        /// <summary>The steps come from a swipe on a trackpad, not from a wheel (<see cref="ScrollNotches.IsSwipe"/>).</summary>
        public bool IsSwipe
        {
            get
            {
                Sync();
                return _notches.IsSwipe;
            }
        }

        /// <summary>The view-panning direction held this frame, each axis in [-1, 1], y up: the arrow
        /// keys and W A S D on a keyboard.</summary>
        public Vector2 Pan
        {
            get
            {
                Sync();
                return _frame.Pan;
            }
        }

        // ── keys ───────────────────────────────────────────────────────────────────────────────────────

        // Keep the trigger separate from Alt. Synthesizing a key would also change combat targeting.
        public bool GroundItemLabelsHeld
        {
            get
            {
                Sync();
                return _frame.LeftTriggerHeld || KeyHeld(KeyCode.LeftAlt) || KeyHeld(KeyCode.RightAlt);
            }
        }

        public bool KeyDown(KeyCode key)
        {
            Sync();
            foreach (IInputSource source in _sources)
                if (source.KeyDown(key)) return true;
            return false;
        }

        // intgame.c:3521, 0x54F2CA. The cursor polls live and a new attack copies the result.
        public Combat.HitLocation CalledShot => KeyHeld(KeyCode.Comma) ? Combat.HitLocation.Head
            : KeyHeld(KeyCode.Period) ? Combat.HitLocation.Arm
            : KeyHeld(KeyCode.Slash) ? Combat.HitLocation.Leg : Combat.HitLocation.Torso;

        public bool KeyHeld(KeyCode key)
        {
            Sync();
            foreach (IInputSource source in _sources)
                if (source.KeyHeld(key)) return true;
            return false;
        }

        public bool KeyUp(KeyCode key)
        {
            Sync();
            foreach (IInputSource source in _sources)
                if (source.KeyUp(key)) return true;
            return false;
        }

        /// <summary>The key went down this frame, or has been held long enough to repeat — what a text
        /// field wants from Backspace.</summary>
        public bool KeyDownOrRepeat(KeyCode key)
        {
            Sync();
            if (_repeats.TryGetValue(key, out Repeat repeat) && repeat.Frame == _frameId) return repeat.Fired;
            float now = _timeClock();
            bool fired;
            if (KeyDown(key))
            {
                fired = true;
                repeat.Next = now + RepeatDelay;
            }
            else
            {
                fired = KeyHeld(key) && repeat.Next > 0f && now >= repeat.Next;
                if (fired) repeat.Next = now + RepeatInterval;
                else if (!KeyHeld(key)) repeat.Next = 0f;
            }
            repeat.Frame = _frameId;
            repeat.Fired = fired;
            _repeats[key] = repeat;
            return fired;
        }

        /// <summary>A key that went down this frame, if any did (the Controls page waits for one).
        /// <see cref="KeyCode.None"/> with a true result is a key the game has no name for.</summary>
        public bool TryGetKeyDown(out KeyCode key)
        {
            Sync();
            foreach (IInputSource source in _sources)
                if (source.TryGetKeyDown(out key)) return true;
            key = KeyCode.None;
            return false;
        }

        /// <summary>Any key or pointer button went down this frame ("press anything to go on").</summary>
        public bool AnyDown
        {
            get
            {
                Sync();
                return _frame.AnyButtonDown || TryGetKeyDown(out _);
            }
        }

        /// <summary>The characters typed this frame — only what a text shows; Backspace, Enter and the
        /// other editing keys are read as keys.</summary>
        public string Text
        {
            get
            {
                Sync();
                return _text;
            }
        }

        // ── the frame ──────────────────────────────────────────────────────────────────────────────────

        // Every source says what it did, once per frame.
        private void Sync()
        {
            int id = _frameClock();
            if (id == _frameId) return;
            _frameId = id;
            for (int i = 0; i < _sources.Count; i++)
            {
                _collected[i].Clear();
                _sources[i].Collect(_collected[i]);
            }
            Merge();
            _scrollSteps = _notches.Take(_frame.Scroll, _timeClock());
        }

        // Puts the frame together from what the sources did. The pointer goes to the source that used
        // its pointer now and stays with its owner while nobody else does; of two pointers used at once,
        // the owner's wins.
        private void Merge()
        {
            IInputSource used = null, first = null;
            bool ownerPresent = false, ownerUsed = false;
            for (int i = 0; i < _sources.Count; i++)
            {
                IInputSource source = _sources[i];
                InputFrame collected = _collected[i];
                if (collected.IsActive) ActiveDevice = source.Kind;
                if (!collected.PointerPresent) continue;
                first ??= source;
                bool usedNow = collected.PointerMoved || collected.AnyButtonDown || collected.AnyButtonHeld;
                if (usedNow) used = source;
                if (source != _pointerOwner) continue;
                ownerPresent = true;
                ownerUsed = usedNow;
            }
            if (!ownerPresent || (!ownerUsed && used != null)) _pointerOwner = used ?? first;

            _frame.Clear();
            for (int i = 0; i < _sources.Count; i++)
                _frame.Merge(_collected[i], _sources[i] == _pointerOwner);
            if (_frame.PointerPresent) _lastPointer = _frame.PointerPosition;
            _text = _frame.BuildText();
        }

        private struct Repeat
        {
            public float Next;
            public int Frame;
            public bool Fired;
        }
    }
}
