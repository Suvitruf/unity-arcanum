using Arcanum.Runtime.Controls;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Which edge of the screen the pointer is pushed against (0x401F50).</summary>
    public sealed class ScreenEdgeTests
    {
        private const int Width = 1920, Height = 1080;

        [TestCase(960, 540, 0, 0)]
        [TestCase(0, 540, -1, 0)]
        [TestCase(1, 540, -1, 0)]
        [TestCase(2, 540, 0, 0)]
        [TestCase(1919, 540, 1, 0)]
        [TestCase(1918, 540, 1, 0)]
        [TestCase(1917, 540, 0, 0)]
        [TestCase(960, 1079, 0, -1)]
        [TestCase(960, 1077, 0, 0)]
        [TestCase(960, 0, 0, 1)]
        [TestCase(0, 1079, -1, -1)]
        [TestCase(1919, 0, 1, 1)]
        public void TheOutermostPixelsAreTheEdge(float x, float y, int right, int down)
        {
            Assert.AreEqual(new Vector2Int(right, down), At(x, y, false, 2));
            Assert.AreEqual(new Vector2Int(right, down), At(x, y, true, 2));
        }

        [TestCase(-1, 540, -1, 0)]
        [TestCase(1920, 540, 1, 0)]
        [TestCase(960, 1080, 0, -1)]
        [TestCase(960, 1117, 0, -1)] // the strip above a full-screen window on a Mac
        [TestCase(-3, -3, -1, 1)]
        public void PastTheEdgeCountsInFullScreenOnly(float x, float y, int right, int down)
        {
            Assert.AreEqual(new Vector2Int(right, down), At(x, y, true, 2));
            Assert.AreEqual(Vector2Int.zero, At(x, y, false, 2));
        }

        // A pointer held six pixels off the edge must still scroll the view.
        [TestCase(6, 540, -1, 0)]
        [TestCase(1913, 540, 1, 0)]
        [TestCase(960, 1073, 0, -1)]
        [TestCase(960, 6, 0, 1)]
        [TestCase(9, 540, 0, 0)]
        [TestCase(1911, 540, 0, 0)]
        public void WhereThePointerIsHeldInsideTheBandReachesIt(float x, float y, int right, int down)
            => Assert.AreEqual(new Vector2Int(right, down), At(x, y, true, PointerConfine.Band));

        [TestCase(800, 600, 2)]
        [TestCase(1920, 1080, 2)]
        [TestCase(2560, 1440, 2)]
        [TestCase(3840, 2160, 4)]
        [TestCase(3456, 2168, 4)]
        public void TheEdgeIsAPixelOfTheOriginalsScreen(int width, int height, int band)
            => Assert.AreEqual(band, ScreenEdge.BandOf(width, height));

        // As a MacBook reports a pointer the system keeps at the edges, in pixels, at its full resolution and at half of it.
        [TestCase(3456, 2168, 1728, 2168, 0, -1)]
        [TestCase(3456, 2168, 1728, 2, 0, 1)]
        [TestCase(3456, 2168, 0, 1302, -1, 0)]
        [TestCase(3456, 2168, 3454, 1302, 1, 0)]
        [TestCase(1728, 1084, 864, 1084, 0, -1)]
        [TestCase(1728, 1084, 864, 1, 0, 1)]
        [TestCase(1728, 1084, 1727, 651, 1, 0)]
        public void APointerTheSystemKeepsOnAMacReachesEveryEdge(int width, int height, float x, float y, int right, int down)
            => Assert.AreEqual(new Vector2Int(right, down), ScreenEdge.At(new Vector2(x, y), width, height, true, ScreenEdge.BandOf(width, height)));

        [TestCase(1728, 2186, 1728, 2161)] // pushed past the top of a MacBook's screen
        [TestCase(3456, 1000, 3449, 1000)]
        [TestCase(0, 0, 6, 6)]
        public void APointerAtTheEdgeIsPutBackInside(float x, float y, float toX, float toY)
        {
            Assert.IsTrue(PointerConfine.MustMove(new Vector2(x, y), 3456, 2168, out Vector2 place));
            Assert.AreEqual(new Vector2(toX, toY), place);
            Assert.AreNotEqual(Vector2Int.zero, ScreenEdge.At(place, 3456, 2168, true, PointerConfine.Band), "where the view still scrolls");
        }

        // The system rounds the place to whole points: 2161 was asked for and 2162 came back.
        [TestCase(1728, 2162)]
        [TestCase(1728, 2161)]
        [TestCase(3448, 1000)]
        [TestCase(6, 6)]
        [TestCase(1728, 1000)]
        public void APointerThatWasPutBackIsLeftAlone(float x, float y)
            => Assert.IsFalse(PointerConfine.MustMove(new Vector2(x, y), 3456, 2168, out _));

        [Test]
        public void AWindowWithoutASizeHasNoEdge() => Assert.AreEqual(Vector2Int.zero, ScreenEdge.At(Vector2.zero, 0, 0, true, 2));

        private static Vector2Int At(float x, float y, bool isFullScreen, int band)
            => ScreenEdge.At(new Vector2(x, y), Width, Height, isFullScreen, band);
    }
}
