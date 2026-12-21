using NUnit.Framework;
using UnityEngine;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using Arcanum.Formats.Text;
using System.Collections.Generic;

namespace Arcanum.Formats.Tests
{
    /// <summary>The effect system: stat/maxHp/resistance/AC modifiers aggregate into the adjustment layers,
    /// recompute derived pools, clamp the living, and expire on a timer.</summary>
    public class EffectsTests
    {
        private static NpcCharacter MakeNpc(out GameObject go)
        {
            go = new GameObject("effect-target");
            var body = go.AddComponent<WorldObject>();
            return new NpcCharacter(body, CritterStats.Default(), 0); // STR/CON/WP/DEX 8 → MaxHp 30
        }

        private static Effect ParsedEffect(string text)
        {
            var mes = new MesFile(new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(51, text) });
            return RaceStatsResolver.BuildEffect(mes, 51, "Magick", EffectCause.Spell, 0f);
        }

        [Test]
        public void SpellModifiers_PercentagesStackBeforeAdditionsAndBounds()
        {
            var npc = new NpcCharacter(null, CritterStats.Default(), 0);
            npc.Effects.Add(ParsedEffect("wp -50%, wp +3, speed -50%"));
            Assert.AreEqual(7, npc.Stats.Effective(Stat.Willpower)); // 8/2 +3, not (8+3)/2
            Assert.AreEqual(4, CombatStats.Speed(npc));
            npc.Effects.Add(ParsedEffect("wp +25%, speed +100%"));
            Assert.AreEqual(9, npc.Stats.Effective(Stat.Willpower)); // 8*75% +3
            Assert.AreEqual(12, CombatStats.Speed(npc)); // additive percentage sum +50%
            npc.Effects.Add(ParsedEffect("wp min 12, wp max 10"));
            Assert.AreEqual(10, npc.Stats.Effective(Stat.Willpower)); // upper bound applied last
        }

        [Test]
        public void BodySpells_ApplyResistanceFloorsAndDamageBonusCeilings()
        {
            var npc = MakeNpc(out var go);
            npc.Stats.SetBase(Stat.Strength, 18);
            npc.Effects.Add(ParsedEffect("resistdamage min 95, resistfire +7, resistpoison min 95, damage max 0"));
            Assert.AreEqual(95, CombatStats.Resistance(npc, 0));
            Assert.AreEqual(7, CombatStats.Resistance(npc, 1));
            Assert.AreEqual(95, CombatStats.Resistance(npc, 3));
            Assert.AreEqual(0, CombatStats.DamageBonus(npc));
            npc.Effects.Add(ParsedEffect("resistdamage min 50, resistdamage +10"));
            Assert.AreEqual(95, CombatStats.Resistance(npc, 0)); // floor, not an additive95
            Object.DestroyImmediate(go);
        }

        [Test]
        public void DetectTraps_MinimumSkillUsesNativeLevelAndGoverningStatCap()
        {
            var npc = new NpcCharacter(null, CritterStats.Default(), 0);
            npc.Effects.Add(ParsedEffect("spottrap min 20"));
            Assert.AreEqual(7, Advancement.SkillLevel(npc, BasicSkill.SpotTrap)); // PE8 cap
            npc.Stats.SetBase(Stat.Perception, 20);
            Assert.AreEqual(20, Advancement.SkillLevel(npc, BasicSkill.SpotTrap));
            Assert.AreEqual(0, npc.Skills.Basic(BasicSkill.SpotTrap));
        }

        [Test]
        public void ParsedEffects_ApplyArmorAndPoolModifiersAndUndoOnRemoval()
        {
            var npc = MakeNpc(out var go);
            Effect effect = ParsedEffect("ac +10, maxhps +50%, maxfatigue +5");
            npc.Effects.Add(effect);
            Assert.AreEqual(8, CombatStats.ArmorClass(npc));
            Assert.AreEqual(45, npc.Stats.MaxHp);
            Assert.AreEqual(35, npc.Stats.MaxFatigue);
            npc.Effects.Remove(effect);
            Assert.AreEqual(30, npc.Stats.MaxHp);
            Assert.AreEqual(30, npc.Stats.MaxFatigue);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void PoisonDamage_AddsSeverityWithoutImmediateHpDamageOrXp()
        {
            var npc = MakeNpc(out var go);
            int before = npc.Stats.HpDamage;
            CombatStats.ApplyDamage(npc, new[] { 0, 50, 0, 0, 0 }, ignoreResistance: true);
            Assert.AreEqual(50, npc.Stats.PoisonLevel);
            Assert.AreEqual(before, npc.Stats.HpDamage);
            Assert.AreEqual(15f, npc.Stats.PoisonDamageSeconds);
            Assert.AreEqual(120f, npc.Stats.PoisonRecoverySeconds);
            Object.DestroyImmediate(go);
        }

        [TestCase(199, 1)]
        [TestCase(200, 2)]
        [TestCase(549, 2)]
        [TestCase(550, 3)]
        public void PoisonTicks_UseRetailThresholdsAndKeepTheirCadence(int severity, int damage)
        {
            var npc = new NpcCharacter(null, CritterStats.Default(), 0);
            npc.Stats.PoisonLevel = severity;
            Assert.AreEqual(0, PoisonEffects.Tick(npc, 14f));
            Assert.AreEqual(damage, PoisonEffects.Tick(npc, 1f));
            Assert.AreEqual(damage, npc.Stats.HpDamage);
            Assert.AreEqual(15f, npc.Stats.PoisonDamageSeconds);
        }

        [Test]
        public void PoisonRecovery_CuresSeverityAtTwoMinutesAndPenalizesPhysicalStats()
        {
            var npc = new NpcCharacter(null, CritterStats.Default(), 0);
            npc.Stats.PoisonLevel = 100;
            Assert.AreEqual(7, npc.Stats.Effective(Stat.Strength));
            Assert.AreEqual(7, npc.Stats.Effective(Stat.Dexterity));
            PoisonEffects.Tick(npc, 120f);
            Assert.AreEqual(92, npc.Stats.PoisonLevel);
            Assert.AreEqual(8, npc.Stats.Effective(Stat.Strength));
            Assert.AreEqual(8, npc.Stats.HpDamage);
            Assert.AreEqual(120f, npc.Stats.PoisonRecoverySeconds);
        }

        [Test]
        public void Poison_RespectsUndeadMechanicalAndExtraordinaryConstitutionImmunity()
        {
            var npc = MakeNpc(out var go);
            foreach (int flag in new[] { WorldObject.OcfUndead, WorldObject.OcfMechanical })
            {
                npc.Body.CritterFlags = flag;
                CombatStats.ApplyDamage(npc, new[] { 0, 50, 0, 0, 0 }, ignoreResistance: true);
                Assert.AreEqual(0, npc.Stats.PoisonLevel);
            }
            npc.Body.CritterFlags = 0;
            npc.Stats.SetBase(Stat.Constitution, 20);
            npc.Stats.PoisonLevel = 500;
            Assert.AreEqual(0, npc.Stats.PoisonLevel);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void StatEffect_RaisesMaxHp_AndRemovingRestoresIt()
        {
            var npc = MakeNpc(out var go);
            Assert.AreEqual(30, npc.Stats.MaxHp);

            var buff = Effect.StatMod("Bull's Strength", Stat.Strength, 5);
            npc.Effects.Add(buff);
            Assert.AreEqual(13, npc.Stats.Effective(Stat.Strength));
            Assert.AreEqual(40, npc.Stats.MaxHp); // +2·5

            npc.Effects.Remove(buff);
            Assert.AreEqual(8, npc.Stats.Effective(Stat.Strength));
            Assert.AreEqual(30, npc.Stats.MaxHp);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void SkillEffect_RaisesEffectiveSkill_AndRemovingRestoresIt()
        {
            var npc = MakeNpc(out var go);
            npc.Skills.SetBasic(BasicSkill.Heal, 4);
            Assert.AreEqual(16, npc.Skills.BasicLevel(BasicSkill.Heal)); // four levels a point

            var deltas = new int[CritterSkills.BasicCount];
            deltas[(int)BasicSkill.Heal] = 3;
            var buff = new Effect { Name = "Healer", Cause = EffectCause.Race, BasicSkillDeltas = deltas };
            npc.Effects.Add(buff);
            Assert.AreEqual(19, npc.Skills.BasicLevel(BasicSkill.Heal)); // the effect adds LEVELS (0x4C5F1E)
            Assert.AreEqual(4, npc.Skills.Basic(BasicSkill.Heal));          // base unchanged

            npc.Effects.Remove(buff);
            Assert.AreEqual(16, npc.Skills.BasicLevel(BasicSkill.Heal)); // adjustment cleared
            Object.DestroyImmediate(go);
        }

        [Test]
        public void RemovingStatEffect_WhileWounded_DoesNotKill()
        {
            var npc = MakeNpc(out var go);
            var buff = Effect.StatMod("+CON ring", Stat.Strength, 5, EffectCause.Item);
            npc.Effects.Add(buff);          // MaxHp 40
            npc.Stats.HpDamage = 39;        // 1 HP

            npc.Effects.Remove(buff);       // MaxHp back to 30 → would be −9 HP

            Assert.AreEqual(1, npc.Stats.Hp); // clamped alive, not dead
            Object.DestroyImmediate(go);
        }

        [Test]
        public void MaxHpDelta_AndResistance_AndAc_Aggregate()
        {
            var npc = MakeNpc(out var go);
            npc.Effects.Add(new Effect { Name = "Vigor", MaxHpDelta = 20 });
            npc.Effects.Add(new Effect { Name = "Fire Shield", ResistDeltas = new[] { 0, 30, 0, 0, 0 } }); // FIRE = res index 1
            npc.Effects.Add(new Effect { Name = "Shield", AcDelta = 10 });

            Assert.AreEqual(50, npc.Stats.MaxHp);              // 30 + 20
            Assert.AreEqual(30, CombatStats.Resistance(npc, 1)); // FIRE resistance from the effect
            Assert.AreEqual(8, CombatStats.ArmorClass(npc));    // DEX adj(−2) + AcDelta(10)
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Tick_ExpiresTimedEffect()
        {
            var npc = MakeNpc(out var go);
            npc.Effects.Add(Effect.StatMod("Haste", Stat.Strength, 5, EffectCause.Spell, duration: 5f));
            Assert.AreEqual(40, npc.Stats.MaxHp);

            npc.Effects.Tick(3f);
            Assert.AreEqual(40, npc.Stats.MaxHp); // still active (2s left)

            npc.Effects.Tick(3f);
            Assert.AreEqual(30, npc.Stats.MaxHp); // expired → restored
            Assert.AreEqual(0, npc.Effects.Active.Count);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Aptitude_ConvertsStackedPointEffectsBeforeRounding_AndPreservesBase()
        {
            var npc = new NpcCharacter(null, CritterStats.Default(), 0) { MagickAptitudeBase = 7 };
            var first = new Effect { TechPointsDelta = 1 };
            var second = new Effect { TechPointsDelta = 1 };
            npc.Effects.Add(first);
            npc.Effects.Add(second);
            Assert.AreEqual(-4, npc.MagickAptitude); // 7 + (-55 * 2) / 10; not 7 - 5 - 5

            npc.Effects.Add(new Effect { AptitudeDelta = -3 });
            Assert.AreEqual(-7, npc.MagickAptitude);
            npc.Effects.Remove(first);
            Assert.AreEqual(-1, npc.MagickAptitude); // 7 - 5 - 3
            Assert.AreEqual(7, npc.MagickAptitudeBase);
        }

        [Test]
        public void Aptitude_RaceReplacementAndBackgroundRemoval_RecomputeFromRemainingEffects()
        {
            var npc = new NpcCharacter(null, CritterStats.Default(), 0);
            var raceSource = new object();
            var backgroundSource = new object();
            npc.Effects.Add(new Effect { Cause = EffectCause.Race, Source = raceSource, TechPointsDelta = 3 });
            npc.Effects.Add(new Effect { Cause = EffectCause.Background, Source = backgroundSource, TechPointsDelta = 2 });
            Assert.AreEqual(-27, npc.MagickAptitude);

            npc.Effects.RemoveBySource(raceSource);
            npc.Effects.Add(new Effect { Cause = EffectCause.Race, Source = raceSource, MagickPointsDelta = 3 });
            Assert.AreEqual(4, npc.MagickAptitude); // elf + Magick Allergy: (150 - 110) / 10
            npc.Effects.RemoveBySource(backgroundSource);
            Assert.AreEqual(15, npc.MagickAptitude);
        }

        [Test]
        public void Aptitude_TimedEffectExpires_WithoutChangingPurchasedPoints()
        {
            var npc = new NpcCharacter(null, CritterStats.Default(), 0);
            npc.Spells.Learn(SpellLibrary.MinorHealing);
            npc.TechDegrees[0] = 1;
            npc.Effects.Add(new Effect { AptitudeDelta = -20, Duration = 2f });
            Assert.AreEqual(-20, npc.MagickAptitude); // (50 - 55) / 10 truncates to zero

            npc.Effects.Tick(2f);
            Assert.AreEqual(0, npc.MagickAptitude);
            Assert.AreEqual(1, npc.Spells.Known.Count);
            Assert.AreEqual(1, npc.TechPointsSpent);
        }

        [TestCase(-5, 0, 0)]
        [TestCase(0, -5, 0)]
        [TestCase(211, 205, -77)]
        [TestCase(210, 211, -100)]
        public void Aptitude_ClampsEffectivePointStatsBeforeConversion(int magickPoints, int techPoints, int expected)
        {
            var npc = new NpcCharacter(null, CritterStats.Default(), 0);
            npc.Effects.Add(new Effect { MagickPointsDelta = magickPoints, TechPointsDelta = techPoints });
            Assert.AreEqual(expected, npc.MagickAptitude);
        }

        [TestCase(150, -60, 90)]
        [TestCase(-150, 60, -90)]
        [TestCase(95, 20, 100)]
        [TestCase(-95, -20, -100)]
        public void Aptitude_ClampsOnlyAfterApplyingDirectEffects(int baseAptitude, int effectAptitude, int expected)
        {
            var npc = new NpcCharacter(null, CritterStats.Default(), 0) { MagickAptitudeBase = baseAptitude };
            npc.Effects.Add(new Effect { AptitudeDelta = effectAptitude });
            Assert.AreEqual(expected, npc.MagickAptitude);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OpposingModifiersApplyTheDamageFloorAtEachRemoval(bool expire)
        {
            NpcCharacter actor = MakeNpc(out GameObject go);
            try
            {
                var source = new object();
                int max = actor.Stats.MaxHp;
                actor.Effects.Add(Effect.StatMod("first", Stat.Strength, 2, duration: 1, source: source));
                actor.Effects.Add(Effect.StatMod("second", Stat.Strength, -2, duration: 1, source: source));
                Assert.Zero(actor.Stats.HpDamage);
                if (expire) actor.Effects.Tick(1);
                else Assert.AreEqual(2, actor.Effects.RemoveBySource(source));
                Assert.AreEqual(max, actor.Stats.MaxHp);
                Assert.AreEqual(4, actor.Stats.HpDamage);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void AnEffectMovesTheCeilingAndNotWhatTheCritterHas()
        {
            // effect_add / effect_remove_internal (effect.c:517-532, :709-724): the change of the
            // maximum is added to the damage, so the current figure stays; the damage never goes
            // below zero.
            var critter = new NpcCharacter(null, CritterStats.Default(), 0);
            critter.Stats.HpDamage = 10;
            critter.Stats.FatigueDamage = 3;
            int hp = critter.Stats.Hp, fatigue = critter.Stats.Fatigue, maxHp = critter.Stats.MaxHp;

            Effect strength = Effect.StatMod("Strength", Stat.Strength, 2);
            critter.Effects.Add(strength);
            Assert.That(critter.Stats.MaxHp, Is.EqualTo(maxHp + 4));
            Assert.That(critter.Stats.Hp, Is.EqualTo(hp), "a bonus heals nothing");
            Assert.That(critter.Stats.HpDamage, Is.EqualTo(14));

            critter.Effects.Remove(strength);
            Assert.That(critter.Stats.Hp, Is.EqualTo(hp), "and its end takes nothing");
            Assert.That(critter.Stats.HpDamage, Is.EqualTo(10));

            // A penalty lowers the ceiling only; with less damage than the change, the damage ends at 0.
            critter.Stats.HpDamage = 2;
            Effect weakness = Effect.StatMod("Weakness", Stat.Strength, -2);
            critter.Effects.Add(weakness);
            Assert.That(critter.Stats.HpDamage, Is.Zero);
            Assert.That(critter.Stats.Hp, Is.EqualTo(maxHp - 4));
            critter.Effects.Remove(weakness);
            Assert.That(critter.Stats.HpDamage, Is.EqualTo(4), "the engine's own arithmetic: the lost ceiling comes back as damage");

            // Willpower moves both pools.
            critter.Stats.HpDamage = 5;
            int hpNow = critter.Stats.Hp;
            Effect will = Effect.StatMod("Will", Stat.Willpower, 3);
            critter.Effects.Add(will);
            Assert.That(critter.Stats.Hp, Is.EqualTo(hpNow));
            Assert.That(critter.Stats.Fatigue, Is.EqualTo(fatigue));
            critter.Effects.RemoveBySource(null); // nothing bound to no source goes
            critter.Effects.Remove(will);
            Assert.That(critter.Stats.Fatigue, Is.EqualTo(fatigue));
        }

        [Test]
        public void WhileACritterIsPutTogetherTheDamageIsNotMoved()
        {
            // Built from its object or loaded from a save, a critter's list is read, not added to.
            var critter = new NpcCharacter(null, CritterStats.Default(), 0);
            critter.Stats.HpDamage = 10;
            int maxHp = critter.Stats.MaxHp;
            using (critter.Effects.Rebuilding())
                critter.Effects.Add(Effect.StatMod("Class", Stat.Strength, 2, EffectCause.Class));
            Assert.That(critter.Stats.MaxHp, Is.EqualTo(maxHp + 4));
            Assert.That(critter.Stats.HpDamage, Is.EqualTo(10));

            critter.Effects.Add(Effect.StatMod("Potion", Stat.Strength, 1));
            Assert.That(critter.Stats.HpDamage, Is.EqualTo(12), "the scope has ended");
        }
    }
}
