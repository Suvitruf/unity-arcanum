using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The engine's scrolling of the world view (scroll.c 0x40E0A0).</summary>
    public sealed class ViewScrollTests
    {
        private const int Distance = 7; // Perception 8: 560 pixels across, 280 down

        [TestCase(0, 0, -10)]
        [TestCase(1, 24, -12)]
        [TestCase(2, 20, 0)]
        [TestCase(3, 24, 12)]
        [TestCase(4, 0, 10)]
        [TestCase(5, -24, 12)]
        [TestCase(6, -20, 0)]
        [TestCase(7, -24, -12)]
        public void AStepHasTheEnginesSize(int direction, int x, int y)
        {
            Assert.AreEqual(direction, ViewScroll.DirectionOf(x, y));
            Check(ViewScroll.Take(direction, 0, 0, Distance), x, y, direction, false);
            Check(ViewScroll.Take(direction, 5000, 5000, 0), x, y, direction, false);
        }

        [Test]
        public void NoEdgeIsNoDirection() => Assert.AreEqual(-1, ViewScroll.DirectionOf(0, 0));

        [Test]
        public void TheLimitStopsTheView()
        {
            Check(ViewScroll.Take(2, 520, 0, Distance), 20, 0, 2, false);
            Check(ViewScroll.Take(2, 540, 0, Distance), 0, 0, 2, true);
            Check(ViewScroll.Take(4, 0, 260, Distance), 0, 10, 4, false);
            Check(ViewScroll.Take(4, 0, 270, Distance), 0, 0, 4, true);
        }

        [Test]
        public void ADiagonalGoesOnAlongTheFreeAxis()
        {
            Check(ViewScroll.Take(3, 540, 0, Distance), 0, 12, 4, false);
            Check(ViewScroll.Take(3, 0, 270, Distance), 24, 0, 2, false);
            Check(ViewScroll.Take(1, 540, 0, Distance), 0, -12, 0, false);
            Check(ViewScroll.Take(5, 0, 270, Distance), -24, 0, 6, false);
            Assert.IsTrue(ViewScroll.Take(3, 540, 270, Distance).IsBlocked);
        }

        [Test]
        public void TheWayBackIsAlwaysOpen()
        {
            Check(ViewScroll.Take(6, 2000, 0, Distance), -20, 0, 6, false);
            Check(ViewScroll.Take(5, 2000, 0, Distance), -24, 12, 5, false);
            Check(ViewScroll.Take(7, 2000, 0, Distance), -24, -12, 7, false);
            Check(ViewScroll.Take(0, 900, 900, Distance), 0, -10, 0, false); // the engine's (0 - 1) % 8
        }

        private static void Check(ViewScroll.Step step, int x, int y, int direction, bool isBlocked)
        {
            Assert.AreEqual((x, y), (step.X, step.Y));
            Assert.AreEqual(direction, step.Direction);
            Assert.AreEqual(isBlocked, step.IsBlocked);
        }
    }
}
