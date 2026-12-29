using Arcanum.Runtime.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The middle of the engine's view on its 800×600 screen (0x4B8940) and of the lens (0x5C63B0).</summary>
    public sealed class ViewFrameTests
    {
        private const float Size = 3f; // 600 pixels of the map at 100 to a unit

        [Test]
        public void TheFeetStandAt220Of600() => Assert.AreEqual(220f, (1f - ViewFrame.Middle) * 600f, 0.001f);

        [Test]
        public void TheMiddleOfTheViewIs80PixelsOverTheMiddleOfTheScreen() => Assert.AreEqual(0.8f, ViewFrame.Rise(Size), 0.0001f);

        // 96 + 178 / 2 = 185, and the feet at 220: 35 under the middle of the lens.
        [Test]
        public void TheFeetStandUnderTheMiddleOfTheLens() => Assert.AreEqual(0.35f, ViewFrame.LensRise(Size), 0.0001f);

        [Test]
        public void ALargerViewKeepsTheProportion()
        {
            Assert.AreEqual(2f * ViewFrame.Rise(Size), ViewFrame.Rise(2f * Size), 0.0001f);
            Assert.AreEqual(2f * ViewFrame.LensRise(Size), ViewFrame.LensRise(2f * Size), 0.0001f);
        }
    }
}
