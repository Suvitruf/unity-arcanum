using System.Collections.Generic;
using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Inventories rolled from <c>rules/InvenSource.mes</c>: the engine's generator
    /// (random.c 0x4CEF00/0x4CEF50), its tokenizer of a set's line (invensource.c 0x4BF7B0), and the
    /// order the rolls are made in (item.c 0x463E20).</summary>
    public sealed class StockRollTests
    {
        // Set 6 of the shipped file — the junk dealer of Shrouded Hills.
        private const string JunkDealer = "Junk Dealer: 500,3000 80,15208 20,15167 85,15141 20,6175 50,15142 50,15143 40,15178 "
            + "70,15148 70,15154 70,15101 70,15091 70,15082 50,15082 40,6050 70,15083 50,15083 70,6047 70,15103 70,15105 70,15107 "
            + "70,15069 70,15078 70,15115 40,6056 40,6082 70,15118 70,15119 40,6080 70,15077 70,15086 70,15125 70,15087 70,15126 "
            + "70,15075 40,6066 40,6072 40,6075, 40,15183";

        [Test]
        public void TheGeneratorHandsOutTheEnginesFifteenBits()
        {
            var random = new EngineRandom(12345);
            CollectionAssert.AreEqual(new[] { 14620, 15482, 3138, 2322, 30641 },
                new[] { random.Next(), random.Next(), random.Next(), random.Next(), random.Next() });
        }

        [Test]
        public void ARangeWiderThanFifteenBitsIsNotCovered()
        {
            // "12 to 24 hours" in milliseconds: 12 hours and at most 32.767 seconds.
            var random = new EngineRandom(12345);
            Assert.AreEqual(43214620, random.Between(43200000, 86400000));
            for (int i = 0; i < 200; i++)
                Assert.That(random.Between(43200000, 86400000), Is.InRange(43200000, 43232767));
        }

        [Test]
        public void EqualEndsDrawNothingAndSwappedEndsAreSwappedBack()
        {
            var random = new EngineRandom(7);
            var untouched = new EngineRandom(7);
            Assert.AreEqual(0, random.Between(0, 0));
            Assert.AreEqual(untouched.Next(), random.Next(), "no number was drawn for the equal ends");
            Assert.That(random.Between(100, 1), Is.InRange(1, 100));
        }

        [Test]
        public void ALineIsReadAsTheEngineReadsIt()
        {
            InvenSourceSet set = InvenSourceTable.Parse(6, JunkDealer);
            Assert.AreEqual("Junk Dealer", set.Name);
            Assert.AreEqual((500, 3000), (set.MinCoins, set.MaxCoins));
            Assert.AreEqual(38, set.Items.Count, "the comma after 6075 does not swallow the last entry");
            Assert.AreEqual((40, 6075), set.Items[36]);
            Assert.AreEqual((40, 15183), set.Items[37]);

            // A blank after the comma, and a number without its comma: both are in the shipped file.
            set = InvenSourceTable.Parse(12, "Smith: 0,0 80, 6167 100,10140 10141 100,7038");
            CollectionAssert.AreEqual(new[] { (80, 6167), (100, 10140), (10141, 7038) }, set.Items);

            // A pair cut short empties the whole set.
            set = InvenSourceTable.Parse(1, "Broken: 10,20 50,6000 70");
            Assert.AreEqual(0, set.Items.Count);
            Assert.AreEqual((0, 0), (set.MinCoins, set.MaxCoins));

            set = InvenSourceTable.Parse(2, "Loot: -50,100 30,8273");
            Assert.AreEqual((-50, 100), (set.MinCoins, set.MaxCoins));
        }

        [Test]
        public void ASetIsRolledCoinsFirstThenOneRollPerEntryInOrder()
        {
            // The engine's sequence from seed 12345: 2615 coins and these twenty-two things.
            InvenSourceSet set = InvenSourceTable.Parse(6, JunkDealer);
            var random = new EngineRandom(12345);
            int coins = random.Between(set.MinCoins, set.MaxCoins);
            var made = new List<int>();
            foreach ((int rate, int proto) in set.Items)
                if (random.Between(1, 100) <= rate) made.Add(proto);

            Assert.AreEqual(2615, coins);
            CollectionAssert.AreEqual(new[]
            {
                15141, 15142, 15143, 15178, 15148, 15154, 15082, 15082, 6050, 6047, 15105, 15107, 15078, 15115, 15118, 15077,
                15086, 15125, 15087, 15126, 15075, 15183,
            }, made);
        }
    }
}
