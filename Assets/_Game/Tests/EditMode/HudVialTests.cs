using Arcanum.Runtime.UI;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public sealed class HudVialTests
    {
        [TestCase(-1, 50, 0)]
        [TestCase(0, 50, 0)]
        [TestCase(1, 75, 0)]
        [TestCase(1, 50, 1)]
        [TestCase(1, 3, 29)]
        [TestCase(2, 3, 58)]
        [TestCase(1, 2, 44)]
        [TestCase(92, 100, 80)]
        [TestCase(99, 100, 87)]
        [TestCase(50, 50, 88)]
        [TestCase(51, 50, 88)]
        [TestCase(0, 0, 44)]
        public void UsesWholePercentThenWholePixels(int current, int maximum, int pixels)
        {
            Assert.That(HudVial.FilledHeight(current, maximum), Is.EqualTo(pixels));
        }
    }
}
