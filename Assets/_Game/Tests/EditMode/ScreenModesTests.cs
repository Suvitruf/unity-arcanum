using System.Linq;
using Arcanum.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class ScreenModesTests
    {
        private static Vector2Int[] Sizes(params int[] numbers)
            => Enumerable.Range(0, numbers.Length / 2).Select(i => new Vector2Int(numbers[2 * i], numbers[2 * i + 1])).ToArray();

        [Test]
        public void AMacBookOffersItsProportionsAndHalfOfTheFullSize()
        {
            // What Unity lists on a 14" MacBook Pro; the modes 1.547 wide count the strip beside the notch.
            Vector2Int[] modes = Sizes(1728, 1117, 1920, 1200, 2336, 1460, 2336, 1510, 2560, 1600, 2624, 1640, 2624, 1696,
                2992, 1870, 2992, 1934, 3456, 2160, 3456, 2168);
            CollectionAssert.AreEqual(Sizes(3456, 2168, 2992, 1870, 2624, 1640, 2560, 1600, 2336, 1460, 1920, 1200, 1728, 1084),
                ScreenModes.Choices(modes, new Vector2Int(3456, 2168)));
        }

        [Test]
        public void ADisplayWithTheSameModeAtSeveralRatesOffersItOnce()
        {
            Vector2Int[] modes = Sizes(640, 480, 800, 600, 1024, 768, 1280, 720, 1280, 720, 1600, 900, 1920, 1080, 1920, 1080, 1920, 1080);
            CollectionAssert.AreEqual(Sizes(1920, 1080, 1600, 900, 1280, 720), ScreenModes.Choices(modes, new Vector2Int(1920, 1080)),
                "half of 1080 lines is less than the interface is laid out in");
        }

        [Test]
        public void WhatIsShownNowIsAlwaysAmongThem()
        {
            Vector2Int[] modes = Sizes(1920, 1080, 1280, 720);
            CollectionAssert.AreEqual(Sizes(1920, 1080, 1280, 720, 700, 500), ScreenModes.Choices(modes, new Vector2Int(700, 500)));
            CollectionAssert.AreEqual(Sizes(1600, 900), ScreenModes.Choices(new Vector2Int[0], new Vector2Int(1600, 900)));
        }
    }
}
