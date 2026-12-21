using System.Collections.Generic;
using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the crafting registry parse (schematic_ui.c model): 7 consecutive keys per
    /// schematic, alternative lists padded from the last value, and the tech-degree id math.</summary>
    public class SchematicTableTests
    {
        private static MesFile Mes(params (int key, string text)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach ((int key, string text) in entries) list.Add(new KeyValuePair<int, string>(key, text));
            return new MesFile(list);
        }

        [Test]
        public void Parses_SevenFieldBlocks()
        {
            // The real shape of Healing Salve (rules/schematic.mes 2000-2006).
            var table = SchematicTable.Read(
                Mes((2000, "10"), (2001, "11"), (2002, "532"),
                    (2003, "10061"), (2004, "10062"), (2005, "10059"), (2006, "5")),
                Mes((10, "Healing Salve"), (11, "A soothing balm.")));

            SchematicInfo s = table.Get(2000);
            Assert.AreEqual("Healing Salve", s.Name);
            Assert.AreEqual(532, s.ArtNum);
            Assert.AreEqual(5, s.Qty);
            Assert.IsFalse(s.IsTitlePage);
            // The file holds BASIC prototype numbers; the prototype id is that + 20 (proto.c sub_468860):
            // Ginka Root is basic prototype 10061 = 010081.pro, Healing Salve 10059 = 010079.pro.
            // A single alternative pads the remaining slots from the last value (schematic_ui.c:1052).
            CollectionAssert.AreEqual(new[] { 10081, 10081, 10081 }, s.Item1);
            CollectionAssert.AreEqual(new[] { 10082, 10082, 10082 }, s.Item2);
            CollectionAssert.AreEqual(new[] { 10079, 10079, 10079 }, s.Product);
        }

        [Test]
        public void AlternativeLists_KeepTheirOrder()
        {
            var table = SchematicTable.Read(
                Mes((4000, "0"), (4001, "1"), (4002, "1"),
                    (4003, "100 200"), (4004, "300"), (4005, "500 600"), (4006, "1")),
                Mes((0, "X"), (1, "Y")));
            SchematicInfo s = table.Get(4000);
            CollectionAssert.AreEqual(new[] { 120, 220, 220 }, s.Item1);
            CollectionAssert.AreEqual(new[] { 520, 620, 620 }, s.Product);
        }

        [Test]
        public void MalformedAlternative_PreservesParallelProductIndices()
        {
            var table = SchematicTable.Read(Mes((4000, "0"), (4003, "100   bad +300extra 400"),
                (4004, "101\t102 103"), (4005, "500 600 700")), null);
            SchematicInfo s = table.Get(4000);
            CollectionAssert.AreEqual(new[] { 120, 20, 320 }, s.Item1);
            CollectionAssert.AreEqual(new[] { 121, 123, 123 }, s.Item2);
            Assert.AreEqual(720, s.ProductFor(2, 1));
            Assert.AreEqual(620, s.ProductFor(0, 1));
        }

        [Test]
        public void TitlePages_AreKnownByTheirKey_NotByEmptyFields()
        {
            // The shipped title pages DO list components — the placeholder "Component 1/2" prototypes
            // (basic 15157/15158) — so only the key tells them from a recipe (schematic_ui.c:991).
            var table = SchematicTable.Read(
                Mes((6000, "5"), (6001, "6"), (6002, "400"), (6003, "15157"), (6004, "15158"), (6005, "10039"), (6006, "1"),
                    (6070, "5"), (6071, "6"), (6072, "400")),
                Mes((5, "Herbology"), (6, "The gentle art.")));
            Assert.IsTrue(table.Get(6000).IsTitlePage);
            Assert.IsTrue(table.Get(6070).IsTitlePage);
            CollectionAssert.AreEqual(new[] { 15177, 15177, 15177 }, table.Get(6000).Item1);
            Assert.AreEqual(6030, SchematicTable.TitlePage(3));
        }

        [Test]
        public void LearnedIdMath_MatchesTechSchematicGet()
        {
            // tech.c:450 returns 10 * degree + 200 * tech + 1990; no second discipline offset.
            Assert.AreEqual(2000, SchematicTable.LearnedSchematic(0, 1)); // herbology novice
            Assert.AreEqual(2060, SchematicTable.LearnedSchematic(0, 7)); // herbology doctorate
            Assert.AreEqual(3390, SchematicTable.LearnedSchematic(7, 0)); // engine's degree-zero boundary
            Assert.AreEqual(3400, SchematicTable.LearnedSchematic(7, 1)); // therapeutics novice
            Assert.AreEqual(3460, SchematicTable.LearnedSchematic(7, 7)); // therapeutics doctorate
            Assert.AreEqual(0, SchematicTable.TechFromLearned(2000));
            Assert.AreEqual(7, SchematicTable.TechFromLearned(3460));
        }
    }
}
