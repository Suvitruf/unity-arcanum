using System.Collections.Generic;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The engine's sleep-talk filter (retail 0x4F6BB0, <c>mes/text_filter_sleep.mes</c>): letters
    /// turn into a running mumble, listed strings and everything that is not a letter come through.</summary>
    public sealed class SleepTalkFilterTests
    {
        private static SleepTalkFilter Filter(params string[] lines)
        {
            var entries = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < lines.Length; i++) entries.Add(new KeyValuePair<int, string>(i, lines[i]));
            return new SleepTalkFilter(new MesFile(entries));
        }

        [Test]
        public void LettersBecomeTheMumbleAndTheRestIsKept()
        {
            SleepTalkFilter filter = Filter("zZ");
            Assert.That(filter.Apply("#Walk"), Is.EqualTo("#zZzZ"), "the '#' survives, the order's word does not");
            Assert.That(filter.Apply("a, b!"), Is.EqualTo("z, Z!"), "the mumble carries on where it stopped");
        }

        [Test]
        public void ListedStringsComeThroughWhateverTheirCase()
        {
            SleepTalkFilter filter = Filter("z", "mmm", "zzz");
            Assert.That(filter.Apply("Mmm no"), Is.EqualTo("Mmm zz"));
        }

        [Test]
        public void TheListStopsAtTheFirstMissingNumber()
        {
            var filter = new SleepTalkFilter(new MesFile(new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(0, "z"),
                new KeyValuePair<int, string>(1, "ab"),
                new KeyValuePair<int, string>(3, "cd"),
            }));
            Assert.That(filter.Apply("abcd"), Is.EqualTo("abzz"));
        }

        [Test]
        public void WithoutTheFileNothingIsChanged()
        {
            Assert.That(new SleepTalkFilter(null).Apply("#Walk"), Is.EqualTo("#Walk"));
        }
    }
}
