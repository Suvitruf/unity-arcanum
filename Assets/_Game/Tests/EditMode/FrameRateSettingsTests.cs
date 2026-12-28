using Arcanum.Runtime.UI;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class FrameRateSettingsTests
    {
        [TestCase(-1, 120d, true)]
        [TestCase(60, 60d, true)]
        [TestCase(60, 59.94d, true)]
        [TestCase(60, 120d, false)]
        [TestCase(60, 75d, false)]
        [TestCase(30, 60d, false)]
        [TestCase(60, 0d, false)] // the system does not tell the rate
        public void ACapAsksForEveryRefreshOnlyAtTheRateOfTheDisplay(int cap, double refreshRate, bool expected)
            => Assert.AreEqual(expected, FrameRateSettings.IsEveryRefresh(cap, refreshRate));
    }
}
