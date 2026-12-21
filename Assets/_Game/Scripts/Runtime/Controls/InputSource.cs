using System.Text;
using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>The device families the game can be driven by.</summary>
    public enum InputDeviceKind
    {
        None,
        MouseKeyboard,
        Gamepad,
        Touch,
    }

    /// <summary>
    /// A pointer's buttons by what they mean, not by where they sit on a mouse: the primary one acts on
    /// the thing pointed at, the secondary one is the other verb (attack / look at, use, take a waypoint
    /// away), the tertiary one only drags the view. A mouse has all three (left, right, middle); other
    /// devices produce the ones they can.
    /// </summary>
    public enum PointerButton
    {
        Primary,
        Secondary,
        Tertiary,
    }

    /// <summary>
    /// One device family feeding <see cref="GameInput"/> — a mouse with a keyboard, a touch screen
    /// or a controller. The manager asks every source once a frame what the device did
    /// (<see cref="Collect"/>) and merges the answers; game code never talks to a source.
    /// </summary>
    public interface IInputSource
    {
        InputDeviceKind Kind { get; }

        /// <summary>Writes what the device did since the previous frame. Called exactly once per frame,
        /// before anything reads input.</summary>
        void Collect(InputFrame frame);

        bool KeyDown(KeyCode key);

        bool KeyHeld(KeyCode key);

        bool KeyUp(KeyCode key);

        /// <summary>A key that went down this frame, if any did. <see cref="KeyCode.None"/> with a true
        /// result is a key the game has no name for.</summary>
        bool TryGetKeyDown(out KeyCode key);
    }

    /// <summary>What one device — or, merged, all of them — did in one frame.</summary>
    public sealed class InputFrame
    {
        private readonly StringBuilder _text = new StringBuilder();
        private int _down, _held, _up;

        /// <summary>The device has a pointer and <see cref="PointerPosition"/> means something.</summary>
        public bool PointerPresent { get; private set; }

        public bool PointerMoved { get; private set; }

        public bool LeftTriggerHeld { get; set; }

        /// <summary>Screen pixels from the bottom-left corner.</summary>
        public Vector2 PointerPosition { get; private set; }

        /// <summary>Wheel notches this frame; positive is away from the player.</summary>
        public float Scroll { get; private set; }

        /// <summary>The view-panning direction held on the device, each axis in [-1, 1]; y is up.</summary>
        public Vector2 Pan { get; private set; }

        /// <summary>The device did something this frame: it is the one being played with.</summary>
        public bool IsActive { get; private set; }

        public bool AnyButtonDown => _down != 0;

        public bool AnyButtonHeld => _held != 0;

        public int TextLength => _text.Length;

        public void SetPointer(Vector2 position, bool moved)
        {
            PointerPresent = true;
            PointerPosition = position;
            PointerMoved = moved;
            if (moved) IsActive = true;
        }

        public void SetButton(PointerButton button, bool down, bool held, bool up)
        {
            int bit = 1 << (int)button;
            if (down) _down |= bit;
            if (held) _held |= bit;
            if (up) _up |= bit;
            if (down || up) IsActive = true;
        }

        public void AddScroll(float notches)
        {
            if (notches == 0f) return;
            Scroll += notches;
            IsActive = true;
        }

        public void AddPan(Vector2 axis)
        {
            if (axis == Vector2.zero) return;
            Pan = new Vector2(Mathf.Clamp(Pan.x + axis.x, -1f, 1f), Mathf.Clamp(Pan.y + axis.y, -1f, 1f));
            IsActive = true;
        }

        /// <summary>A character the player typed. Only what a text shows: editing keys (Backspace,
        /// Enter, the arrows) are read as keys.</summary>
        public void AddText(char ch)
        {
            if (char.IsControl(ch)) return;
            _text.Append(ch);
            IsActive = true;
        }

        public void MarkActive() => IsActive = true;

        public bool Down(PointerButton button) => (_down & (1 << (int)button)) != 0;

        public bool Held(PointerButton button) => (_held & (1 << (int)button)) != 0;

        public bool Up(PointerButton button) => (_up & (1 << (int)button)) != 0;

        public string BuildText() => _text.Length == 0 ? "" : _text.ToString();

        public void Clear()
        {
            PointerPresent = PointerMoved = LeftTriggerHeld = IsActive = false;
            PointerPosition = Vector2.zero;
            Scroll = 0f;
            Pan = Vector2.zero;
            _down = _held = _up = 0;
            _text.Clear();
        }

        /// <summary>Adds another device's frame to this one. The pointer is taken only from the device
        /// that owns it this frame.</summary>
        public void Merge(InputFrame other, bool takePointer)
        {
            if (takePointer && other.PointerPresent)
            {
                PointerPresent = true;
                PointerPosition = other.PointerPosition;
                PointerMoved = other.PointerMoved;
            }
            _down |= other._down;
            _held |= other._held;
            _up |= other._up;
            LeftTriggerHeld |= other.LeftTriggerHeld;
            Scroll += other.Scroll;
            Pan = new Vector2(Mathf.Clamp(Pan.x + other.Pan.x, -1f, 1f), Mathf.Clamp(Pan.y + other.Pan.y, -1f, 1f));
            if (other._text.Length > 0) _text.Append(other._text);
            IsActive |= other.IsActive;
        }
    }
}
