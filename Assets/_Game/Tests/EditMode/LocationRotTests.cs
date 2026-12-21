using Arcanum.Runtime.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The facing a right click turns the player to — the engine's <c>location_rot</c>
    /// (0x4B8D50): the smaller delta is dropped when it is less than half the other.</summary>
    public sealed class LocationRotTests
    {
        // (-,-)=0, (-,0)=1, (-,+)=2, (0,+)=3, (+,+)=4, (+,0)=5, (+,-)=6, (0,-)=7
        [TestCase(-3, -3, 0)]
        [TestCase(-3, 0, 1)]
        [TestCase(-3, 3, 2)]
        [TestCase(0, 3, 3)]
        [TestCase(3, 3, 4)]
        [TestCase(3, 0, 5)]
        [TestCase(3, -3, 6)]
        [TestCase(0, -3, 7)]
        public void TheEightDirections(int dx, int dy, int expected)
            => Assert.That(IsoProjection.LocationRot(dx, dy), Is.EqualTo(expected));

        [TestCase(5, 2, 5, Description = "2*2 < 5: the smaller delta is dropped")]
        [TestCase(5, 3, 4, Description = "2*3 > 5: both count")]
        [TestCase(4, 2, 4, Description = "exactly half is not less than half")]
        [TestCase(-2, 5, 3)]
        [TestCase(-3, 5, 2)]
        [TestCase(1, -9, 7)]
        public void AShallowDirectionSnapsToTheAxis(int dx, int dy, int expected)
            => Assert.That(IsoProjection.LocationRot(dx, dy), Is.EqualTo(expected));

        [Test]
        public void TheSameTileGivesFive() => Assert.That(IsoProjection.LocationRot(0, 0), Is.EqualTo(5));
    }
}
