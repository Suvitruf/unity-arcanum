using Arcanum.Runtime.UI;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>intgame_refresh_experience_gauges's eleven-way split (retail 0x556C20): ten whole segments
    /// plus a fractional strip for whatever is left of the current tenth.</summary>
    public sealed class ExperienceGaugeBarTests
    {
        [TestCase(0, 0, 0f)]
        [TestCase(90, 0, 0.99f)]   // just short of the first segment: the strip alone carries the progress
        [TestCase(100, 1, 0.10f)]  // the first segment lights the instant its tenth is reached
        [TestCase(500, 5, 0.50f)]
        [TestCase(909, 9, 0.99f)]
        [TestCase(999, 10, 0.98f)] // the highest permille ProgressPermille returns before a level-up fires
        public void SplitsPermilleIntoSegmentsAndAPartialFill(int permille, int lit, float partialFill)
        {
            (int actualLit, float actualFill) = ExperienceGaugeBar.Split(permille);
            Assert.That(actualLit, Is.EqualTo(lit));
            Assert.That(actualFill, Is.EqualTo(partialFill).Within(0.0001f));
        }
    }
}
