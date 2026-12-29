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

        [Test]
        public void AWindowWithoutASizeHasNoEdge() => Assert.AreEqual(Vector2Int.zero, ScreenEdge.At(Vector2.zero, 0, 0, true, 2));

        private static Vector2Int At(float x, float y, bool isFullScreen, int band)
            => ScreenEdge.At(new Vector2(x, y), Width, Height, isFullScreen, band);
    }
}
