using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcanum.Runtime.Controls
{
    /// <summary>Read the left trigger without taking ownership of the pointer or keyboard.</summary>
    internal sealed class GamepadSource : IInputSource
    {
        public InputDeviceKind Kind => InputDeviceKind.Gamepad;

        public void Collect(InputFrame frame)
        {
            var pads = Gamepad.all;
            for (int i = 0; i < pads.Count; i++)
            {
                Gamepad pad = pads[i];
                if (!pad.enabled) continue;
                frame.LeftTriggerHeld |= pad.leftTrigger.isPressed;
                if (pad.leftTrigger.wasPressedThisFrame || pad.leftTrigger.wasReleasedThisFrame) frame.MarkActive();
            }
        }

        public bool KeyDown(KeyCode key) => false;

        public bool KeyHeld(KeyCode key) => false;

        public bool KeyUp(KeyCode key) => false;

        public bool TryGetKeyDown(out KeyCode key)
        {
            key = KeyCode.None;
            return false;
        }
    }
}
