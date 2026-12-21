using System.Collections.Generic;
using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Character;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the race-modifier parse: effect.mes key 64+race, `&lt;stat-code&gt; &lt;value&gt;` pairs,
    /// merged or separate signs, with non-stat change groups (skills/resistances) skipped.</summary>
    public class RaceStatsResolverTests
    {
        private static MesFile Mes(params (int k, string v)[] entries)
        {
            var list = new List<KeyValuePair<int, string>>();
            foreach (var (k, v) in entries) list.Add(new KeyValuePair<int, string>(k, v));
            return new MesFile(list);
        }

        [Test]
        public void Parses_Stat_Pairs_For_Each_Race()
        {
            // 64 = EFFECT_RACE_SPECIFIC; Dwarf = race 1 → key 65, Elf = race 2 → key 66.
            var r = new RaceStatsResolver(Mes(
                (65, "st 1, cn 1, dx -1, be -1"),  // dwarf
                (66, "st -1 dx +1 be +1")));        // elf (merged signs, space-separated)

            CollectionAssert.AreEqual(new[] { 1, -1, 1, -1, 0, 0, 0, 0 }, r.Deltas(Race.Dwarf));
            CollectionAssert.AreEqual(new[] { -1, 1, 0, 1, 0, 0, 0, 0 }, r.Deltas(Race.Elf));
        }

        [Test]
        public void Skips_NonStat_Change_Groups()
        {
            // A skill ("firearms 5") between stats must not desync the stat pairing.
            var r = new RaceStatsResolver(Mes((65, "st 2 firearms 5 cn 1")));
            CollectionAssert.AreEqual(new[] { 2, 0, 1, 0, 0, 0, 0, 0 }, r.Deltas(Race.Dwarf));
        }

        [Test]
        public void MissingEntry_IsAllZero()
        {
            var r = new RaceStatsResolver(Mes((65, "st 1")));
            CollectionAssert.AreEqual(new[] { 0, 0, 0, 0, 0, 0, 0, 0 }, r.Deltas(Race.Human)); // no key 64
        }

        [Test]
        public void Parses_Resistances_And_Aptitude()
        {
            var r = new RaceStatsResolver(Mes((65, "cn 1, resistpoison 20, aptitude -10")));
            Assert.AreEqual(1, r.Deltas(Race.Dwarf)[2]);                                  // cn = stat index 2
            CollectionAssert.AreEqual(new[] { 0, 0, 0, 20, 0 }, r.ResistDeltas(Race.Dwarf)); // poison = resist index 3
            Assert.AreEqual(-10, r.Aptitude(Race.Dwarf));
        }

        [Test]
        public void Parses_Basic_And_Tech_Skills()
        {
            var r = new RaceStatsResolver(Mes((65, "heal 5, picklock 10, st 1")));
            Assert.AreEqual(5, r.BasicSkillDeltas(Race.Dwarf)[(int)BasicSkill.Heal]);
            Assert.AreEqual(10, r.TechSkillDeltas(Race.Dwarf)[(int)TechSkill.PickLocks]);
            Assert.AreEqual(1, r.Deltas(Race.Dwarf)[0]); // a stat between/after skills still parses
        }

        [Test]
        public void Parses_Shipped_Race_Point_Modifiers()
        {
            var r = new RaceStatsResolver(Mes(
                (65, "st +1, cn +1, ch -1, dx -1, repair +2, firearms +2, picklock +2, armtrap +2, techpts +3, age +80"),
                (66, "wp +1, dx +1, be +1, cn -2, st -1, repair -2, firearms -2, picklock -2, armtrap -2, magicpts +3, age +180"),
                (67, "dx +1, be +1, cn -1, repair -1, firearms -1, picklock -1, armtrap -1, magicpts +1, age +15")));

            Assert.AreEqual(3, r.TechPoints(Race.Dwarf));
            Assert.AreEqual(3, r.MagickPoints(Race.Elf));
            Assert.AreEqual(1, r.MagickPoints(Race.HalfElf));
            Assert.AreEqual(0, r.Aptitude(Race.Dwarf)); // point modifiers are not direct aptitude deltas
        }

        [TestCase("aptitude -5", 0, 0, -5)]
        [TestCase("magicpts +1", 1, 0, 0)]
        [TestCase("techpts +2", 0, 2, 0)]
        [TestCase("MAGICPTS + 3, techpts - 2, aptitude +5", 3, -2, 5)]
        public void BuildEffect_Preserves_Aptitude_Only_And_Point_Only_Entries(
            string text, int magickPoints, int techPoints, int aptitude)
        {
            Effect e = RaceStatsResolver.BuildEffect(Mes((345, text)), 345, "Background", EffectCause.Background, 0f);

            Assert.IsNotNull(e);
            Assert.AreEqual(magickPoints, e.MagickPointsDelta);
            Assert.AreEqual(techPoints, e.TechPointsDelta);
            Assert.AreEqual(aptitude, e.AptitudeDelta);
            Assert.AreEqual(EffectCause.Background, e.Cause);
        }

        [Test]
        public void BuildEffect_From_AnyEntry_OrNull()
        {
            var effects = Mes((70, "st 2, resistfire 25, dodge 4"));
            Effect e = RaceStatsResolver.BuildEffect(effects, 70, "Bless", EffectCause.Spell, 30f);
            Assert.IsNotNull(e);
            Assert.AreEqual(2, e.StatDeltas[0]);                            // st
            Assert.AreEqual(25, e.ResistDeltas[1]);                         // fire
            Assert.AreEqual(4, e.BasicSkillDeltas[(int)BasicSkill.Dodge]);
            Assert.AreEqual(30f, e.Duration);
            Assert.AreEqual(EffectCause.Spell, e.Cause);

            Assert.IsNull(RaceStatsResolver.BuildEffect(effects, 99, "x", EffectCause.Spell, 30f)); // empty → null
        }
    }

    /// <summary>Race-adjusted stat caps, ported from stat.c stat_level_max (default 20).</summary>
    public class RaceCapsTests
    {
        [Test]
        public void Caps_Match_Engine()
        {
            Assert.AreEqual(20, RaceCaps.MaxStat(Race.Human, Stat.Strength));     // baseline
            Assert.AreEqual(21, RaceCaps.MaxStat(Race.Dwarf, Stat.Strength));
            Assert.AreEqual(21, RaceCaps.MaxStat(Race.Dwarf, Stat.Constitution));
            Assert.AreEqual(20, RaceCaps.MaxStat(Race.Dwarf, Stat.Dexterity));    // uncapped stat → default
            Assert.AreEqual(24, RaceCaps.MaxStat(Race.HalfOgre, Stat.Strength));
            Assert.AreEqual(22, RaceCaps.MaxStat(Race.Halfling, Stat.Dexterity));
            Assert.AreEqual(21, RaceCaps.MaxStat(Race.Elf, Stat.Willpower));
        }
    }
}
