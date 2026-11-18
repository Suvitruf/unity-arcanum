using System.Collections.Generic;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Parsing of rules/slide.mes (the gameslide.c slide table).</summary>
    public class SlideTableTests
    {
        private static MesFile Mes(params (int key, string value)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach ((int key, string value) in entries) list.Add(new KeyValuePair<int, string>(key, value));
            return new MesFile(list);
        }

        [Test]
        public void ParsesBmpAndMp3()
        {
            SlideTable t = SlideTable.Read(Mes(
                (0, "death.bmp DeathSound.mp3"),
                (5, "Bane.bmp v31_m.mp3")));

            Assert.That(t.Count, Is.EqualTo(2));
            Assert.That(t.Get(0).Bmp, Is.EqualTo("death.bmp"));
            Assert.That(t.Get(0).Mp3, Is.EqualTo("DeathSound.mp3"));
            Assert.That(t.Get(5).Bmp, Is.EqualTo("Bane.bmp"));
            Assert.That(t.Get(5).Mp3, Is.EqualTo("v31_m.mp3"));
        }

        [Test]
        public void MalformedEntryIsSkipped()
        {
            SlideTable t = SlideTable.Read(Mes((1, "onlyabmp.bmp"), (2, "ok.bmp ok.mp3")));
            Assert.That(t.Get(1), Is.Null);
            Assert.That(t.Get(2), Is.Not.Null);
        }

        [Test]
        public void NullMesYieldsEmptyTable()
        {
            SlideTable t = SlideTable.Read(null);
            Assert.That(t.Count, Is.EqualTo(0));
            Assert.That(t.Get(SlideTable.DefaultDeathSlide), Is.Null);
        }
    }
}
