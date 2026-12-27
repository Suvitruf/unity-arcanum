using System.Linq;
using Arcanum.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Which window sizes the Display page offers.</summary>
    public sealed class DisplaySettingsTests
    {
        private static Resolution Mode(int width, int height, int hz) =>
            new Resolution { width = width, height = height, refreshRateRatio = new RefreshRate { numerator = (uint)hz, denominator = 1 } };

        [Test]
        public void ARefreshRateDoesNotRepeatASize()
        {
            var modes = new[] { Mode(1920, 1080, 60), Mode(1920, 1080, 144), Mode(1280, 720, 60) };
            var sizes = DisplaySettings.Choices(modes, new Vector2Int(1920, 1080));
            Assert.That(sizes, Is.EqualTo(new[] { new Vector2Int(1280, 720), new Vector2Int(1920, 1080) }));
        }

        [Test]
        public void ASizeTheDisplayDoesNotListStaysChoosable()
        {
            var sizes = DisplaySettings.Choices(new[] { Mode(1920, 1080, 60) }, new Vector2Int(1500, 900));
            Assert.That(sizes.First(), Is.EqualTo(new Vector2Int(1500, 900)));
            Assert.That(sizes, Has.Count.EqualTo(2));
        }

        [Test]
        public void SizesRunSmallestFirstAndEmptyOnesAreDropped()
        {
            var modes = new[] { Mode(2560, 1440, 60), Mode(800, 600, 60), Mode(1024, 768, 60), Mode(1024, 600, 60), Mode(0, 0, 0) };
            var sizes = DisplaySettings.Choices(modes, Vector2Int.zero);
            Assert.That(sizes.Select(DisplaySettings.Label),
                Is.EqualTo(new[] { "800 x 600", "1024 x 600", "1024 x 768", "2560 x 1440" }));
        }
    }
}
