using Arcanum.Formats.Art;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class MissileArtTests
    {
        private const uint Arrow = 0x40000000, Dagger = 0x60000000;

        // On the screen a tile is 40 pixels wide to its corner and 20 high.
        [TestCase(-1, -1, 0, TestName = "Up")]
        [TestCase(-1, 1, 8, TestName = "To the right")]
        [TestCase(1, 1, 16, TestName = "Down")]
        [TestCase(1, -1, 24, TestName = "To the left")]
        [TestCase(-1, 0, 5, TestName = "Along the x axis of the map, back")]
        [TestCase(0, 1, 10)]
        [TestCase(1, 0, 21)]
        [TestCase(0, -1, 26)]
        [TestCase(-9, 8, 7, TestName = "A little above the right")]
        [TestCase(0, 0, 0, TestName = "Nowhere")]
        public void OneOf32Directions(int dx, int dy, int direction) => Assert.AreEqual(direction, MissileArt.Direction(dx, dy));

        [TestCase(0, 0x40000000u)]
        [TestCase(7, 0x40003800u)]
        [TestCase(8, 0x40080000u)]
        [TestCase(21, 0x40102800u)]
        [TestCase(31, 0x40183800u)]
        public void FourArtsOfEightRotations(int direction, uint turned)
        {
            Assert.AreEqual(turned, MissileArt.Turn(Arrow, direction));
            Assert.AreEqual(Dagger, MissileArt.Turn(Dagger, direction)); // an item
        }
    }
}
