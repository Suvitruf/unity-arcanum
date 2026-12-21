using System.Collections.Generic;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>rules/InvenSource.mes parsing (invensource.c parse_invensource_entry).</summary>
    public class InvenSourceTableTests
    {
        [Test]
        public void ParsesCoinsAndItems()
        {
            var mes = new MesFile(new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(1, "General Store Rural: 500,1500 100,7038 10,11141  2,11068"),
                new KeyValuePair<int, string>(0, "Reserved: 1,1 100,1"),
            });
            InvenSourceTable t = InvenSourceTable.Read(mes);

            InvenSourceSet s = t.Get(1);
            Assert.That(s, Is.Not.Null);
            Assert.That(s.Name, Is.EqualTo("General Store Rural"));
            Assert.That(s.MinCoins, Is.EqualTo(500));
            Assert.That(s.MaxCoins, Is.EqualTo(1500));
            Assert.That(s.Items, Has.Count.EqualTo(3));
            Assert.That(s.Items[0], Is.EqualTo((100, 7038)));
            Assert.That(s.Items[2], Is.EqualTo((2, 11068))); // double spaces tolerated
            Assert.That(t.Get(0), Is.Null); // list zero is reserved
        }

        [Test]
        public void BuyLists_NameWhatTheKeeperBuys_AllOrNothing()
        {
            InvenSourceTable t = InvenSourceTable.Read(MesReader.Read(Latin1(
                "{1}{Store: 1,2 100,7038}\n{2}{Junk: 1,2 100,7038}\n{3}{Guard: 1,2 100,7038}\n{4}{Inn: 1,2 100,7038}\n")));
            // The shipped file writes the set's name between the two braced fields.
            t.ReadBuyLists(MesReader.Read(Latin1(
                "{1}General Store:{8279 15160  6029}\n{2}Junk Dealer:{all}\n{3}Guard:{}\n")));

            Assert.That(t.Get(1).BuysPrototype(6029), Is.True);
            Assert.That(t.Get(1).BuysPrototype(15160), Is.True);
            Assert.That(t.Get(1).BuysPrototype(6030), Is.False);
            Assert.That(t.Get(2).BuysAll, Is.True);
            Assert.That(t.Get(2).BuysPrototype(1), Is.True);
            Assert.That(t.Get(3).BuysPrototype(6029), Is.False, "an empty entry buys nothing");
            Assert.That(t.Get(4).BuysPrototype(6029), Is.False, "no entry buys nothing");
        }

        private static byte[] Latin1(string text) => System.Text.Encoding.GetEncoding(28591).GetBytes(text);
    }
}
