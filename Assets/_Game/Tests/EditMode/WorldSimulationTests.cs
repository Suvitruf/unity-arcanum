using NUnit.Framework;
using UnityEngine;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Dev;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;

namespace Arcanum.Formats.Tests
{
    /// <summary>The central driver expires timed effects and regenerates fatigue on individual deadlines
    /// for every registered critter.</summary>
    public class WorldSimulationTests
    {
        [Test]
        public void Step_ExpiresTimedEffect_AndRecoversFatigueAtHealRate()
        {
            var simGo = new GameObject("sim");
            var sim = simGo.AddComponent<WorldSimulation>();
            sim.HeartbeatInterval = 1f;

            var cGo = new GameObject("c");
            var c = new NpcCharacter(cGo.AddComponent<WorldObject>(), CritterStats.Default(), 0);
            c.Effects.Add(Effect.StatMod("buff", Stat.Strength, 5, EffectCause.Spell, duration: 2f));
            c.Stats.FatigueDamage = 10;
            sim.Register(c);

            Assert.AreEqual(40, c.Stats.MaxHp); // +5 STR buff active → 30 + 2·5

            sim.Step(1.5f); // buff still active (2s); fatigue recovery waits for the 10s mark
            Assert.AreEqual(1, c.Effects.Active.Count);
            Assert.AreEqual(40, c.Stats.MaxHp);
            Assert.AreEqual(10, c.Stats.FatigueDamage);

            sim.Step(1f); // total 2.5s ≥ 2s → buff expires
            Assert.AreEqual(0, c.Effects.Active.Count);
            Assert.AreEqual(30, c.Stats.MaxHp); // buff gone → back to base

            // The 10-second recovery tick (engine FATIGUE_EVENT_RECOVERY): heal_rate = (CON+1)/3 = 3 at
            // the default CON 8 — fatigue damage 10 → 7.
            for (int i = 0; i < 8; i++) sim.Step(1f); // total 10.5s — crosses the 10s mark once
            Assert.AreEqual(7, c.Stats.FatigueDamage);

            Object.DestroyImmediate(cGo);
            Object.DestroyImmediate(simGo);
        }

        [Test]
        public void FatigueRecoveryStartsAtEachDebitAndReadsTheModifiedRateWhenDue()
        {
            var go = new GameObject("sim");
            try
            {
                var sim = go.AddComponent<WorldSimulation>();
                var first = new PlayerCharacter(null, CritterStats.Default());
                var second = new PlayerCharacter(null, CritterStats.Default());
                sim.Register(first);
                sim.Register(second);
                first.Stats.FatigueDamage = 11;
                sim.Step(9.5f);
                second.Stats.FatigueDamage = 11;
                sim.Step(0.5f);
                Assert.AreEqual(8, first.Stats.FatigueDamage);
                Assert.AreEqual(11, second.Stats.FatigueDamage);
                second.Effects.Add(new Effect
                {
                    Modifiers = new[] { new EffectModifier { Attribute = "healrate", Operation = EffectOperation.Add, Value = 2 } },
                });
                sim.Step(9.5f);
                Assert.AreEqual(6, second.Stats.FatigueDamage);
                Assert.AreEqual(8, first.Stats.FatigueDamage);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void PendingRecoverySurvivesHealingAndReloadAndExpiresWhenFull()
        {
            var go = new GameObject("sim");
            try
            {
                var sim = go.AddComponent<WorldSimulation>();
                var pc = new PlayerCharacter(null, CritterStats.Default());
                sim.Register(pc);
                pc.Stats.FatigueDamage = 8;
                sim.ClockJumped(70);
                pc.Stats.FatigueDamage = 0;
                CritterStatusRecord saved = SpellSaveMapper.CaptureStatus(pc);
                Assert.AreEqual(10, saved.FatigueRecoveryRemaining);
                var loaded = new PlayerCharacter(null, CritterStats.Default());
                sim.Register(loaded);
                SpellSaveMapper.RestoreStatus(JsonConvert.DeserializeObject<CritterStatusRecord>(
                    JsonConvert.SerializeObject(saved)), loaded);
                Assert.IsTrue(saved.SameAs(SpellSaveMapper.CaptureStatus(loaded)));
                loaded.Stats.FatigueDamage = 11;
                sim.ClockJumped(9);
                Assert.AreEqual(11, loaded.Stats.FatigueDamage);
                Assert.IsFalse(saved.SameAs(SpellSaveMapper.CaptureStatus(loaded)));
                sim.Step(0.125f);
                Assert.AreEqual(8, loaded.Stats.FatigueDamage);
                Assert.AreEqual(-1f, pc.Stats.FatigueRecoverySeconds);
                Assert.AreEqual(80f, loaded.Stats.FatigueRecoverySeconds);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void LegacyDamageGetsOneDeadlineAndOverdueRecoveryIncludesTimeBeforeAJump()
        {
            var go = new GameObject("sim");
            try
            {
                var sim = go.AddComponent<WorldSimulation>();
                var pc = new PlayerCharacter(null, CritterStats.Default());
                sim.Register(pc);
                pc.Stats.FatigueDamage = 10;
                SpellSaveMapper.RestoreStatus(new CritterStatusRecord(), pc);
                Assert.AreEqual(80f, pc.Stats.FatigueRecoverySeconds);
                sim.ClockJumped(70);
                pc.Stats.FatigueDamage++;
                sim.ClockJumped(90);
                Assert.AreEqual(5, pc.Stats.FatigueDamage);
                Assert.AreEqual(80f, pc.Stats.FatigueRecoverySeconds);
                sim.ClockJumped(3600);
                Assert.AreEqual(0, pc.Stats.FatigueDamage);
                Assert.IsNull(SpellSaveMapper.CaptureStatus(pc).FatigueRecoveryRemaining);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void FatigueRecoverySkipsDeadCritters()
        {
            var simGo = new GameObject("sim");
            var sim = simGo.AddComponent<WorldSimulation>();
            sim.HeartbeatInterval = 1f;

            var cGo = new GameObject("c");
            var body = cGo.AddComponent<WorldObject>();
            body.IsDead = true;
            var c = new NpcCharacter(body, CritterStats.Default(), 0);
            c.Stats.FatigueDamage = 10;
            sim.Register(c);

            for (int i = 0; i < 12; i++) sim.Step(1f); // past the 10s recovery mark
            Assert.AreEqual(10, c.Stats.FatigueDamage); // corpses don't recover

            Object.DestroyImmediate(cGo);
            Object.DestroyImmediate(simGo);
        }

        [Test]
        public void Delay_FiresOnceAfterUnpausedSimTime()
        {
            var go = new GameObject("sim");
            var sim = go.AddComponent<WorldSimulation>();
            int fired = 0;
            sim.Delay(1f, () => fired++);

            sim.Step(0.5f);
            Assert.AreEqual(0, fired);
            sim.Step(0.6f);
            Assert.AreEqual(1, fired); // 1.1s total → fired
            sim.Step(5f);
            Assert.AreEqual(1, fired); // one-shot

            Object.DestroyImmediate(go);
        }

        [Test]
        public void Every_FiresRegisteredTaskOnInterval()
        {
            var go = new GameObject("sim");
            var sim = go.AddComponent<WorldSimulation>();
            int calls = 0;
            sim.Every(0.1f, () => calls++); // e.g. the object-heartbeat scan

            sim.Step(0.05f);            // < 0.1 → no fire
            Assert.AreEqual(0, calls);
            sim.Step(0.06f);            // 0.11 total → 1 fire
            Assert.AreEqual(1, calls);
            sim.Step(0.25f);            // accum 0.26 → 2 more fires
            Assert.AreEqual(3, calls);

            Object.DestroyImmediate(go);
        }

        [Test]
        public void Poison_UsesGameTimeAndFinalizesDeathOnce()
        {
            var go = new GameObject("sim");
            var sim = go.AddComponent<WorldSimulation>();
            var critter = new NpcCharacter(null, CritterStats.Default(), 0);
            critter.Stats.PoisonLevel = 50;
            critter.Stats.HpDamage = critter.Stats.MaxHp - 1;
            sim.Register(critter);
            int deaths = 0;
            sim.OnPoisonDeath = dead => { Assert.AreSame(critter, dead); deaths++; };
            sim.Step(1f);
            Assert.AreEqual(0, deaths);
            sim.Step(0.875f); // 15 game seconds at the native 8x clock.
            Assert.AreEqual(1, deaths);
            Assert.AreEqual(0, critter.Stats.Hp);
            sim.Step(2f);
            Assert.AreEqual(1, deaths);
            Object.DestroyImmediate(go);
        }

        // Everybody's death takes them off the list of the simulation, and a death script can put others on it.
        [TestCase(false)]
        [TestCase(true)]
        public void Poison_KillsSeveralAtOnceAndLeavesNobodyOut(bool jump)
        {
            var go = new GameObject("sim");
            var sim = go.AddComponent<WorldSimulation>();
            var poisoned = new System.Collections.Generic.List<Critter>();
            for (int i = 0; i < 4; i++)
            {
                var critter = new NpcCharacter(null, CritterStats.Default(), 0);
                critter.Stats.PoisonLevel = 50;
                critter.Stats.HpDamage = critter.Stats.MaxHp - 1;
                poisoned.Add(critter);
                sim.Register(critter);
            }

            var dead = new System.Collections.Generic.List<Critter>();
            sim.OnPoisonDeath = critter =>
            {
                dead.Add(critter);
                sim.Unregister(critter);
                sim.Register(new NpcCharacter(null, CritterStats.Default(), 0));
            };
            if (jump) sim.ClockJumped(3600);
            else sim.Step(2f);
            CollectionAssert.AreEquivalent(poisoned, dead);
            Assert.AreEqual(4, sim.Active.Count);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void ALoadIsWeighedAnewForTheBaseAndForEffectsButNotForPoison()
        {
            var go = new GameObject("sim");
            var body = new GameObject("body").AddComponent<WorldObject>();
            var sim = go.AddComponent<WorldSimulation>();
            var critter = new NpcCharacter(body, CritterStats.Default(), 0);
            sim.Register(critter);
            var before = new System.Collections.Generic.List<int>();
            sim.OnStrengthChanged = (_, strength) => before.Add(strength);
            int Strength() => critter.Stats.Effective(Stat.Strength);
            void Beat() => sim.Step(sim.HeartbeatInterval);
            int whole = Strength();
            Beat();
            Assert.IsEmpty(before, "the first look only takes note");

            critter.Stats.PoisonLevel = 250;
            Assert.AreEqual(whole - 2, Strength());
            Beat();
            Assert.IsEmpty(before, "poison weakens, and the engine does not weigh the load for it");

            critter.Effects.Add(Effect.StatMod("weak", Stat.Strength, -3, EffectCause.Spell, duration: 1000f));
            Beat();
            CollectionAssert.AreEqual(new[] { whole - 2 }, before, "the strength without the change, under the same poison");

            critter.Stats.SetBase(Stat.Strength, critter.Stats.Base(Stat.Strength) + 2);
            Beat();
            CollectionAssert.AreEqual(new[] { whole - 2, whole - 5 }, before);
            Beat();
            Assert.AreEqual(2, before.Count);
            Object.DestroyImmediate(body.gameObject);
            Object.DestroyImmediate(go);
        }

        // One of the world's timers that throws takes neither its own next turns nor those of the others.
        [Test]
        public void AFaultOfOneTimerLeavesTheOthersTheirTurn()
        {
            var go = new GameObject("sim");
            try
            {
                var sim = go.AddComponent<WorldSimulation>();
                int broken = 0, tasks = 0, delays = 0, weighed = 0;
                sim.Every(1f, () => { broken++; throw new System.InvalidOperationException("the task"); });
                sim.Every(1f, () => tasks++);
                sim.Delay(0.5f, () => delays++);
                sim.Delay(0.5f, () => throw new System.InvalidOperationException("the delay"));
                sim.Delay(0.5f, () => delays++);
                var first = new PlayerCharacter(null, CritterStats.Default());
                var second = new PlayerCharacter(null, CritterStats.Default());
                sim.Register(first);
                sim.Register(second);
                sim.HeartbeatInterval = 1f;
                sim.OnStrengthChanged = (critter, before) =>
                {
                    weighed++;
                    if (critter == first) throw new System.InvalidOperationException("the load");
                };
                sim.Step(1f);
                first.Stats.SetBase(Stat.Strength, 12);
                second.Stats.SetBase(Stat.Strength, 12);
                sim.Step(1f);
                sim.Step(1f);
                Assert.AreEqual((3, 3, 2, 2), (broken, tasks, delays, weighed));
            }
            finally { Object.DestroyImmediate(go); }
            Told("the task");
            Told("the delay");
            Told("the load");
        }

        [Test]
        public void ADeathByPoisonThatThrowsLeavesTheOthersTheirs()
        {
            var go = new GameObject("sim");
            try
            {
                var sim = go.AddComponent<WorldSimulation>();
                var dead = new System.Collections.Generic.List<Critter>();
                sim.OnPoisonDeath = critter =>
                {
                    dead.Add(critter);
                    throw new System.InvalidOperationException("the death");
                };
                for (int i = 0; i < 2; i++)
                {
                    var critter = new NpcCharacter(null, CritterStats.Default(), 0);
                    critter.Stats.PoisonLevel = 50;
                    critter.Stats.HpDamage = critter.Stats.MaxHp - 1;
                    sim.Register(critter);
                }

                sim.Step(2f);
                Assert.AreEqual(2, dead.Count);
            }
            finally { Object.DestroyImmediate(go); }
            Told("the death");
        }

        [Test]
        public void ASpellThatThrowsAtItsUpkeepLeavesTheOthersTheirs()
        {
            var go = new GameObject("sim");
            SpellMaintenance previous = Casting.Maintenance;
            try
            {
                var sim = go.AddComponent<WorldSimulation>();
                Casting.Maintenance = sim.Maintenance = new SpellMaintenance();
                var spell = new Spell { Id = 70, Name = "TestBuff", MaintainPeriod = 10, MaintainCost = 1 };
                var weak = new PlayerCharacter(null, CritterStats.Default());
                var strong = new PlayerCharacter(null, CritterStats.Default());
                foreach (PlayerCharacter caster in new[] { weak, strong }) sim.Register(caster);
                weak.Stats.FatigueDamage = weak.Stats.MaxFatigue;
                weak.Stats.FatigueRecoverySeconds = 1000f;
                MaintainedSpell torn = sim.Maintenance.Add(weak, weak, spell), kept = sim.Maintenance.Add(strong, strong, spell);
                Casting.World = new CastingWorldProbe { MaintainTerminated = _ => throw new System.InvalidOperationException("the upkeep") };
                for (int i = 0; i < 11; i++) sim.Step(1f);
                Assert.Greater(strong.Stats.FatigueDamage, 0, "it has paid");
                Assert.IsFalse(kept.Ended);
                Assert.Greater(torn.Timer, 0f, "tried again at its next period, not in every frame");
            }
            finally
            {
                Casting.World = null;
                Casting.Maintenance = previous;
                Object.DestroyImmediate(go);
            }
            Told("the upkeep");
        }

        private static void Told(string fault)
            => UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(fault));

        [Test]
        public void AFaultThatComesBackIsToldInFullOnceAndThenByItsNumber()
        {
            var faults = new Arcanum.Runtime.FaultLog();
            var error = new System.InvalidOperationException("torn");
            for (int i = 0; i < 100; i++) faults.Report("The heartbeat", error);
            faults.Report("The heartbeat", new System.ArgumentException("other"));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, "The heartbeat: System.InvalidOperationException: torn");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, "The heartbeat: for the 10th time, torn");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, "The heartbeat: for the 100th time, torn");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, "The heartbeat: System.ArgumentException: other");
            UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
        }
    }
}
