using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class WmapViewTests
    {
        private const int Map = 2000;

        [Test]
        public void CentringPutsTheCoordinateInTheMiddleOfTheCanvas()
        {
            Assert.AreEqual(590 - 250, WmapView.CenterOffset(590, WmapView.CanvasWidth, Map));
            Assert.AreEqual(1315 - 182, WmapView.CenterOffset(1315, WmapView.CanvasHeight, Map));
        }

        [Test]
        public void CentringStaysInsideTheMap()
        {
            Assert.AreEqual(0, WmapView.CenterOffset(100, WmapView.CanvasWidth, Map));
            Assert.AreEqual(Map - WmapView.CanvasWidth, WmapView.CenterOffset(1990, WmapView.CanvasWidth, Map));
            Assert.AreEqual(Map - WmapView.CanvasHeight, WmapView.CenterOffset(1990, WmapView.CanvasHeight, Map));
        }

        [Test]
        public void ScrollOffsetIsClampedToTheMap()
        {
            Assert.AreEqual(0, WmapView.ClampOffset(-20, WmapView.CanvasWidth, Map));
            Assert.AreEqual(1499, WmapView.ClampOffset(1520, WmapView.CanvasWidth, Map));
            Assert.AreEqual(1635, WmapView.ClampOffset(1700, WmapView.CanvasHeight, Map));
            Assert.AreEqual(0, WmapView.ClampOffset(40, WmapView.CanvasWidth, 300), "a map smaller than the canvas does not scroll");
        }

        [Test]
        public void ScrollStepsAreMultiplesOfFivePixels()
        {
            Assert.AreEqual(20, WmapView.KeyStep);
            Assert.AreEqual(40, WmapView.EdgeStep);
            Assert.AreEqual(50, WmapView.HoldStep);
        }

        [Test]
        public void TokenPositionMirrorsXAndCountsSectors()
        {
            // Shrouded Hills, tile (90226, 84176): sector (1409, 1315), and x counts from the east edge.
            WmapView.TokenPosition(Map, 90226, 84176, out int x, out int y);
            Assert.AreEqual(591, x);
            Assert.AreEqual(1315, y);
        }

        [Test]
        public void TokenPositionFallsBackForAnEmptyLocation()
        {
            WmapView.TokenPosition(Map, 2000L * 64, 0, out int x, out int y);
            Assert.AreEqual(200, x, "x of 0 falls back to 200");
            Assert.AreEqual(180, y, "y of 0 falls back to 180");
        }

        [Test]
        public void ContinentPictureScalesToTheMap()
        {
            Assert.AreEqual(0, WmapView.ContinentToMap(0, Map));
            Assert.AreEqual(1002, WmapView.ContinentToMap(183, Map));
            Assert.AreEqual(1994, WmapView.ContinentToMap(364, Map));
            Assert.AreEqual(590 * 365 / Map, WmapView.MapToContinent(590, Map));
            Assert.AreEqual(1315 * 365 / Map, WmapView.MapToContinent(1315, Map));
            Assert.AreEqual(0, WmapView.MapToContinent(0, Map), "0 is taken as 1, which still lands on pixel 0");
            Assert.AreEqual(364, WmapView.MapToContinent(1999, Map));
        }

        [Test]
        public void HeldCursorScrollsWithinTwentyThreePixelsOfTheCanvasEdge()
        {
            int start = WmapView.CanvasX, size = WmapView.CanvasWidth;
            Assert.AreEqual(-1, WmapView.HoldDirection(start + 22, start, size));
            Assert.AreEqual(0, WmapView.HoldDirection(start + 23, start, size));
            Assert.AreEqual(0, WmapView.HoldDirection(start + size - 23, start, size));
            Assert.AreEqual(1, WmapView.HoldDirection(start + size - 22, start, size));
        }

        [Test]
        public void NavigateButtonHasADeadZone()
        {
            Assert.AreEqual(-1, WmapView.NavigateDirection(390, 391, 10));
            Assert.AreEqual(0, WmapView.NavigateDirection(391, 391, 10));
            Assert.AreEqual(0, WmapView.NavigateDirection(401, 391, 10));
            Assert.AreEqual(1, WmapView.NavigateDirection(402, 391, 10));
        }
    }
}
