using System.Collections.Generic;
using Arcanum.Runtime.Controls;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The device manager (documentation_unity/controls.md): one frame of input collected from its sources and
    /// merged, the pointer following the source that used it last. The mouse-and-keyboard source itself
    /// is exercised by the play-tests, through scripted devices (scenario "devices").</summary>
    public sealed class GameInputTests
    {
        private sealed class FakeSource : IInputSource
        {
            public readonly HashSet<KeyCode> DownKeys = new HashSet<KeyCode>(), HeldKeys = new HashSet<KeyCode>();
            public Vector2? Pointer;
            public bool Moved, PrimaryDown, PrimaryHeld, LeftTriggerHeld;
            public float Wheel;
            public Vector2 PanAxis;
            public string Typed = "";
            public int Collected;

            public InputDeviceKind Kind { get; set; } = InputDeviceKind.MouseKeyboard;

            public void Collect(InputFrame frame)
            {
                Collected++;
                if (Pointer.HasValue) frame.SetPointer(Pointer.Value, Moved);
                frame.SetButton(PointerButton.Primary, PrimaryDown, PrimaryHeld, false);
                frame.LeftTriggerHeld = LeftTriggerHeld;
                frame.AddScroll(Wheel);
                frame.AddPan(PanAxis);
                foreach (char ch in Typed) frame.AddText(ch);
                if (DownKeys.Count > 0) frame.MarkActive();
            }

            public bool KeyDown(KeyCode key) => DownKeys.Contains(key);

            public bool KeyHeld(KeyCode key) => HeldKeys.Contains(key) || DownKeys.Contains(key);

            public bool KeyUp(KeyCode key) => false;

            public bool TryGetKeyDown(out KeyCode key)
            {
                foreach (KeyCode down in DownKeys)
                {
                    key = down;
                    return true;
                }
                key = KeyCode.None;
                return false;
            }
        }

        private int _frame;
        private float _time;

        private GameInput Make(params IInputSource[] sources)
        {
            _frame = 0;
            _time = 0f;
            return new GameInput(() => _frame, () => _time, sources);
        }

        [Test]
        public void GroundItemLabelsAcceptEitherAltOrTheTriggerWithoutChangingCombatKeys()
        {
            var keyboard = new FakeSource { Pointer = Vector2.one };
            var pad = new FakeSource { Kind = InputDeviceKind.Gamepad, LeftTriggerHeld = true };
            GameInput input = Make(keyboard, pad);
            Assert.IsTrue(input.GroundItemLabelsHeld);
            Assert.IsFalse(input.KeyHeld(KeyCode.LeftAlt));
            Assert.IsFalse(input.KeyHeld(KeyCode.RightAlt));
            Assert.AreEqual(InputDeviceKind.MouseKeyboard, input.PointerDevice);
            pad.LeftTriggerHeld = false;
            _frame++;
            Assert.IsFalse(input.GroundItemLabelsHeld);
            foreach (KeyCode key in new[] { KeyCode.LeftAlt, KeyCode.RightAlt })
            {
                keyboard.HeldKeys.Add(key);
                _frame++;
                Assert.IsTrue(input.GroundItemLabelsHeld);
                keyboard.HeldKeys.Clear();
            }
            pad.LeftTriggerHeld = true;
            _frame++;
            Assert.IsTrue(input.GroundItemLabelsHeld);
            input.RemoveSource(pad);
            Assert.IsFalse(input.GroundItemLabelsHeld);
        }

        [Test]
        public void TheFrameIsCollectedOnceHoweverManyQuestionsAreAsked()
        {
            var source = new FakeSource { Pointer = new Vector2(10, 20), Wheel = 1f };
            GameInput input = Make(source);
            Assert.That(input.PointerPosition, Is.EqualTo(new Vector2(10, 20)));
            Assert.That(input.Scroll, Is.EqualTo(1f));
            Assert.That(input.Down(PointerButton.Primary), Is.False);
            Assert.That(source.Collected, Is.EqualTo(1));
            _frame++;
            Assert.That(input.PointerPresent, Is.True);
            Assert.That(source.Collected, Is.EqualTo(2));
        }

        [Test]
        public void ButtonsScrollAndPanOfEverySourceAddUp()
        {
            var a = new FakeSource { PrimaryDown = true, PrimaryHeld = true, Wheel = 1f, PanAxis = new Vector2(1f, 0f) };
            var b = new FakeSource { Wheel = 2f, PanAxis = new Vector2(1f, -1f) };
            GameInput input = Make(a, b);
            Assert.That(input.Down(PointerButton.Primary), Is.True);
            Assert.That(input.Held(PointerButton.Primary), Is.True);
            Assert.That(input.Down(PointerButton.Secondary), Is.False);
            Assert.That(input.Scroll, Is.EqualTo(3f));
            Assert.That(input.Pan, Is.EqualTo(new Vector2(1f, -1f)), "an axis never goes past one");
        }

        [Test]
        public void ThePointerBelongsToTheSourceThatUsedItLast()
        {
            var mouse = new FakeSource { Pointer = new Vector2(100, 100) };
            var other = new FakeSource { Pointer = new Vector2(5, 5) };
            GameInput input = Make(mouse, other);
            Assert.That(input.PointerPosition, Is.EqualTo(new Vector2(100, 100)), "nobody moved: the first pointer");

            _frame++;
            other.Moved = true;
            Assert.That(input.PointerPosition, Is.EqualTo(new Vector2(5, 5)));

            _frame++;
            other.Moved = false;
            Assert.That(input.PointerPosition, Is.EqualTo(new Vector2(5, 5)), "it stays with its owner while idle");

            _frame++;
            mouse.Moved = true;
            Assert.That(input.PointerPosition, Is.EqualTo(new Vector2(100, 100)));
        }

        [Test]
        public void ARemovedSourceLeavesTheFrameAtOnce()
        {
            var mouse = new FakeSource { Pointer = new Vector2(100, 100) };
            var other = new FakeSource { Pointer = new Vector2(7, 7), Moved = true, PrimaryDown = true };
            GameInput input = Make(mouse, other);
            Assert.That(input.PointerPosition, Is.EqualTo(new Vector2(7, 7)));
            Assert.That(input.Down(PointerButton.Primary), Is.True);
            input.RemoveSource(other);
            Assert.That(input.PointerPosition, Is.EqualTo(new Vector2(100, 100)), "the same frame, put together again");
            Assert.That(input.Down(PointerButton.Primary), Is.False);
            Assert.That(mouse.Collected, Is.EqualTo(1), "without asking the devices twice");
        }

        [Test]
        public void APointerThatGoesAwayIsRememberedWhereItWas()
        {
            var source = new FakeSource();
            GameInput input = Make(source);
            Assert.That(input.PointerPresent, Is.False);
            Assert.That(input.PointerPosition, Is.EqualTo(Vector2.zero));
            _frame++;
            source.Pointer = new Vector2(300, 200);
            Assert.That(input.PointerPresent, Is.True);
            _frame++;
            source.Pointer = null;
            Assert.That(input.PointerPresent, Is.False);
            Assert.That(input.PointerPosition, Is.EqualTo(new Vector2(300, 200)), "not the corner of the screen");
        }

        [Test]
        public void TheActiveDeviceIsTheOneThatDidSomething()
        {
            var keyboard = new FakeSource { Kind = InputDeviceKind.MouseKeyboard };
            var pad = new FakeSource { Kind = InputDeviceKind.Gamepad };
            GameInput input = Make(keyboard, pad);
            Assert.That(input.Scroll, Is.EqualTo(0f));
            Assert.That(input.ActiveDevice, Is.EqualTo(InputDeviceKind.None));
            _frame++;
            pad.Wheel = 1f;
            Assert.That(input.Scroll, Is.EqualTo(1f));
            Assert.That(input.ActiveDevice, Is.EqualTo(InputDeviceKind.Gamepad));
            _frame++;
            pad.Wheel = 0f;
            keyboard.DownKeys.Add(KeyCode.A);
            Assert.That(input.KeyDown(KeyCode.A), Is.True);
            Assert.That(input.ActiveDevice, Is.EqualTo(InputDeviceKind.MouseKeyboard));
        }

        [Test]
        public void TextKeepsOnlyWhatATextShows()
        {
            var source = new FakeSource { Typed = "a\bb\r\n\tc\u001b" };
            GameInput input = Make(source);
            Assert.That(input.Text, Is.EqualTo("abc"));
            _frame++;
            source.Typed = "";
            Assert.That(input.Text, Is.EqualTo(""));
        }

        [Test]
        public void AHeldKeyRepeatsAfterADelay()
        {
            var source = new FakeSource();
            GameInput input = Make(source);
            source.DownKeys.Add(KeyCode.Backspace);
            Assert.That(input.KeyDownOrRepeat(KeyCode.Backspace), Is.True, "the press itself");
            Assert.That(input.KeyDownOrRepeat(KeyCode.Backspace), Is.True, "the same answer all frame long");

            source.DownKeys.Clear();
            source.HeldKeys.Add(KeyCode.Backspace);
            _frame++;
            _time = 0.3f;
            Assert.That(input.KeyDownOrRepeat(KeyCode.Backspace), Is.False, "held, but not long enough");
            _frame++;
            _time = 0.51f;
            Assert.That(input.KeyDownOrRepeat(KeyCode.Backspace), Is.True);
            _frame++;
            _time = 0.52f;
            Assert.That(input.KeyDownOrRepeat(KeyCode.Backspace), Is.False, "repeats are spaced out");
            _frame++;
            _time = 0.56f;
            Assert.That(input.KeyDownOrRepeat(KeyCode.Backspace), Is.True);

            source.HeldKeys.Clear();
            _frame++;
            _time = 2f;
            Assert.That(input.KeyDownOrRepeat(KeyCode.Backspace), Is.False, "released");
        }

        [Test]
        public void TheInputMapHearsTheManagersKeys()
        {
            var source = new FakeSource();
            GameInput input = Make(source);
            var map = new InputMap(new GameInputKeySource(input), null);
            Assert.That(map.Down(GameAction.OpenMap), Is.False);
            _frame++;
            source.DownKeys.Add(KeyCode.M);
            Assert.That(map.Down(GameAction.OpenMap), Is.True);
            Assert.That(input.AnyDown, Is.True);
            Assert.That(input.TryGetKeyDown(out KeyCode key) && key == KeyCode.M, Is.True);
            _frame++;
            source.DownKeys.Clear();
            Assert.That(map.Down(GameAction.OpenMap), Is.False);
            Assert.That(input.AnyDown, Is.False);
        }

        [Test]
        public void EveryKeyTheGameNamesIsOnTheKeyboard()
        {
            foreach (GameAction action in System.Enum.GetValues(typeof(GameAction)))
                Assert.That(KeyCodeMap.IsMapped(InputMap.DefaultOf(action)), Is.True, $"the default key of {action}");
            KeyCode[] named =
            {
                KeyCode.LeftArrow, KeyCode.RightArrow, KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.Home, KeyCode.Delete,
                KeyCode.Insert, KeyCode.Z, KeyCode.L, KeyCode.Backspace, KeyCode.Return, KeyCode.KeypadEnter, KeyCode.Escape,
                KeyCode.Tab, KeyCode.Alpha0, KeyCode.Alpha9, KeyCode.Keypad5, KeyCode.F12, KeyCode.LeftShift,
            };
            foreach (KeyCode key in named) Assert.That(KeyCodeMap.IsMapped(key), Is.True, key.ToString());
            Assert.That(KeyCodeMap.IsMapped(KeyCode.None), Is.False);
            Assert.That(KeyCodeMap.IsMapped(KeyCode.Mouse0), Is.False);
            Assert.That(KeyCodeMap.IsMapped(KeyCode.JoystickButton0), Is.False);
            Assert.That(KeyCodeMap.IsMapped(KeyCode.Exclaim), Is.False, "a shifted symbol is not a key");
            Assert.That(ControlNames.IsBindable(KeyCode.Exclaim), Is.False, "and so cannot be bound");
        }
    }
}
