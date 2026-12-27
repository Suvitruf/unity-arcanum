using Arcanum.Runtime.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The whole-number zoom levels of the camera.</summary>
    public sealed class PixelPerfectZoomTests
    {
        [TestCase(1.08f, 1f)]
        [TestCase(2.4f, 2f)]
        [TestCase(2.6f, 3f)]
        [TestCase(0.9f, 1f)]
        [TestCase(0.4f, 0.5f)]
        [TestCase(0.3f, 1f / 3f)]
        public void ASnapIsTheNearestWholeScale(float scale, float expected)
            => Assert.That(PixelPerfectZoom.Snap(scale), Is.EqualTo(expected).Within(1e-5f));

        [Test]
        public void ZoomingInClimbsOneWholeScaleEachTime()
        {
            float scale = 1.08f;
            scale = PixelPerfectZoom.Step(scale, 1);
            Assert.That(scale, Is.EqualTo(2f));
            scale = PixelPerfectZoom.Step(scale, 1);
            Assert.That(scale, Is.EqualTo(3f));
        }

        [Test]
        public void ZoomingOutPassesOneToHalfAndOnToAThird()
        {
            Assert.That(PixelPerfectZoom.Step(2f, -1), Is.EqualTo(1f));
            Assert.That(PixelPerfectZoom.Step(1f, -1), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(PixelPerfectZoom.Step(0.5f, -1), Is.EqualTo(1f / 3f).Within(1e-5f));
            Assert.That(PixelPerfectZoom.Step(0.5f, 1), Is.EqualTo(1f));
        }

        [Test]
        public void TheRangeHasEnds()
        {
            float scale = 1f;
            for (int i = 0; i < 100; i++) scale = PixelPerfectZoom.Step(scale, 1);
            Assert.That(scale, Is.EqualTo(PixelPerfectZoom.MaxLevel));
            for (int i = 0; i < 100; i++) scale = PixelPerfectZoom.Step(scale, -1);
            Assert.That(scale, Is.EqualTo(1f / (2 - PixelPerfectZoom.MinLevel)).Within(1e-5f));
        }

        [Test]
        public void NoDirectionStaysOnTheScale()
            => Assert.That(PixelPerfectZoom.Step(2.3f, 0), Is.EqualTo(2f));
    }
}
