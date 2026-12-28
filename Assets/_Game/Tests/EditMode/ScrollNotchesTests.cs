using System.Linq;
using Arcanum.Runtime.Controls;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Whole notches out of what a wheel and a trackpad report (documentation_unity/controls.md).</summary>
    public sealed class ScrollNotchesTests
    {
        private const float Frame = 1f / 60f;

        private static int Turn(ScrollNotches notches, float from, float apart, params float[] turned)
            => turned.Select((notch, i) => notches.Take(notch, from + i * apart)).Sum();

        [Test]
        public void AWheelNotchIsAStep([Values(1f, -1f)] float notch, [Values(Frame, 0.1f, 1f)] float apart)
            => Assert.AreEqual(3 * (int)notch, Turn(new ScrollNotches(), 0f, apart, notch, notch, notch));

        [Test]
        public void SeveralNotchesInOneFrameAreAsManySteps() => Assert.AreEqual(-3, new ScrollNotches().Take(-3f, 0f));

        [Test]
        public void ASwipeStepsAtOnceAndThenByWholeNotches()
        {
            var notches = new ScrollNotches();
            Assert.AreEqual(1, notches.Take(0.1f, 0f), "the first movement is felt at once");
            Assert.AreEqual(0, Turn(notches, Frame, Frame, 0.3f, 0.3f, 0.3f));
            Assert.AreEqual(1, Turn(notches, 4 * Frame, Frame, 0.3f, 0.3f, 0.3f), "one more past a whole notch");
            Assert.AreEqual(5, Turn(new ScrollNotches(), 0f, Frame,
                0.1f, 0.3f, 0.6f, 0.8f, 0.7f, 0.5f, 0.4f, 0.3f, 0.2f, 0.15f, 0.1f, 0.1f, 0.05f, 0.05f, 0.02f));
        }

        [Test]
        public void SlowNotchesOfAMacMouseAreStepsOfTheirOwn()
            => Assert.AreEqual(4, Turn(new ScrollNotches(), 0f, 0.2f, 0.1f, 0.1f, 0.1f, 0.1f));

        [Test]
        public void ASwipeStaysOneWhereItTurnsByAWholeNotch()
        {
            var notches = new ScrollNotches();
            foreach (float turned in new[] { 0.25f, 0.6f, 1f, 2f, 1f, 3f })
            {
                notches.Take(turned, 0f);
                Assert.IsTrue(notches.IsSwipe, $"{turned}");
            }
            notches.Take(1f, 1f);
            Assert.IsFalse(notches.IsSwipe, "a notch of a wheel after a pause");
        }

        [Test]
        public void TheOtherDirectionBeginsAnew()
        {
            var notches = new ScrollNotches();
            Assert.AreEqual(1, notches.Take(0.6f, 0f));
            Assert.AreEqual(-1, notches.Take(-0.2f, Frame));
        }

        [Test]
        public void AFingerAtRestDoesNothing()
            => Assert.AreEqual(0, Turn(new ScrollNotches(), 0f, 0.2f, 0.02f, -0.01f, 0.03f));
    }
}
