using Arcanum.Formats.World;
using Arcanum.Runtime.Saves;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class ViewZoomTests
    {
        [TestCase(-2, 1f / 3f)]
        [TestCase(-1, 0.5f)]
        [TestCase(0, 1f)]
        [TestCase(1, 2f)]
        [TestCase(3, 4f)]
        public void ALevelIsAWholeNumberOfPixels(int level, float scale)
        {
            Assert.AreEqual(scale, ViewZoom.Scale(level), 1e-6f);
            Assert.AreEqual(level, ViewZoom.LevelOf(scale));
        }

        [Test]
        public void TheZoomIsOnUntilThePlayerSwitchesItOff()
        {
            Assert.IsTrue(JsonConvert.DeserializeObject<GameplaySettings>("{}").WorldViewZoom);
            string json = JsonConvert.SerializeObject(new GameplaySettings { WorldViewZoom = false });
            Assert.IsFalse(JsonConvert.DeserializeObject<GameplaySettings>(json).WorldViewZoom);
        }

        [TestCase(1.004f, 0)] // 1084 lines shown at the size of 1080
        [TestCase(0.996f, 0)]
        [TestCase(1.9f, 1)]
        [TestCase(0.45f, -1)]
        public void AScaleBetweenLevelsIsTheNearest(float scale, int level) => Assert.AreEqual(level, ViewZoom.LevelOf(scale));
    }
}
