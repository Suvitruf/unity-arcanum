using Arcanum.Runtime.Controls;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>What the fingers on a touch screen become (documentation_unity/controls.md): a tap is a primary click made
    /// as the finger lifts, and the secondary click has the stand-in the player chose.</summary>
    public sealed class TouchGesturesTests
    {
        private static readonly Vector2 Spot = new Vector2(400, 300), Beside = new Vector2(500, 300);

        private readonly InputFrame _frame = new InputFrame();
        private TouchGestures _gestures;
        private double _time;

        [SetUp]
        public void SetUp()
        {
            _gestures = new TouchGestures { Slop = 10f };
            _time = 0d;
        }

        // One frame: the fingers as given, a sixtieth of a second later.
        private InputFrame Step(int fingers, Vector2 first, Vector2 second = default, bool onInterface = false, double seconds = 1d / 60d)
        {
            _time += seconds;
            _frame.Clear();
            _gestures.Update(fingers, first, second, onInterface, _time, _frame);
            return _frame;
        }

        private void AssertNoButtons(InputFrame frame, string why)
        {
            Assert.That(frame.AnyButtonDown || frame.AnyButtonHeld, Is.False, why);
            Assert.That(frame.Up(PointerButton.Primary) || frame.Up(PointerButton.Secondary), Is.False, why);
        }

        [Test]
        public void ATapOnTheWorldIsAPrimaryClickMadeAsTheFingerLifts()
        {
            AssertNoButtons(Step(1, Spot), "a finger that has only landed commits to nothing");
            Assert.That(_frame.PointerPresent, Is.True);
            AssertNoButtons(Step(1, Spot), "nor one that rests");

            InputFrame lifted = Step(0, Spot);
            Assert.That(lifted.Down(PointerButton.Primary), Is.True);
            Assert.That(lifted.Held(PointerButton.Primary), Is.True);
            Assert.That(lifted.PointerPosition, Is.EqualTo(Spot));

            InputFrame after = Step(0, Spot);
            Assert.That(after.Up(PointerButton.Primary), Is.True, "the click lets go in the next frame");
            Assert.That(after.Down(PointerButton.Primary) || after.Held(PointerButton.Primary), Is.False);

            Step(0, Spot);
            Assert.That(_frame.PointerPresent, Is.False, "no finger, no pointer");
            Assert.That(_gestures.IsIdle, Is.True);
        }

        [Test]
        public void ATouchOnTheInterfaceIsAHeldPrimaryButton()
        {
            InputFrame landed = Step(1, Spot, onInterface: true);
            Assert.That(landed.Down(PointerButton.Primary), Is.True, "at once: a window drags with it");
            Assert.That(landed.Held(PointerButton.Primary), Is.True);

            InputFrame dragged = Step(1, Beside, seconds: 1d);
            Assert.That(dragged.Held(PointerButton.Primary), Is.True, "however far and however long");
            Assert.That(dragged.Down(PointerButton.Primary), Is.False);
            Assert.That(dragged.PointerMoved, Is.True);
            Assert.That(dragged.Down(PointerButton.Secondary), Is.False);

            InputFrame lifted = Step(0, Beside);
            Assert.That(lifted.Up(PointerButton.Primary), Is.True);
            Assert.That(lifted.PointerPosition, Is.EqualTo(Beside));
        }

        [Test]
        public void AFingerThatSlidesAwayIsNoClick()
        {
            Step(1, Spot);
            AssertNoButtons(Step(1, Beside), "sliding");
            AssertNoButtons(Step(0, Beside), "and lifting after a slide");
            Assert.That(_gestures.IsIdle, Is.True);
        }

        [Test]
        public void AFingerWithinTheSlopIsStillInPlace()
        {
            Step(1, Spot);
            Step(1, Spot + new Vector2(6, 6));
            Assert.That(Step(0, Spot + new Vector2(6, 6)).Down(PointerButton.Primary), Is.True);
            Assert.That(_frame.PointerPosition, Is.EqualTo(Spot + new Vector2(6, 6)), "the click is where the finger was last");
        }

        [Test]
        public void ARestingFingerIsASecondaryClickWhenLongPressIsChosen()
        {
            _gestures.Secondary = TouchSecondary.LongPress;
            Step(1, Spot);
            AssertNoButtons(Step(1, Spot, seconds: TouchGestures.HoldSeconds - 0.1), "not long enough yet");

            InputFrame held = Step(1, Spot, seconds: 0.1);
            Assert.That(held.Down(PointerButton.Secondary), Is.True, "while the finger is still down");
            Assert.That(held.Down(PointerButton.Primary), Is.False);
            Assert.That(held.PointerPosition, Is.EqualTo(Spot));

            Assert.That(Step(1, Spot).Up(PointerButton.Secondary), Is.True, "a click, not a held button");
            AssertNoButtons(Step(1, Beside), "what the finger does afterwards says nothing");
            AssertNoButtons(Step(0, Beside), "and its lifting is not a tap");
        }

        [Test]
        public void AQuickTapIsStillPrimaryWhenLongPressIsChosen()
        {
            _gestures.Secondary = TouchSecondary.LongPress;
            Step(1, Spot);
            InputFrame lifted = Step(0, Spot, seconds: 0.1);
            Assert.That(lifted.Down(PointerButton.Primary), Is.True);
            Assert.That(lifted.Down(PointerButton.Secondary), Is.False);
        }

        [TestCase(TouchSecondary.CombatMode)]
        [TestCase(TouchSecondary.ActionMenu)]
        [TestCase(TouchSecondary.TwoFingerTap)]
        public void ARestingFingerIsAPlainTapOtherwise(TouchSecondary secondary)
        {
            _gestures.Secondary = secondary;
            Step(1, Spot);
            AssertNoButtons(Step(1, Spot, seconds: 2d), "no hold in this choice");
            InputFrame lifted = Step(0, Spot);
            Assert.That(lifted.Down(PointerButton.Primary), Is.True);
            Assert.That(lifted.Down(PointerButton.Secondary), Is.False);
        }

        [Test]
        public void TwoFingersTappedAreASecondaryClickBetweenThem()
        {
            _gestures.Secondary = TouchSecondary.TwoFingerTap;
            Step(1, Spot);
            AssertNoButtons(Step(2, Spot, Beside), "two fingers down commit to nothing");
            AssertNoButtons(Step(1, Beside), "one is up, the other follows");

            InputFrame lifted = Step(0, Beside);
            Assert.That(lifted.Down(PointerButton.Secondary), Is.True);
            Assert.That(lifted.Down(PointerButton.Primary), Is.False, "not a tap of the first finger as well");
            Assert.That(lifted.PointerPosition, Is.EqualTo(new Vector2(450, 300)));
            Assert.That(Step(0, Beside).Up(PointerButton.Secondary), Is.True);
        }

        [Test]
        public void TwoFingersLandingInTheSameFrameCountToo()
        {
            _gestures.Secondary = TouchSecondary.TwoFingerTap;
            Step(2, Spot, Beside);
            Assert.That(Step(0, Spot).Down(PointerButton.Secondary), Is.True);
            Assert.That(_frame.PointerPosition, Is.EqualTo(new Vector2(450, 300)));
        }

        [Test]
        public void TwoFingersThatSlideAreNoClick()
        {
            _gestures.Secondary = TouchSecondary.TwoFingerTap;
            Step(2, Spot, Beside);
            Step(2, Spot, Beside + new Vector2(0, 80));
            AssertNoButtons(Step(0, Spot), "a pinch or a drag of two is not a tap");
        }

        [TestCase(TouchSecondary.LongPress)]
        [TestCase(TouchSecondary.CombatMode)]
        [TestCase(TouchSecondary.ActionMenu)]
        public void ASecondFingerCancelsTheTapOtherwise(TouchSecondary secondary)
        {
            _gestures.Secondary = secondary;
            Step(1, Spot);
            Step(2, Spot, Beside);
            AssertNoButtons(Step(1, Spot, seconds: 1d), "nothing while it lasts");
            AssertNoButtons(Step(0, Spot), "and nothing when it ends");
            Assert.That(_gestures.IsIdle, Is.True);
        }

        [Test]
        public void ATapRightAfterATapIsASecondClick()
        {
            Step(1, Spot);
            Assert.That(Step(0, Spot).Down(PointerButton.Primary), Is.True);
            InputFrame next = Step(1, Beside);
            Assert.That(next.Up(PointerButton.Primary), Is.True, "the first click lets go as the next finger lands");
            Assert.That(next.Down(PointerButton.Primary), Is.False);
            Assert.That(Step(0, Beside).Down(PointerButton.Primary), Is.True);
        }
    }
}
