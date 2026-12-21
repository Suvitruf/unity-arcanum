using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// A mouse with a keyboard, read through Unity's Input System: the left, right and middle buttons are
    /// the pointer's primary, secondary and tertiary ones, the wheel scrolls one notch per click, the
    /// arrow keys and W A S D pan, and typed characters arrive as text. The only place in the game that
    /// names these two devices.
    /// </summary>
    public sealed class MouseKeyboardSource : IInputSource
    {
        private readonly StringBuilder _typed = new StringBuilder();
        private Keyboard _listening; // the keyboard whose text arrives in OnText
        private Mouse _mouse;        // the mouse the position below was read from
        private Vector2 _lastPosition;
        private bool _positionKnown;
        private int _changedFrame = -2;

        public MouseKeyboardSource() => InputSystem.onDeviceChange += OnDeviceChange;

        public InputDeviceKind Kind => InputDeviceKind.MouseKeyboard;

        public void Collect(InputFrame frame)
        {
            // The Input System forgets where the mouse is whenever it resets the device — the window lost
            // the focus, a mouse was plugged in — and says (0, 0) until the mouse reports again. Until
            // then there is no pointer, rather than one in the corner of the screen.
            Mouse mouse = Mouse.current;
            if (mouse != _mouse)
            {
                _mouse = mouse;
                _positionKnown = false;
            }
            // Not in the frame of the change nor in the next: a reset is announced at once, and what it
            // writes — a pointer in the corner — may only reach the device with the following update.
            if (mouse != null && mouse.enabled && mouse.wasUpdatedThisFrame && Time.frameCount > _changedFrame + 1)
                _positionKnown = true;
            if (mouse != null && mouse.enabled && _positionKnown)
            {
                Vector2 position = mouse.position.ReadValue();
                frame.SetPointer(position, position != _lastPosition);
                _lastPosition = position;
                Button(frame, PointerButton.Primary, mouse.leftButton);
                Button(frame, PointerButton.Secondary, mouse.rightButton);
                Button(frame, PointerButton.Tertiary, mouse.middleButton);
                frame.AddScroll(mouse.scroll.ReadValue().y);
            }

            Keyboard keyboard = Keyboard.current;
            Listen(keyboard);
            if (keyboard == null) return;
            frame.AddPan(new Vector2(
                Axis(keyboard.dKey, keyboard.rightArrowKey) - Axis(keyboard.aKey, keyboard.leftArrowKey),
                Axis(keyboard.wKey, keyboard.upArrowKey) - Axis(keyboard.sKey, keyboard.downArrowKey)));
            if (TryGetKeyDown(out _)) frame.MarkActive();
            for (int i = 0; i < _typed.Length; i++) frame.AddText(_typed[i]);
            _typed.Clear();
        }

        public bool KeyDown(KeyCode key) => TryControl(key, out KeyControl control) && control.wasPressedThisFrame;

        public bool KeyHeld(KeyCode key) => TryControl(key, out KeyControl control) && control.isPressed;

        public bool KeyUp(KeyCode key) => TryControl(key, out KeyControl control) && control.wasReleasedThisFrame;

        // Every key is looked at: the keyboard's "any key" control only notices the first key of a
        // chord, and a key pressed while another is held must count too.
        public bool TryGetKeyDown(out KeyCode key)
        {
            key = KeyCode.None;
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.wasUpdatedThisFrame) return false;
            ReadOnlyArray<KeyControl> keys = keyboard.allKeys;
            for (int i = 0; i < keys.Count; i++)
            {
                if (!keys[i].wasPressedThisFrame) continue;
                KeyCodeMap.TryGetCode(keys[i].keyCode, out key);
                return true;
            }
            return false;
        }

        private static void Button(InputFrame frame, PointerButton button, ButtonControl control)
            => frame.SetButton(button, control.wasPressedThisFrame, control.isPressed, control.wasReleasedThisFrame);

        private static float Axis(KeyControl a, KeyControl b) => a.isPressed || b.isPressed ? 1f : 0f;

        private static bool TryControl(KeyCode code, out KeyControl control)
        {
            control = null;
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !KeyCodeMap.TryGetKey(code, out Key key)) return false;
            control = keyboard[key];
            return true;
        }

        // The current keyboard can change (one is plugged in, another goes away): follow it.
        private void Listen(Keyboard keyboard)
        {
            if (keyboard == _listening) return;
            if (_listening != null) _listening.onTextInput -= OnText;
            _listening = keyboard;
            if (keyboard != null) keyboard.onTextInput += OnText;
        }

        private void OnText(char ch) => _typed.Append(ch);

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device != _mouse) return;
            _positionKnown = false;
            _changedFrame = Time.frameCount;
        }
    }
}
