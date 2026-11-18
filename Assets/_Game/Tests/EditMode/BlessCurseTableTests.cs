using System.Collections.Generic;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Parsing of mes/gamebless.mes / gamecurse.mes (ports bless.c/curse.c bless_copy_field).</summary>
    public class BlessCurseTableTests
    {
        private static MesFile Mes(params (int key, string value)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach ((int key, string value) in entries) list.Add(new KeyValuePair<int, string>(key, value));
            return new MesFile(list);
        }

        [Test]
        public void ParsesBanksOfTen()
        {
            BlessCurseTable t = BlessCurseTable.Read(Mes(
                (520, "For helping Madame Toussaude, you received a gypsy blessing."),
                (521, "115"),
                (522, "You feel a slight tingle."),
                (1000, "You have received a Blessing!")));

            BlessCurseEntry e = t.Get(52);
            Assert.That(e, Is.Not.Null);
            Assert.That(e.LogEntry, Does.StartWith("For helping"));
            Assert.That(e.EffectNum, Is.EqualTo(115));
            Assert.That(e.ActivateMessage, Is.EqualTo("You feel a slight tingle."));
            Assert.That(t.GenericMessage, Is.EqualTo("You have received a Blessing!"));
        }

        [Test]
        public void MissingActivateMessageIsOptional()
        {
            BlessCurseTable t = BlessCurseTable.Read(Mes((500, "Blessing of Imineemee"), (501, "4")));
            Assert.That(t.Get(50).EffectNum, Is.EqualTo(4));
            Assert.That(t.Get(50).ActivateMessage, Is.Null);
        }

        [Test]
        public void PlaceholderEffectParsesToZero()
        {
            // The shipped gamecurse.mes has "USE THIS CURSE!" stubs with effect "XXX" — tolerated as 0.
            BlessCurseTable t = BlessCurseTable.Read(Mes((520, "USE THIS CURSE!"), (521, "XXX")));
            Assert.That(t.Get(52).EffectNum, Is.EqualTo(0));
        }

        [Test]
        public void IdsBelowFiftyAreReserved()
        {
            // Engine bless_copy_field bails on bless < 50 — the low band never resolves.
            BlessCurseTable t = BlessCurseTable.Read(Mes((490, "reserved"), (491, "7")));
            Assert.That(t.Get(49), Is.Null);
        }

        [Test]
        public void NullMesYieldsEmptyTable()
        {
            BlessCurseTable t = BlessCurseTable.Read(null);
            Assert.That(t.Get(50), Is.Null);
            Assert.That(t.GenericMessage, Is.Null);
        }
    }
}
