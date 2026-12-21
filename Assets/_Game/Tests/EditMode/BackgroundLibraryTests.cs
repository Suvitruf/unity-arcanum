using System.Collections.Generic;
using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Character;

namespace Arcanum.Formats.Tests
{
    /// <summary>Background parse: 10-key blocks (desc-id/effect/conditions/money), name/body from gameback.mes,
    /// and race/gender legality (conditions contain <c>&lt;race&gt;&lt;gender&gt;</c> or "ANY").</summary>
    public class BackgroundLibraryTests
    {
        private static MesFile Mes(params (int k, string v)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach (var (k, v) in entries) list.Add(new KeyValuePair<int, string>(k, v));
            return new MesFile(list);
        }

        [Test]
        public void Parses_Blocks_And_Legality()
        {
            // block 5 (keys 50..53): desc-id 100, effect 70, conditions ANY, gold 50.
            // block 6 (keys 60..63): half-ogre only.
            var bg = Mes((50, "100"), (51, "70"), (52, "ANY"), (53, "50"),
                         (60, "101"), (61, "74"), (62, "HGM HGF"), (63, "0"));
            var desc = Mes((100, "Sickly\nYou are frail."), (101, "Frankenstein Monster\nStitched together."));
            var lib = new BackgroundLibrary(bg, desc);

            Assert.AreEqual(2, lib.All.Count);

            BackgroundLibrary.Background sickly = lib.All[0];
            Assert.AreEqual("Sickly", sickly.Name);
            Assert.AreEqual("You are frail.", sickly.Body);
            Assert.AreEqual(70, sickly.EffectNum);
            Assert.AreEqual(50, sickly.Gold);
            Assert.IsTrue(sickly.IsLegalFor(Race.Human, female: false)); // ANY

            BackgroundLibrary.Background frank = lib.All[1];
            Assert.AreEqual("Frankenstein Monster", frank.Name);
            Assert.IsTrue(frank.IsLegalFor(Race.HalfOgre, female: true));  // HGF
            Assert.IsFalse(frank.IsLegalFor(Race.Human, female: false));   // not HU*
        }

        [Test]
        public void StartingItemsKeepRepeatedBasicPrototypeNumbers()
        {
            var lib = new BackgroundLibrary(Mes((710, "1071"), (714, "6083 7039\t7039 7039 7039 7039")), null);
            CollectionAssert.AreEqual(new[] { 6083, 7039, 7039, 7039, 7039, 7039 }, lib.Find(71).Items);
        }

        [Test]
        public void Empty_Conditions_Are_Legal_For_All()
        {
            var lib = new BackgroundLibrary(Mes((50, "100"), (52, "")), Mes((100, "Plain\nNothing special.")));
            Assert.AreEqual(1, lib.All.Count);
            Assert.IsTrue(lib.All[0].IsLegalFor(Race.Dwarf, female: true));
        }

        [TestCase("NPC")]
        [TestCase("400")]
        [TestCase("UNKNOWN")]
        public void UnmatchedConditionsAreUnavailableToPlayers(string condition)
        {
            var lib = new BackgroundLibrary(Mes((20, "100"), (22, condition)), Mes((100, "Blacksmith\nClang.")));
            Assert.AreEqual(100, lib.Find(2).DescriptionId);
            Assert.IsFalse(lib.Find(2).IsLegalFor(Race.Human, false));
        }

        [TestCase(false, "HUM DWM ELM HEM GNM HAM HOM HGM")]
        [TestCase(true, "HUF ELF HEF HOF")]
        public void CreationIdentitiesWrapInBothDirections(bool female, string choices)
        {
            Race race = Race.Human;
            foreach (string expected in choices.Split(' '))
            {
                Assert.AreEqual(expected, CharacterIdentity.Code(race, female));
                Race next = CharacterIdentity.Cycle(race, female, 1);
                Assert.AreEqual(race, CharacterIdentity.Cycle(next, female, -1));
                race = next;
            }
            Assert.AreEqual(Race.Human, race);
        }

        [Test]
        public void PortraitSelectionHandlesGapsAndClearsEmptyResults()
        {
            var catalog = new PortraitCatalog(Mes((1003, "Hum3"), (1001, "HUM1"), (1, "HUMbad")),
                Mes((999, "hUm"), (1, "HUMuser"), (7, "NPC"), (1001, "bad")));
            var ids = new List<int>();
            catalog.Select(Race.Human, false, ids);
            CollectionAssert.AreEqual(new[] { 1001, 1003, 1, 999 }, ids);
            Assert.AreEqual("hum1", catalog.Name(1001));
            catalog.Select(Race.Dwarf, false, ids);
            Assert.IsEmpty(ids);
            new PortraitCatalog(null, Mes((2, "ANY"))).Select(Race.Elf, true, ids);
            CollectionAssert.AreEqual(new[] { 2 }, ids);
        }
    }
}
