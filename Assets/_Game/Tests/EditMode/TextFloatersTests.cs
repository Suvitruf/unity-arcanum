using System.Linq;
using Arcanum.Runtime.UI;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    public class TextFloatersTests
    {
        [Test]
        public void LinesOfOneBlowFollowEachOtherAndNeverOverlap()
        {
            var floaters = new TextFloaters();
            floaters.Add("Critical hit");
            floaters.Add("Stunned");
            floaters.Add("5 HT");
            Assert.That(floaters.All.Select(line => line.Offset), Is.EqualTo(new[] { 68, 85, 102 }));
            floaters.Rise(2);
            Assert.That(floaters.All.Select(line => line.Offset), Is.EqualTo(new[] { 65, 82, 99 }));
        }

        [Test]
        public void ALineEntersAtOnceWhenTheLastOneHasMadeRoom()
        {
            var floaters = new TextFloaters();
            floaters.Add("first");
            for (int i = 0; i < 5; i++) floaters.Rise(2); // 68 - 15 = 53
            Assert.AreEqual(70, floaters.Add("still behind it").Offset);
            floaters = new TextFloaters();
            floaters.Add("first");
            for (int i = 0; i < 6; i++) floaters.Rise(2); // 50, above the fourth line
            Assert.AreEqual(68, floaters.Add("free").Offset);
        }

        [Test]
        public void ALineIsClearestInTheMiddleAndGoneAtTheTop()
        {
            var floaters = new TextFloaters();
            TextFloaters.Line line = floaters.Add("line");
            Assert.AreEqual(1f / 26f, line.Opacity, 0.001f); // 85 - (68 + 8) = 9 of 8..34
            for (int i = 0; i < 12; i++) floaters.Rise(2); // 32
            Assert.AreEqual(1f, line.Opacity);
            for (int i = 0; i < 10; i++) floaters.Rise(2); // 2
            Assert.AreEqual(2f / 26f, line.Opacity, 0.001f);
            floaters.Rise(2);
            Assert.IsEmpty(floaters.All);
        }

        [Test]
        public void TheDyingSayOnlyWhatIsSeen()
        {
            var floaters = new TextFloaters();
            floaters.Add("seen");
            floaters.Add("waiting");
            floaters.Add("waiting too");
            floaters.DropWaiting();
            Assert.That(floaters.All.Select(line => line.Text), Is.EqualTo(new[] { "seen" }));
        }
    }
}
