using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// A touch screen, read through Unity's Input System. It only counts the fingers and says where the
    /// first two are; what they mean — a tap, a hold, a tap of two — is <see cref="TouchGestures"/>'
    /// business, and the stand-in for the secondary button is the player's choice
    /// (<see cref="TouchSecondary"/>). The pointer exists only while a finger is down; nothing hovers on
    /// a touch screen. The wheel and the panning have no gesture yet (documentation_unity/controls.md).
    /// </summary>
    public sealed class TouchSource : IInputSource
    {
        // A finger is in place while it stays within this much of where it landed: about 2 mm.
        private const float SlopInches = 0.08f, FallbackDpi = 160f;

        private readonly TouchGestures _gestures = new TouchGestures();
        private readonly ClientSettings _settings;
        private Vector2 _first, _second;
        private double _lastStart;

        public TouchSource(ClientSettings settings) => _settings = settings;

        public InputDeviceKind Kind => InputDeviceKind.Touch;

        public void Collect(InputFrame frame)
        {
            Touchscreen screen = Touchscreen.current;
            if (screen == null || !screen.enabled) return;

            // The two fingers that have been down the longest, in the order they landed.
            int fingers = 0;
            double firstStart = 0d, secondStart = 0d;
            ReadOnlyArray<TouchControl> touches = screen.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl touch = touches[i];
                if (!touch.isInProgress) continue;
                double began = touch.startTime.ReadValue();
                Vector2 position = touch.position.ReadValue();
                if (fingers == 0 || began < firstStart)
                {
                    if (fingers > 0)
                    {
                        _second = _first;
                        secondStart = firstStart;
                    }
                    _first = position;
                    firstStart = began;
                }
                else if (fingers == 1 || began < secondStart)
                {
                    _second = position;
                    secondStart = began;
                }
                fingers++;
            }

            // A tap can begin and end between two frames (a quick finger, a long frame): the screen then
            // shows no finger in either, only a touch with a new start time. Such a tap is one finger
            // down for the frame it was noticed in.
            TouchControl primary = screen.primaryTouch;
            double start = primary.startTime.ReadValue();
            if (fingers == 0 && start != _lastStart && start > 0d)
            {
                fingers = 1;
                _first = primary.position.ReadValue();
            }
            _lastStart = start;

            // The event system updates before the game's scripts: it knows already what a finger that
            // has just landed is on.
            bool onInterface = fingers > 0 && _gestures.IsIdle && IsOnInterface();
            _gestures.Secondary = _settings.TouchSecondary;
            _gestures.Slop = SlopInches * (Screen.dpi > 0f ? Screen.dpi : FallbackDpi);
            _gestures.Update(fingers, _first, _second, onInterface, Time.realtimeSinceStartupAsDouble, frame);
        }

        public bool KeyDown(KeyCode key) => false;

        public bool KeyHeld(KeyCode key) => false;

        public bool KeyUp(KeyCode key) => false;

        public bool TryGetKeyDown(out KeyCode key)
        {
            key = KeyCode.None;
            return false;
        }

        private static bool IsOnInterface()
        {
            EventSystem events = EventSystem.current;
            return events && events.IsPointerOverGameObject();
        }
    }
}
