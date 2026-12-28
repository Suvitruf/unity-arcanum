using System;
using Arcanum.Runtime.UI;
using NUnit.Framework;

namespace Arcanum.Tests.EditMode
{
    public sealed class ScreenBrightnessTests
    {
        [Test]
        public void TheLayersGiveTheLightOfTheOriginalsRamp()
        {
            Assert.AreEqual(0f, ScreenBrightness.Gain(0, 0));
            for (int level = 0; level <= ScreenBrightness.MaxLevel; level++)
            {
                double light = 1;
                for (int layer = 0; layer < 3; layer++) light *= 1 + ScreenBrightness.Gain(level, layer);
                // The ramp multiplies the values of the screen, the layers the light they stand for.
                Assert.AreEqual(1 + level * 0.1, Math.Pow(light, 1 / 2.2), 1e-4, $"mark {level}");
            }
        }
    }
}
