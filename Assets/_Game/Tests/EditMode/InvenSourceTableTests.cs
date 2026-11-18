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
    }
}
