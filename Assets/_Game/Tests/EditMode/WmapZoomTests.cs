using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class WmapZoomTests
    {
        private const int Map = 2000;

        private static float Factor(int level)
            => WmapZoom.Factor(level, WmapView.CanvasWidth, WmapView.CanvasHeight, Map, Map);

        [Test]
        public void LevelZeroIsTheEnginesView()
        {
            Assert.AreEqual(1f, Factor(0));
            Assert.AreEqual(WmapView.CanvasWidth, WmapZoom.ViewSpan(WmapView.CanvasWidth, 1f));
            Assert.AreEqual(WmapView.EdgeStep, WmapZoom.ScrollStep(WmapView.EdgeStep, 1f));
            Assert.AreEqual(9, WmapZoom.HitHalfSize(9, 1f));
        }

        [Test]
        public void EachLevelScalesByAQuarter()
        {
            Assert.AreEqual(1.25f, Factor(1), 1e-5f);
            Assert.AreEqual(0.8f, Factor(-1), 1e-5f);
            Assert.AreEqual(0.64f, Factor(-2), 1e-5f);
        }

        [Test]
        public void ZoomingInStopsAtTheLargestFactor()
        {
            Assert.AreEqual(WmapZoom.MaxFactor, Factor(WmapZoom.MaxLevel));
            Assert.AreEqual(WmapZoom.MaxFactor, Factor(WmapZoom.MaxLevel + 3));
        }

        [Test]
        public void ZoomingOutStopsWhenTheMapFillsTheView()
        {
            float smallest = Factor(WmapZoom.MinLevel);
            Assert.AreEqual(501f / Map, smallest, 1e-6f);
            Assert.AreEqual(Map, WmapZoom.ViewSpan(WmapView.CanvasWidth, smallest), "the whole width is in view");
            Assert.LessOrEqual(WmapZoom.ViewSpan(WmapView.CanvasHeight, smallest), Map);
        }

        [Test]
        public void AMapSmallerThanTheViewIsNeverShrunk()
        {
            Assert.AreEqual(1f, WmapZoom.Factor(-3, 501, 365, 300, 300));
        }

        [Test]
        public void TheWidestLevelIsTheLastOneThatChangesTheScale()
        {
            // 2000 px: only level -7 is held at the covering scale (1.25^-6 = 0.262 is still above 0.2505).
            Assert.AreEqual(-7, WmapZoom.WidestLevel(WmapView.CanvasWidth, WmapView.CanvasHeight, Map, Map));
            // 1000 px: the map covers the view at 0.501, which levels -7 to -4 all fall below.
            Assert.AreEqual(-4, WmapZoom.WidestLevel(WmapView.CanvasWidth, WmapView.CanvasHeight, 1000, 1000));
            Assert.AreEqual(WmapZoom.Factor(-7, 501, 365, 1000, 1000), WmapZoom.Factor(-4, 501, 365, 1000, 1000));
            Assert.Less(WmapZoom.Factor(-4, 501, 365, 1000, 1000), WmapZoom.Factor(-3, 501, 365, 1000, 1000));
            Assert.AreEqual(0, WmapZoom.WidestLevel(501, 365, 300, 300), "a map smaller than the view has no levels below 0");
        }

        [Test]
        public void ViewSpanRoundsUp()
        {
            Assert.AreEqual(251, WmapZoom.ViewSpan(501, 2f));
            Assert.AreEqual(627, WmapZoom.ViewSpan(501, 0.8f));
            Assert.AreEqual(250, WmapZoom.ViewSpan(500, 2f));
        }

        [Test]
        public void ScrollStepsKeepTheirPaceOnScreen()
        {
            Assert.AreEqual(20, WmapZoom.ScrollStep(40, 2f));
            Assert.AreEqual(-80, WmapZoom.ScrollStep(-40, 0.5f));
            Assert.AreEqual(0, WmapZoom.ScrollStep(0, 0.5f));
            Assert.AreEqual(1, WmapZoom.ScrollStep(1, 3f), "a step never rounds away");
        }

        [Test]
        public void HitBoxesKeepTheirSizeOnScreen()
        {
            Assert.AreEqual(18, WmapZoom.HitHalfSize(9, 0.5f));
            Assert.AreEqual(3, WmapZoom.HitHalfSize(9, 3f));
            Assert.AreEqual(1, WmapZoom.HitHalfSize(1, 3f), "a box never rounds away");
        }
    }
}
