using NUnit.Framework;
using UnityEngine;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;

namespace Arcanum.Formats.Tests
{
    /// <summary>Spell casting — the engine pipeline: fatigue cost with overexert (down to −15, sub_450420),
    /// aptitude-scaled amounts (Dmg_Flags: Scaled — no roll), resistance/saving throws (sub_4537B0: full
    /// fizzle vs partial damage reduction), EFFECT payloads applied Count× , and maintained spells (upkeep,
    /// Intelligence/4 slots, effects lifting when the maintenance ends).</summary>
    public class CastingTests
    {
        // Deterministic dice: always returns `v` (clamped into the requested range).
        private sealed class FixedRandom : System.Random
        {
            private readonly int _v;
            public FixedRandom(int v) { _v = v; }
            public override int Next(int minValue, int maxValue) => Mathf.Clamp(_v, minValue, maxValue - 1);
        }

        [SetUp]
        public void SetUp()
        {
            Casting.Rng = new FixedRandom(1);
            Casting.Maintenance = new SpellMaintenance();
            // EFFECT components resolve to a +1 STR modifier per application (stand-in for effect.mes #161).
            Casting.EffectResolver = (spell, duration) =>
                Effect.StatMod(spell.Name, Stat.Strength, 1, EffectCause.Spell, duration);
        }

        [TearDown]
        public void TearDown()
        {
            Casting.Rng = new System.Random();
            Casting.Maintenance = null;
            Casting.EffectResolver = null;
        }

        private static NpcCharacter MakeNpc(out GameObject go, string name = "caster")
        {
            go = new GameObject(name); // Default(): MaxHp 30, MaxFatigue 30
            return new NpcCharacter(go.AddComponent<WorldObject>(), CritterStats.Default(), 0);
        }

        [Test]
        public void Cast_Heal_ScaledByAptitude_AndCostsFatigue()
        {
            var c = MakeNpc(out var go);
            c.Spells.Learn(SpellLibrary.MinorHealing);
            c.Stats.HpDamage = 20;
            int fa0 = c.Stats.Fatigue;

            c.MagickAptitudeBase = -5; // offset the learned spell's +5 so the effective aptitude is zero
            Assert.AreEqual(0, c.MagickAptitude);
            Assert.AreEqual(CastResult.Ok, Casting.Cast(c, SpellLibrary.MinorHealing, c).Result);
            Assert.AreEqual(15, c.Stats.HpDamage); // healed exactly 5
            Assert.AreEqual(fa0 - SpellLibrary.MinorHealing.FatigueCost, c.Stats.Fatigue);

            c.MagickAptitudeBase = 100; // Scaled ⇒ maximum
            Assert.AreEqual(CastResult.Ok, Casting.Cast(c, SpellLibrary.MinorHealing, c).Result);
            Assert.AreEqual(0, c.Stats.HpDamage); // healed 30 ≥ 15
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Cast_Damage_ScaledByAptitude()
        {
            var c = MakeNpc(out var go);
            c.Spells.Learn(SpellLibrary.Harm);
            c.MagickAptitudeBase = -5; // offset Harm's learned-spell contribution for the range minimum
            Assert.AreEqual(0, c.MagickAptitude);
            Assert.AreEqual(CastResult.Ok, Casting.Cast(c, SpellLibrary.Harm, c).Result);
            Assert.AreEqual(3, c.Stats.HpDamage); // Harm 3-40 Scaled at aptitude 0 ⇒ 3
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Cast_MaintainedBuff_AppliesEffectCountTimes_AndRegisters()
        {
            var c = MakeNpc(out var go);
            c.Spells.Learn(SpellLibrary.StrengthOfEarth);
            int hp0 = c.Stats.MaxHp;

            CastOutcome o = Casting.Cast(c, SpellLibrary.StrengthOfEarth, c);
            Assert.AreEqual(CastResult.Ok, o.Result);
            Assert.IsNotNull(o.Maintained);

            Assert.AreEqual(12, c.Stats.Effective(Stat.Strength)); // 8 + 4 (effect #161 × Count 4)
            Assert.AreEqual(hp0 + 8, c.Stats.MaxHp);               // +2 MaxHp per STR
            Assert.AreEqual(4, c.Effects.Active.Count);
            Assert.AreEqual(1, Casting.Maintenance.CountFor(c));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Maintenance_Upkeep_DrainsFatigue_AndEndsWhenBroke()
        {
            var c = MakeNpc(out var go);
            c.Spells.Learn(SpellLibrary.StrengthOfEarth);
            Casting.Cast(c, SpellLibrary.StrengthOfEarth, c);
            int fa0 = c.Stats.Fatigue;

            Casting.Maintenance.Tick(SpellLibrary.StrengthOfEarth.MaintainPeriod + 0.01f);
            Assert.AreEqual(fa0 - SpellLibrary.StrengthOfEarth.MaintainCost, c.Stats.Fatigue); // upkeep paid
            Assert.AreEqual(1, Casting.Maintenance.Active.Count);

            // Run the pool down past the overexert floor — the next tick can't pay, the spell ends.
            c.Stats.FatigueDamage = c.Stats.MaxFatigue + 15;
            Casting.Maintenance.Tick(SpellLibrary.StrengthOfEarth.MaintainPeriod + 0.01f);
            Assert.AreEqual(0, Casting.Maintenance.Active.Count);
            Assert.AreEqual(0, c.Effects.Active.Count);              // the buff lifted
            Assert.AreEqual(8, c.Stats.Effective(Stat.Strength));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Maintenance_End_RemovesEffects()
        {
            var c = MakeNpc(out var go);
            c.Spells.Learn(SpellLibrary.StrengthOfEarth);
            CastOutcome o = Casting.Cast(c, SpellLibrary.StrengthOfEarth, c);
            bool ended = false;
            o.Maintained.OnEnded += () => ended = true;

            Casting.Maintenance.End(o.Maintained);
            Assert.IsTrue(ended);
            Assert.AreEqual(0, c.Effects.Active.Count);
            Assert.AreEqual(8, c.Stats.Effective(Stat.Strength));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Maintenance_Slots_AreIntelligenceOver4()
        {
            var c = MakeNpc(out var go); // INT 8 ⇒ 2 slots
            var buff2 = new Spell { Id = 70, Name = "Buff2", MaintainCost = 1, MaintainPeriod = 10, Target = SpellTarget.Self };
            var buff3 = new Spell { Id = 71, Name = "Buff3", MaintainCost = 1, MaintainPeriod = 10, Target = SpellTarget.Self };
            c.Spells.Learn(SpellLibrary.StrengthOfEarth);
            c.Spells.Learn(buff2);
            c.Spells.Learn(buff3);

            Assert.AreEqual(CastResult.Ok, Casting.Cast(c, SpellLibrary.StrengthOfEarth, c).Result);
            Assert.AreEqual(CastResult.Ok, Casting.Cast(c, buff2, c).Result);
            Assert.AreEqual(CastResult.TooManyMaintained, Casting.Cast(c, buff3, c).Result);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Maintenance_Recast_WithoutNoStack_PreservesBothInstances()
        {
            var c = MakeNpc(out var go);
            c.Spells.Learn(SpellLibrary.StrengthOfEarth);

            CastOutcome first = Casting.Cast(c, SpellLibrary.StrengthOfEarth, c);
            bool firstEnded = false;
            first.Maintained.OnEnded += () => firstEnded = true;

            CastOutcome second = Casting.Cast(c, SpellLibrary.StrengthOfEarth, c);
            Assert.AreEqual(CastResult.Ok, second.Result);
            Assert.IsFalse(firstEnded); // maintenance alone does not imply the native No_Stack gate
            Assert.AreEqual(2, Casting.Maintenance.CountFor(c));
            Assert.AreEqual(8, c.Effects.Active.Count);
            Assert.AreEqual(16, c.Stats.Effective(Stat.Strength));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Cast_UnknownSpell_Fails()
        {
            var c = MakeNpc(out var go);
            Assert.AreEqual(CastResult.NotKnown, Casting.Cast(c, SpellLibrary.Harm, c).Result);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Cast_InstantOverexert_ChargesThenFails_UnlessMinus15FloorRejectsFirst()
        {
            var c = MakeNpc(out var go);
            c.Spells.Learn(SpellLibrary.Harm); // cost 5

            // Instantaneous spells that land below zero fail after charging (magictech.c:1655-1658).
            c.Stats.FatigueDamage = c.Stats.MaxFatigue - 1; // conscious at1; 1−5 = −4 passes the resource floor
            Assert.AreEqual(CastResult.NotEnoughFatigue, Casting.Cast(c, SpellLibrary.Harm, c).Result);
            Assert.AreEqual(-4, c.Stats.Fatigue);
            Assert.AreEqual(0, c.Stats.HpDamage); // no spell payload when the charged cast fails

            c.Stats.FatigueDamage = c.Stats.MaxFatigue + 10; // fatigue −10 → −15 would be reached ⇒ blocked
            Assert.IsFalse(SpellResources.Pay(c, SpellLibrary.Harm, SpellLibrary.Harm.FatigueCost));
            Assert.AreEqual(-10, c.Stats.Fatigue); // rejected before charging (magictech.c:1645)

            c.Stats.FatigueDamage = c.Stats.MaxFatigue + 9; // −14 passes the floor, but instant spells still fail
            Assert.IsFalse(SpellResources.Pay(c, SpellLibrary.Harm, SpellLibrary.Harm.FatigueCost));
            Assert.AreEqual(-14, c.Stats.Fatigue);
            Assert.AreEqual(0, c.Stats.HpDamage);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Resistance_PartialResist_ReducesDamage()
        {
            var caster = MakeNpc(out var go1);
            var target = MakeNpc(out var go2, "target");
            target.Body.Resistances = new[] { 0, 0, 0, 0, 100 }; // RESISTANCE_TYPE_MAGIC = 100%
            caster.Spells.Learn(SpellLibrary.Harm);
            caster.MagickAptitudeBase = 100; // Harm would deal 40

            Casting.Rng = new FixedRandom(10); // d100 = 10 < 100 ⇒ partial resist of 90%
            Assert.AreEqual(CastResult.Ok, Casting.Cast(caster, SpellLibrary.Harm, target).Result);
            Assert.AreEqual(4, target.Stats.HpDamage); // 40 − 90% (36) = 4
            Object.DestroyImmediate(go1);
            Object.DestroyImmediate(go2);
        }

        [Test]
        public void Resistance_NonDamaging_NoSave_FizzlesOutright()
        {
            var caster = MakeNpc(out var go1);
            var target = MakeNpc(out var go2, "target");
            target.Body.Resistances = new[] { 0, 0, 0, 0, 100 };
            var curse = new Spell { Id = 72, Name = "Curse", EffectNum = 1, Target = SpellTarget.Other };
            caster.Spells.Learn(curse);

            Casting.Rng = new FixedRandom(10); // 10 < 100 and no saving-throw stat ⇒ 100% failure
            Assert.AreEqual(CastResult.Resisted, Casting.Cast(caster, curse, target).Result);
            Assert.AreEqual(0, target.Effects.Active.Count);
            Object.DestroyImmediate(go1);
            Object.DestroyImmediate(go2);
        }

        [Test]
        public void Resistance_SelfCast_NeverResists()
        {
            var c = MakeNpc(out var go);
            c.Body.Resistances = new[] { 0, 0, 0, 0, 100 };
            c.Spells.Learn(SpellLibrary.MinorHealing);
            c.Stats.HpDamage = 10;
            Casting.Rng = new FixedRandom(10);
            Assert.AreEqual(CastResult.Ok, Casting.Cast(c, SpellLibrary.MinorHealing, c).Result);
            Object.DestroyImmediate(go);
        }

        // A local buff spell so the tests never mutate the shared SpellLibrary fixtures.
        private static Spell Buff(int cost, int maintainPeriod = 0, int maintainCost = 0) => new Spell
        {
            Id = 70,
            Name = "TestBuff",
            College = MagickCollege.Earth,
            Level = 1,
            FatigueCost = cost,
            EffectNum = 161,
            EffectCount = 1,
            MaintainPeriod = maintainPeriod,
            MaintainCost = maintainCost,
            DurationPeriod = maintainPeriod > 0 ? 0 : 60, // maintained OR a 60s duration spell
        };

        [Test]
        public void Overexert_DurationSpellCastsIntoTheRed_ButFloorsAtMinus15()
        {
            // A duration spell may leave fatigue negative, down to −14 (engine sub_450420, magictech.c:1645).
            var c = MakeNpc(out var go); // MaxFatigue 30
            Spell buff = Buff(cost: 10);
            c.Spells.Learn(buff);

            c.Stats.FatigueDamage = c.Stats.MaxFatigue - buff.FatigueCost + 5; // current = cost − 5 → ends at −5
            Assert.AreEqual(CastResult.Ok, Casting.Cast(c, buff, c).Result);
            Assert.AreEqual(-5, c.Stats.Fatigue); // negative pool — overexerted

            // A cast that would land at ≤ −15 is refused outright (nothing charged).
            c.Stats.FatigueDamage = c.Stats.MaxFatigue + 15 - buff.FatigueCost; // would end exactly at −15
            int before = c.Stats.FatigueDamage;
            Assert.IsFalse(SpellResources.Pay(c, buff, buff.FatigueCost));
            Assert.AreEqual(before, c.Stats.FatigueDamage); // refused up front — nothing spent
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Overexert_MaintainedSpellFailsBelowZero_ButChargesTheFatigue()
        {
            // A maintained spell that leaves fatigue < 0 fails AFTER charging (magictech.c:1653-1658).
            var c = MakeNpc(out var go);
            Spell buff = Buff(cost: 10, maintainPeriod: 10, maintainCost: 1);
            c.Spells.Learn(buff);

            c.Stats.FatigueDamage = c.Stats.MaxFatigue - buff.FatigueCost + 5; // ends at −5
            int damBefore = c.Stats.FatigueDamage;
            Assert.AreEqual(CastResult.NotEnoughFatigue, Casting.Cast(c, buff, c).Result);
            Assert.AreEqual(damBefore + buff.FatigueCost, c.Stats.FatigueDamage); // the cost is spent anyway
            Object.DestroyImmediate(go);
        }

        [Test]
        public void MaintenanceUpkeep_KnockoutDropsEveryMaintainedSpell()
        {
            var c = MakeNpc(out var go);
            Spell buff = Buff(cost: 5, maintainPeriod: 5, maintainCost: 4);
            c.Spells.Learn(buff);
            Assert.AreEqual(CastResult.Ok, Casting.Cast(c, buff, c).Result);
            Assert.AreEqual(1, Casting.Maintenance.Active.Count);

            // Drain to the brink: the next upkeep tick pushes fatigue to ≤ 0 → unconscious → everything ends.
            c.Stats.FatigueDamage = c.Stats.MaxFatigue - buff.MaintainCost;
            Casting.Maintenance.Tick(5f);
            Casting.Maintenance.Tick(0.002f); // queued interruption
            Assert.AreEqual(0, Casting.Maintenance.Active.Count);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void ExactZeroCastPaysAndAppliesBeginBeforeItsQueuedInterruption()
        {
            NpcCharacter c = MakeNpc(out GameObject go);
            try
            {
                Spell buff = Buff(5, 10, 1);
                c.Spells.Learn(buff);
                c.Stats.FatigueDamage = c.Stats.MaxFatigue - 5;
                CastOutcome outcome = Casting.Cast(c, buff, c);
                Assert.AreEqual(CastResult.Ok, outcome.Result);
                Assert.AreEqual(0, c.Stats.Fatigue);
                Assert.AreEqual(9, c.Stats.Effective(Stat.Strength));
                Assert.IsFalse(outcome.Instance.Ended);
                Casting.Maintenance.Tick(1f / 8000f);
                Assert.IsTrue(outcome.Instance.Ended);
                Assert.AreEqual(8, c.Stats.Effective(Stat.Strength));
                Assert.AreEqual(0, c.Stats.Fatigue);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ExactZeroInstantHealKeepsTheHealing()
        {
            NpcCharacter c = MakeNpc(out GameObject go);
            try
            {
                Spell heal = SpellLibrary.MinorHealing;
                c.Spells.Learn(heal);
                c.Stats.HpDamage = 15;
                c.Stats.FatigueDamage = c.Stats.MaxFatigue - heal.FatigueCost;
                Assert.IsTrue(Casting.Cast(c, heal, c).Ok);
                Casting.Maintenance.Tick(0.01f);
                Assert.Less(c.Stats.HpDamage, 15);
                Assert.AreEqual(0, c.Stats.Fatigue);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void KnockoutLeavesTechItemAndAnonymousSourcesAlone()
        {
            NpcCharacter c = MakeNpc(out GameObject go);
            var item = new GameObject("item");
            try
            {
                Spell tech = Buff(0, 10);
                tech.IsTech = true;
                Spell triggered = Buff(0);
                triggered.ItemTriggers = 1;
                SpellMaintenance runs = Casting.Maintenance;
                MaintainedSpell machine = runs.Add(c, c, tech);
                MaintainedSpell worn = runs.Add(c, c, Buff(0, 10), item.AddComponent<WorldObject>());
                MaintainedSpell trigger = runs.Add(c, c, triggered);
                MaintainedSpell anonymous = Casting.BeginPaidCast(c, Buff(0), c, options: CastOptions.AnonymousSource);
                MaintainedSpell own = runs.Add(c, c, Buff(0));
                c.Stats.FatigueDamage = c.Stats.MaxFatigue;
                runs.Tick(0.01f);
                Assert.IsTrue(own.Ended);
                Assert.IsFalse(machine.Ended || worn.Ended || trigger.Ended || anonymous.Ended);
            }
            finally
            {
                Object.DestroyImmediate(item);
                Object.DestroyImmediate(go);
            }
        }

        [TestCase(9, true)]
        [TestCase(10, true)]
        [TestCase(11, false)]
        public void ClockJumpOrdersUpkeepAndRecoveryByDeadline(int period, bool interrupted)
        {
            NpcCharacter c = MakeNpc(out GameObject go);
            try
            {
                var sim = go.AddComponent<WorldSimulation>();
                sim.Maintenance = Casting.Maintenance;
                sim.Register(c);
                c.Stats.FatigueDamage = c.Stats.MaxFatigue - 1;
                MaintainedSpell run = sim.Maintenance.Add(c, c, Buff(0, period, 1));
                sim.ClockJumped(96);
                Assert.AreEqual(3, c.Stats.Fatigue);
                sim.Step(0.01f);
                Assert.AreEqual(interrupted, run.Ended);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void UpkeepDuringJumpDoesNotReceiveRecoveryForTheTimeBeforeItsFirstDebit()
        {
            NpcCharacter c = MakeNpc(out GameObject go);
            try
            {
                var sim = go.AddComponent<WorldSimulation>();
                sim.Maintenance = Casting.Maintenance;
                sim.Register(c);
                sim.Maintenance.Add(c, c, Buff(0, 10, 1));
                sim.ClockJumped(3600);
                Assert.AreEqual(1, c.Stats.FatigueDamage);
                Assert.AreEqual(80f, c.Stats.FatigueRecoverySeconds);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void Unconscious_FatigueAtZero_ExceptUndead()
        {
            var c = MakeNpc(out var go);
            c.Stats.FatigueDamage = c.Stats.MaxFatigue; // fatigue exactly 0
            Assert.IsTrue(Arcanum.Runtime.Combat.CombatStats.IsUnconscious(c));

            c.Body.CritterFlags |= WorldObject.OcfUndead; // the undead have no fatigue to lose
            Assert.IsFalse(Arcanum.Runtime.Combat.CombatStats.IsUnconscious(c));
            Object.DestroyImmediate(go);
        }
    }
}
