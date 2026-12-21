using NUnit.Framework;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the tech-discipline port (tech.c): degree costs/INT gates (<c>tech_degree_inc</c>),
    /// the INT-reduced effective level (<c>tech_degree_level_get</c>), and the aptitude derivation
    /// (stat.c:604 — spells pull magick-wards, degrees tech-wards).</summary>
    public class TechDisciplineTests
    {
        private static NpcCharacter Critter(int intelligence, int points)
        {
            var go = new GameObject("tech_pc");
            var wo = go.AddComponent<WorldObject>();
            wo.Type = Formats.Objects.ObjectType.Npc;
            var statBase = new int[18];
            for (int i = 0; i < 8; i++) statBase[i] = 8;
            statBase[4] = intelligence; // STAT_INTELLIGENCE
            statBase[17] = 1;           // STAT_LEVEL
            var c = new NpcCharacter(wo, CritterStats.FromStatBase(statBase), 0) { UnspentPoints = points };
            return c;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
                if (go.name == "tech_pc") Object.DestroyImmediate(go);
        }

        [Test]
        public void RaiseDegree_GatesOnIntelligenceAndPoints()
        {
            NpcCharacter c = Critter(intelligence: 5, points: 3);
            Assert.IsTrue(Advancement.TryRaiseTechDegree(c, TechDiscipline.Herbology));  // Novice needs INT 5
            Assert.AreEqual(1, c.TechDegrees[0]);
            Assert.AreEqual(2, c.UnspentPoints);
            Assert.IsFalse(Advancement.CanRaiseTechDegree(c, TechDiscipline.Herbology)); // Assistant needs INT 8

            NpcCharacter smart = Critter(intelligence: 19, points: 0);
            Assert.IsFalse(Advancement.CanRaiseTechDegree(smart, TechDiscipline.Smithy)); // no points
        }

        [Test]
        public void TechLevel_DegradesWhenIntelligenceDrops()
        {
            NpcCharacter c = Critter(intelligence: 19, points: 7);
            for (int i = 0; i < 7; i++) Assert.IsTrue(Advancement.TryRaiseTechDegree(c, TechDiscipline.Electric));
            Assert.AreEqual(100, Advancement.TechLevelPct(c, TechDiscipline.Electric)); // Doctorate

            // Dumbed down to INT 11 (Associate's gate): the held Doctorate only works at Associate level.
            NpcCharacter dumb = Critter(intelligence: 11, points: 0);
            for (int i = 0; i < 7; i++) dumb.TechDegrees[(int)TechDiscipline.Electric] = 7;
            Assert.AreEqual(35, Advancement.TechLevelPct(dumb, TechDiscipline.Electric));
        }

        [Test]
        public void Aptitude_WalksWithPurchases()
        {
            NpcCharacter c = Critter(intelligence: 10, points: 4);
            c.MagickAptitudeBase = 5;
            Assert.AreEqual(5, c.MagickAptitude); // nothing bought

            Assert.IsTrue(Advancement.TryRaiseTechDegree(c, TechDiscipline.Herbology));
            Assert.IsTrue(Advancement.TryRaiseTechDegree(c, TechDiscipline.Herbology)); // 5 + (0 − 110)/10 = −6
            Assert.AreEqual(-6, c.MagickAptitude);

            Assert.IsTrue(Advancement.TryLearnSpell(c, SpellLibrary.Harm));
            Assert.IsTrue(Advancement.TryLearnSpell(c, SpellLibrary.MinorHealing)); // 5 + (100 − 110)/10 = 4
            Assert.AreEqual(4, c.MagickAptitude);
        }
    }
}
