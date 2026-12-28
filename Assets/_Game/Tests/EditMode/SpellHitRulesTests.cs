using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Dev;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SpellHitRulesTests
    {
        private sealed class MinimumRandom : System.Random
        {
            public override int Next(int minValue, int maxValue) => minValue;
        }

        private readonly List<GameObject> _objects = new List<GameObject>();
        private CastingWorldProbe _magick;
        private CombatWorldProbe _combat;

        [SetUp]
        public void SetUp()
        {
            Casting.World = _magick = new CastingWorldProbe();
            Casting.Maintenance = new SpellMaintenance();
            Casting.Rng = new MinimumRandom();
            CombatScriptCallbacks.World = _combat = new CombatWorldProbe();
        }

        [TearDown]
        public void TearDown()
        {
            Casting.World = null;
            CombatScriptCallbacks.World = null;
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        private NpcCharacter Critter()
        {
            var go = new GameObject("spell hit rules");
            _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = ObjectType.Npc;
            var critter = new NpcCharacter(body, CritterStats.Default(), 0);
            body.Critter = critter;
            return critter;
        }

        [Test]
        public void EquipmentSeesStunOnceAndKnockdownFromBothSidesBeforeTheStatus()
        {
            NpcCharacter attacker = Critter(), target = Critter();
            var events = new List<uint>();
            _combat.EquipmentEvent = (owner, other, trigger) =>
            {
                bool reverse = trigger == CombatScriptCallbacks.TargetGoingUnconscious;
                Assert.AreSame(reverse ? attacker.Body : target.Body, owner);
                Assert.AreSame(reverse ? target.Body : attacker.Body, other);
                Assert.IsFalse(target.Status.IsProne);
                events.Add(trigger);
            };
            CombatStatus.Apply(target, attacker.Body, DamageFlags.Stun);
            CombatStatus.Apply(target, attacker.Body, DamageFlags.Stun);
            CombatStatus.Apply(target, attacker.Body, DamageFlags.Stun | DamageFlags.Knockdown);
            Assert.That(events, Is.EqualTo(new uint[] { 0x04000000, 0x08000000, 0x00080000 }));
            events.Clear();
            target.Status.ProneTime = 0;
            _combat.EquipmentEvent = (owner, other, trigger) =>
            {
                Assert.AreSame(target.Body, owner);
                Assert.IsFalse(other);
                events.Add(trigger);
            };
            target.Stats.FatigueDamage = target.Stats.MaxFatigue;
            target.Stats.FatigueDamage++;
            Assert.That(events, Is.EqualTo(new uint[] { 0x08000000 }));
        }

        private static MaintainedSpell Own(Critter caster, Critter target, uint flag, Spell spell = null)
        {
            MaintainedSpell run = Casting.Maintenance.Add(caster, target,
                spell ?? new Spell { DurationPeriod = 10 });
            Casting.SetObjectFlag(run, target.Body, "obj_f_spell_flags", flag, true);
            return run;
        }

        [TestCase(6049, 4, 11)]
        [TestCase(6060, 114, 121)]
        [TestCase(6069, 204, 211)]
        [TestCase(6048, -1, -1)]
        public void NativeHitKeysIncludeBasicPrototypeOffsetAndFiveSlotPacking(int prototype, int hit, int follow)
        {
            Assert.AreEqual(hit, ArcanumSectorDemo.HitEffectKey(prototype, false));
            Assert.AreEqual(follow, ArcanumSectorDemo.HitEffectKey(prototype, true));
        }

        [TestCase(true, 0)]
        [TestCase(false, 1)]
        public void CriticalHitAsksTheEquippedSourceBeforeSpellReactions(bool played, int expected)
        {
            NpcCharacter attacker = Critter(), target = Critter();
            Own(attacker, target, 0x400);
            int attempts = 0, spells = 0;
            var weapon = new Weapon { SourceItem = Critter().Body };
            weapon.SourceItem.Type = ObjectType.Weapon;
            _combat.ShowWeaponHit = (source, victim) =>
            {
                Assert.AreSame(weapon.SourceItem, source);
                Assert.AreSame(target.Body, victim);
                attempts++;
                return played;
            };
            _magick.ShowShieldHit = (_, _) => spells++;
            CombatStats.TryApplyDamage(target, new int[5], out _, attacker, critical: true, combatHit: true, weapon: weapon);
            Assert.AreEqual(1, attempts);
            Assert.AreEqual(expected, spells);
        }

        [Test]
        public void ZeroDamageHit_PlaysFirstOwningShieldVisualWithoutAbsorbingExtraDamage()
        {
            NpcCharacter caster = Critter(), target = Critter();
            MaintainedSpell first = Own(caster, target, 0x400);
            Own(caster, target, 0x400);
            var owners = new List<MaintainedSpell>();
            _magick.ShowShieldHit = (run, obj) => owners.Add(run);
            CombatStats.TryApplyDamage(target, new int[5], out _, caster, combatHit: true);
            Assert.That(owners, Is.EqualTo(new[] { first }));
            CombatStats.TryApplyDamage(target, new[] { 2, 0, 0, 0, 0 }, out _, caster, combatHit: true);
            CombatStats.ApplyDamage(target, new[] { 0, 0, 0, 0, 1 }, caster);
            SpellHitRules.CombatHit(target, caster, true, DamageType.Normal, true, 2);
            Assert.AreEqual(2, owners.Count);
            SpellHitRules.CombatHit(target, caster, true, DamageType.Normal, false, 2);
            Assert.That(target.Stats.HpDamage, Is.EqualTo(2));
            Assert.That(owners.Count, Is.EqualTo(3)); // the blood of an ordinary wound asks the shield too (0x433156)
        }

        [Test]
        public void AWoundBleedsByItsWorstChannelAndACriticalOneDoesNot()
        {
            NpcCharacter target = Critter();
            var drawn = new List<string>();
            _magick.Bleed = (body, channel, points) => drawn.Add($"{channel} {points}");
            CombatStats.TryApplyDamage(target, new[] { 2, 0, 0, 3, 9 }, out _, combatHit: true, weapon: Weapon.Unarmed());
            CombatStats.TryApplyDamage(target, new[] { 2, 2, 0, 0, 0 }, out _, critical: true, combatHit: true, weapon: Weapon.Unarmed());
            CombatStats.TryApplyDamage(target, new[] { 0, 0, 0, 0, 5 }, out _, combatHit: true, weapon: Weapon.Unarmed());
            CombatStats.TryApplyDamage(target, new[] { 1, 0, 0, 0, 0 }, out _);
            CombatStats.TryApplyDamage(target, new[] { 7, 0, 0, 0, 0 }, out _, combatHit: true, trap: true);
            CombatStats.TryApplyDamage(target, new[] { 7, 0, 0, 0, 0 }, out _, combatHit: true); // the arrow of a trap
            target.Body.CritterFlags2 |= 0x100;
            CombatStats.TryApplyDamage(target, new[] { 1, 0, 0, 0, 0 }, out _, combatHit: true, weapon: Weapon.Unarmed());
            Assert.That(drawn, Is.EqualTo(new[] { "Fire 5", "Normal 0", "Normal 7" }));
        }

        [TestCase(DamageType.Normal, 5, 0, 0u, false, 0)]
        [TestCase(DamageType.Normal, 6, 0, 0u, false, 8)]
        [TestCase(DamageType.Normal, 10, 0, 0u, false, 9)]
        [TestCase(DamageType.Normal, 15, 0, 0u, false, 10)]
        [TestCase(DamageType.Normal, 15, 0x4, 0u, false, 6)]
        [TestCase(DamageType.Normal, 15, 0x20000000, 0u, false, 7)]
        [TestCase(DamageType.Normal, 15, 0x4, 0x10000u, false, 7)]
        [TestCase(DamageType.Normal, 15, 0x4, 0u, true, 7)]
        [TestCase(DamageType.Fire, 15, 0x4, 0u, true, 3)]
        public void TheSplashFollowsTheBodyAndThePoints(DamageType channel, int points, int critterFlags, uint spellFlags, bool filter, int row)
            => Assert.AreEqual(row, BloodSplash.Row(channel, points, critterFlags, spellFlags, filter));

        [Test]
        public void NighInvulnerabilityStopsAllDamageUnlessTheWeaponHasTheUberFlag()
        {
            NpcCharacter target = Critter();
            target.Body.CritterFlags2 |= 0x200;
            var attack = new[] { 1, 1, 1, 1, 1 };
            Weapon weapon = Weapon.Unarmed();
            Assert.IsFalse(CombatStats.TryApplyDamage(target, attack, out int damage, combatHit: true, weapon: weapon));
            Assert.Zero(damage);
            Assert.Zero(target.Stats.HpDamage + target.Stats.PoisonLevel + target.Stats.FatigueDamage);
            weapon.SourceItem = Critter().Body;
            Assert.IsFalse(CombatStats.TryApplyDamage(target, attack, out _, weapon: weapon));
            weapon.SourceItem.ItemFlags |= 0x40000;
            Assert.IsTrue(CombatStats.TryApplyDamage(target, attack, out damage, weapon: weapon));
            Assert.AreEqual(5, damage);
        }

        [Test]
        public void ShellPlaysItsOwnHitEffectAlongsideTheShieldOnlyForZeroHealthDamage()
        {
            NpcCharacter target = Critter();
            target.Body.PrototypeNumber = 27389;
            target.Body.CritterFlags2 |= 0x200;
            Own(target, target, 0x400);
            var effects = new List<int>();
            _magick.ShowShieldHit = (run, obj) => effects.Add(1);
            _magick.ShowEyeCandy = (obj, id) => effects.Add(id);
            CombatStats.TryApplyDamage(target, new[] { 2 }, out _, combatHit: true, weapon: Weapon.Unarmed());
            Assert.That(effects, Is.EqualTo(new[] { 1, 2095 }));
            effects.Clear();
            target.Body.CritterFlags2 = 0;
            CombatStats.TryApplyDamage(target, new[] { 2 }, out _, critical: true, combatHit: true);
            CombatStats.TryApplyDamage(target, new int[5], out _, combatHit: true, weaponEffect: true);
            Assert.That(effects, Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public void UnownedMagneticInversion_UsesNativeFallbackWhileUnownedShieldHasNone()
        {
            NpcCharacter target = Critter();
            target.Body.SpellFlags = 0x00400400;
            var effects = new List<int>();
            _magick.ShowEyeCandy = (obj, id) => effects.Add(id);
            SpellHitRules.OnHit(target);
            Assert.That(effects, Is.EqualTo(new[] { 1825 }));
        }

        private static void ExecuteTargetRow(Critter caster, Critter target)
        {
            var spell = new Spell();
            spell.Components.Add(new SpellComponent { Stage = SpellStage.Begin, Type = SpellComponentType.Terminate });
            var row = Casting.Maintenance.Add(caster, target, spell);
            Casting.ExecuteBegin(row);
            Casting.Maintenance.Retire(row);
        }

        [Test]
        public void EmptyMaintenanceClearsTheHitSaveTypeUntilAnotherStageTargetsACritter()
        {
            NpcCharacter caster = Critter(), target = Critter();
            var run = Own(caster, target, 0x01000000, new Spell { MaintainPeriod = 10, ResistStat = (int)Stat.Strength });
            ExecuteTargetRow(caster, target);
            Assert.IsFalse(SpellHitRules.SurvivesHit(run, target, Casting.Rng));
            Casting.ExecuteStage(run, SpellStage.Maintain);
            var expected = new System.Random(87);
            var random = new System.Random(87);
            Assert.IsTrue(SpellHitRules.SurvivesHit(run, target, random));
            expected.Next(1, 101);
            Assert.AreEqual(expected.Next(), random.Next());
            ExecuteTargetRow(target, caster);
            Assert.IsFalse(SpellHitRules.SurvivesHit(run, target, Casting.Rng));
        }

        [Test]
        public void MaintainedEntangle_SuccessfulHitTimeSaveEndsOnlyItsOwningInvocation()
        {
            NpcCharacter caster = Critter(), target = Critter();
            MaintainedSpell entangle = Own(caster, target, 0x01000000,
                new Spell { MaintainPeriod = 10, ResistStat = (int)Stat.Willpower });
            MaintainedSpell shield = Own(caster, target, 0x400);
            ExecuteTargetRow(caster, target);
            int effect = 0;
            _magick.ShowEyeCandy = (obj, id) => effect = id;
            CombatStats.TryApplyDamage(target, new int[5], out _, caster, combatHit: true);
            Assert.That(entangle.Ended, Is.False);
            Casting.Maintenance.Tick(0.001f);
            Assert.That(entangle.Ended, Is.True);
            Assert.That(shield.Ended, Is.False);
            Assert.That(target.Body.SpellFlags, Is.EqualTo(0x400));
            Assert.That(effect, Is.EqualTo(643));
        }

        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, true)]
        public void TechnologyUnresistableAndSelfEntangle_DoNotBreak(bool tech, bool unresistable, bool self)
        {
            NpcCharacter caster = Critter(), target = self ? caster : Critter();
            MaintainedSpell entangle = Own(caster, target, 0x01000000,
                new Spell { MaintainPeriod = 10, IsTech = tech, ResistStat = (int)Stat.Willpower });
            entangle.Unresistable = unresistable;
            SpellHitRules.OnHit(target);
            Casting.Maintenance.Tick(0.001f);
            Assert.That(entangle.Ended, Is.False);
        }

        [Test]
        public void HitSaveChecksTheParentBeforeExemptingTheThrower()
        {
            NpcCharacter actor = Critter();
            WorldObject item = Critter().Body;
            item.Critter = null;
            item.Type = ObjectType.Weapon;
            MaintainedSpell run = Own(actor, actor, 0x01000000,
                new Spell { MaintainPeriod = 10, ResistStat = (int)Stat.Willpower });
            run.ParentObject = item;
            ExecuteTargetRow(actor, actor);
            SpellHitRules.OnHit(actor);
            Casting.Maintenance.Tick(0.001f);
            Assert.That(run.Ended, Is.True);
        }

        [Test]
        public void HitSaveChecksDisintegrateImmunityBeforeSelfButAfterUnresistable()
        {
            NpcCharacter actor = Critter();
            actor.Body.CritterFlags2 = 0x2000;
            MaintainedSpell run = Casting.Maintenance.Add(actor, actor, new Spell { Id = 34 });
            Assert.IsFalse(SpellHitRules.SurvivesHit(run, actor, Casting.Rng));
            run.Unresistable = true;
            Assert.IsTrue(SpellHitRules.SurvivesHit(run, actor, Casting.Rng));
        }

        [TestCase(false, false, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        public void WaterWalkingRemoval_UsesTerrainBlockingAndFullAnonymousDamage(bool blocked, bool invulnerable, bool dies)
        {
            NpcCharacter target = Critter();
            target.Body.Invulnerable = invulnerable;
            target.Body.Resistances = new[] { 100, 0, 0, 0, 0 };
            target.Body.ExperienceWorth = 50;
            target.Body.ExperiencePool = 50;
            int deaths = 0;
            _magick.Killed = (victim, attacker) =>
            {
                Assert.That(victim, Is.SameAs(target));
                Assert.That(attacker, Is.Null);
                deaths++;
            };
            SpellHitRules.WaterWalkingRemoved(target, blocked);
            Assert.That(CombatStats.IsDead(target), Is.EqualTo(dies));
            Assert.That(deaths, Is.EqualTo(dies ? 1 : 0));
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(50));
        }
    }
}
