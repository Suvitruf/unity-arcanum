using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public class SpellInvocationTests
    {
        private sealed class MinimumRandom : System.Random
        {
            public override int Next(int minValue, int maxValue) => minValue;
        }
        private readonly List<GameObject> _objects = new List<GameObject>();

        [SetUp]
        public void SetUp()
        {
            Casting.Maintenance = new SpellMaintenance();
            Casting.EffectNumberResolver = (id, duration) => Effect.StatMod("spell", Stat.Strength, 1,
                EffectCause.Spell, duration);
            Casting.EffectResolver = null;
            Casting.Rng = new System.Random(19);
            ResetHooks();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
            Casting.Maintenance = null;
            Casting.EffectNumberResolver = null;
            ResetHooks();
        }

        private static void ResetHooks()
        {
            Casting.ResolveComponentTargets = null;
            Casting.ResolveStageTargets = null;
            Casting.BeginPresentation = null;
            Casting.ReadObjectValue = null;
            Casting.ResolveCritter = null;
            Casting.ExecuteWorldComponent = null;
            Casting.CanCastWorld = null;
            Casting.SpendAction = null;
            Casting.IsCollegeMastered = null;
            Casting.ReadObjectFlags = null;
            Casting.WriteObjectFlags = null;
            Casting.FlagChanged = null;
            Casting.Unlock = null;
            Casting.CorrodeEquipment = null;
            Casting.LethalDamage = null;
            Casting.DamageApplied = null;
            Casting.TargetAffected = null;
            Casting.RestoreTrait = null;
            Casting.RetiredSummons = null;
            Casting.SpellResolver = null;
        }

        private NpcCharacter Critter()
        {
            var obj = new GameObject("spell test");
            _objects.Add(obj);
            WorldObject body = obj.AddComponent<WorldObject>();
            body.Type = ObjectType.Npc;
            body.Oid = "test:" + _objects.Count;
            var critter = new NpcCharacter(body, CritterStats.Default(), 0);
            body.Critter = critter;
            return critter;
        }

        private static Spell Program(int id = 1, int duration = 10)
        {
            var spell = new Spell { Id = id, Target = SpellTarget.Other, DurationPeriod = duration };
            spell.Components.Add(new SpellComponent { Stage = SpellStage.Begin, Type = SpellComponentType.Effect, EffectNum = 161 });
            return spell;
        }

        private static CastOutcome Cast(NpcCharacter caster, Spell spell, NpcCharacter target)
        {
            caster.Spells.Learn(spell);
            return Casting.Cast(caster, spell, target);
        }

        [Test]
        public void Duration_ExpiresOwnedEffects_AndDoesNotUseAnIndependentEffectTimer()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program();
            CastOutcome cast = Cast(caster, spell, caster);
            Assert.AreEqual(0, caster.Effects.Active[0].Duration);
            Assert.AreEqual(cast.Instance.Id, caster.Effects.Active[0].SpellInstanceId);
            caster.Effects.Tick(100);
            Assert.AreEqual(1, caster.Effects.Active.Count);
            Casting.Maintenance.Tick(9);
            Assert.IsTrue(Casting.Maintenance.IsInfluencedBySpell(caster.Body, spell.Id));
            Casting.Maintenance.Tick(1);
            Assert.AreEqual(0, caster.Effects.Active.Count);
            Assert.IsTrue(cast.Instance.Ended);
        }

        [Test]
        public void SecondaryTargets_ShareTheRun_AndAllEffectsAreRemovedTogether()
        {
            NpcCharacter caster = Critter(), first = Critter(), second = Critter();
            Spell spell = Program();
            CastOutcome cast = Cast(caster, spell, first);
            Casting.ApplyToSecondary(caster, spell, second, cast.Instance);
            Assert.AreEqual(1, Casting.Maintenance.Active.Count);
            Assert.AreEqual(2, cast.Instance.EffectBindings.Count);
            Assert.IsFalse(Casting.Maintenance.IsInfluencedBySpell(caster.Body, spell.Id));
            Assert.IsTrue(Casting.Maintenance.IsInfluencedBySpell(second.Body, spell.Id));
            Casting.Maintenance.StopSpell(second.Body, spell.Id);
            Assert.AreEqual(0, first.Effects.Active.Count);
            Assert.AreEqual(0, second.Effects.Active.Count);
        }

        [Test]
        public void ParsedArea_ResolvesBeginPerComponent_WithoutFlatteningOrRepeatedResistance()
        {
            NpcCharacter caster = Critter(), first = Critter(), second = Critter();
            Spell spell = Program();
            spell.AoeRadius = 3;
            Casting.ResolveComponentTargets = (run, component) => new[] { first.Body, second.Body };
            CastOutcome cast = Cast(caster, spell, first);
            Assert.AreEqual(2, cast.Instance.EffectBindings.Count);
            Assert.AreEqual(1, first.Effects.Active.Count);
            Assert.AreEqual(1, second.Effects.Active.Count);
            Casting.Maintenance.End(cast.Instance);
            Assert.AreEqual(0, second.Effects.Active.Count);
        }

        [Test]
        public void StopSpell_StopsOnlyFirstMatchingRun_AndRecognizesSummonedMembership()
        {
            NpcCharacter caster = Critter(), target = Critter(), summon = Critter();
            Spell spell = Program();
            CastOutcome first = Cast(caster, spell, target), second = Cast(caster, spell, target);
            first.Instance.SummonedObjects.Add(summon.Body);
            Assert.IsTrue(Casting.Maintenance.IsInfluencedBySpell(summon.Body, spell.Id));
            Assert.IsTrue(Casting.Maintenance.StopSpell(target.Body, spell.Id));
            Assert.IsTrue(first.Instance.Ended);
            Assert.IsFalse(second.Instance.Ended);
            Assert.AreEqual(1, target.Effects.Active.Count);
            Assert.IsFalse(Casting.Maintenance.IsInfluencedBySpell(summon.Body, spell.Id));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void NoStack_IsTargetBased_AcrossCasters_AndDoesNotReplace(int noStack)
        {
            NpcCharacter caster = Critter(), other = Critter(), target = Critter();
            Spell spell = Program();
            spell.NoStack = noStack;
            spell.FatigueCost = 2;
            CastOutcome first = Cast(caster, spell, target);
            int before = other.Stats.Fatigue;
            Assert.AreEqual(CastResult.AlreadyActive, Cast(other, spell, target).Result);
            Assert.AreEqual(before - 2, other.Stats.Fatigue); // native charges before the No_Stack test
            Assert.IsFalse(first.Instance.Ended);
            Assert.AreEqual(CastResult.Ok, Cast(caster, spell, other).Result);
        }

        [Test]
        public void OverlappingSpellFlags_AreClearedOnlyWhenTheLastOwnerEnds()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            spell.Components.Add(new SpellComponent
            {
                Stage = SpellStage.Begin,
                Type = SpellComponentType.ObjFlag,
                FlagField = "obj_f_spell_flags",
                FlagMask = 0x80000001u,
                FlagOn = true
            });
            int on = 0, off = 0;
            Casting.FlagChanged = (run, obj, field, bits, enabled) => { if (enabled) on++; else off++; };
            CastOutcome first = Cast(caster, spell, target), second = Cast(caster, spell, target);
            Assert.AreEqual(0x80000001u, target.Body.SpellFlags);
            Assert.AreEqual(1, on);
            Casting.Maintenance.End(first.Instance);
            Assert.AreEqual(0x80000001u, target.Body.SpellFlags);
            Assert.AreEqual(0, off);
            Casting.Maintenance.End(second.Instance);
            Assert.AreEqual(0u, target.Body.SpellFlags);
            Assert.AreEqual(1, off);
        }

        [Test]
        public void TimedStages_RunMaintainTriggersThenEnd_InOrder()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program(duration: 2);
            spell.DurationTriggerCount = 2;
            spell.Components.Add(new SpellComponent
            {
                Stage = SpellStage.Maintain,
                Type = SpellComponentType.Damage,
                DamageType = 0,
                Min = 1,
                Max = 1
            });
            spell.Components.Add(new SpellComponent
            {
                Stage = SpellStage.End,
                Type = SpellComponentType.Damage,
                DamageType = 0,
                Min = 3,
                Max = 3
            });
            // Hit points are compared, not the damage: the spell's effect moves the maximum, and the
            // damage moves with it so that what the critter has stays (effect_add, effect.c:517-532).
            int hp = caster.Stats.Hp;
            CastOutcome cast = Cast(caster, spell, caster);
            Assert.AreEqual(hp, caster.Stats.Hp);
            Casting.Maintenance.Tick(4);
            Assert.AreEqual(hp - 2, caster.Stats.Hp);
            Assert.IsFalse(cast.Instance.Ended);
            Casting.Maintenance.Tick(2);
            Assert.AreEqual(hp - 5, caster.Stats.Hp);
            Assert.AreEqual(5, caster.Stats.HpDamage);
            Assert.IsTrue(cast.Instance.Ended);
        }

        [Test]
        public void EndIsIdempotent_AndAuthoredEndDamageIsNotAppliedAtBegin()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            spell.Components.Add(new SpellComponent
            {
                Stage = SpellStage.End,
                Type = SpellComponentType.Damage,
                DamageType = 0,
                Min = 7,
                Max = 7
            });
            int hp = target.Stats.Hp;
            CastOutcome cast = Cast(caster, spell, target);
            int ended = 0;
            cast.Instance.OnEnded += () => ended++;
            Assert.AreEqual(hp, target.Stats.Hp);
            Casting.Maintenance.End(cast.Instance);
            Casting.Maintenance.End(cast.Instance);
            Assert.AreEqual(7, target.Stats.HpDamage);
            Assert.AreEqual(1, ended);
        }

        [Test]
        public void InstantEffect_HasNoInventedTimeout_AndBecomesActorOwned()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program(duration: 0);
            CastOutcome cast = Cast(caster, spell, caster);
            Assert.IsTrue(cast.Instance.Ended);
            Assert.AreEqual(0, Casting.Maintenance.Active.Count);
            Assert.AreEqual(0, caster.Effects.Active[0].SpellInstanceId);
            caster.Effects.Tick(1000);
            Assert.AreEqual(1, caster.Effects.Active.Count);
        }

        [Test]
        public void NonCritterTarget_CanReceiveFlagComponents_AndBeStopped()
        {
            NpcCharacter caster = Critter();
            WorldObject item = Critter().Body;
            item.Critter = null;
            Spell spell = Program();
            spell.Components.Clear();
            spell.Components.Add(new SpellComponent
            {
                Stage = SpellStage.Begin,
                Type = SpellComponentType.ObjFlag,
                FlagField = "obj_f_item_flags",
                FlagMask = 1,
                FlagOn = true
            });
            caster.Spells.Learn(spell);
            CastOutcome cast = Casting.CastObject(caster, spell, item);
            Assert.AreEqual(CastResult.Ok, cast.Result);
            Assert.AreEqual(1, item.ItemFlags);
            Assert.IsTrue(Casting.Maintenance.StopSpell(item, spell.Id));
            Assert.AreEqual(0, item.ItemFlags);
        }

        [Test]
        public void Dispel_EndsSourceAndAffectedMagic_ButPreservesTech()
        {
            NpcCharacter caster = Critter(), other = Critter();
            Spell magic = Program(1), tech = Program(2);
            tech.IsTech = true;
            CastOutcome magicRun = Cast(caster, magic, other), techRun = Cast(caster, tech, other);
            Casting.Maintenance.Dispel(caster.Body);
            Assert.IsFalse(magicRun.Instance.Ended);
            Casting.Maintenance.Tick(0.002f);
            Assert.IsTrue(magicRun.Instance.Ended);
            Assert.IsFalse(techRun.Instance.Ended);
        }

        [Test]
        public void Acid_RollsOnceForEquipmentAndOneThirdNormalDamage()
        {
            NpcCharacter caster = Critter(), target = Critter();
            int amount = 0;
            Casting.CorrodeEquipment = (run, body, damage) => amount = damage;
            Spell acid = Program(duration: 0);
            acid.Components.Clear();
            acid.Components.Add(new SpellComponent { Type = SpellComponentType.Damage, DamageType = 5, Min = 31, Max = 31 });
            Cast(caster, acid, target);
            Assert.AreEqual(31, amount);
            Assert.AreEqual(10, target.Stats.HpDamage);
        }

        [Test]
        public void Resurrection_InterruptsTechTooButLeavesCurrentProgramAlone()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell tech = Program(2);
            tech.IsTech = true;
            MaintainedSpell current = Cast(caster, Program(1), target).Instance;
            MaintainedSpell previous = Cast(target, tech, caster).Instance;
            Casting.Maintenance.InterruptForObjectChange(target.Body, current);
            Casting.Maintenance.Tick(0.002f);
            Assert.IsTrue(previous.Ended);
            Assert.IsFalse(current.Ended);
        }

        [Test]
        public void SummonDeathQueuesItsOwnerAndPreservesCurrentStage()
        {
            NpcCharacter caster = Critter(), victim = Critter();
            MaintainedSpell owner = Cast(caster, Program(1), caster).Instance;
            MaintainedSpell current = Cast(caster, Program(2), victim).Instance;
            owner.SummonedObjects.Add(victim.Body);
            victim.Body.SpellFlags |= 0x4000;
            Casting.Maintenance.InterruptForObjectChange(victim.Body, current);
            Assert.AreEqual(-1, owner.HudSlot);
            Assert.IsFalse(owner.Ended);
            Assert.Greater(owner.InterruptDelay, 0f);
            Assert.AreEqual(0f, current.InterruptDelay);
            Casting.Maintenance.Tick(0.002f);
            Assert.IsTrue(owner.Ended);
            Assert.IsFalse(current.Ended);
        }

        [Test]
        public void Knockout_QueuesOnlyMagicWithMatchingSource()
        {
            NpcCharacter caster = Critter(), target = Critter();
            MaintainedSpell active = Cast(caster, Program(1), target).Instance;
            MaintainedSpell other = Cast(caster, Program(2), target).Instance;
            other.SourceObject = target.Body;
            caster.Stats.FatigueDamage = caster.Stats.MaxFatigue;
            Assert.IsFalse(active.Ended);
            Casting.Maintenance.Tick(0.002f);
            Assert.IsTrue(active.Ended);
            Assert.IsFalse(other.Ended);
        }

        [Test]
        public void Maintenance_LostCapacityEndsDueRunAndJumpChargesOnce()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell slow = Program(1, 0), fast = Program(2, 0);
            slow.MaintainCost = fast.MaintainCost = 1;
            slow.MaintainPeriod = 10;
            fast.MaintainPeriod = 2;
            MaintainedSpell first = Cast(caster, slow, target).Instance;
            MaintainedSpell second = Cast(caster, fast, target).Instance;
            caster.Stats.SetBase(Stat.Intelligence, 7);
            Casting.Maintenance.Tick(1);
            Assert.IsFalse(first.Ended || second.Ended);
            Casting.Maintenance.Tick(1);
            Assert.IsTrue(second.Ended);
            Assert.IsFalse(first.Ended);
            int before = caster.Stats.FatigueDamage;
            Casting.Maintenance.ClockJumped(3600);
            Assert.AreEqual(before + 1, caster.Stats.FatigueDamage);
            Assert.AreEqual(10, first.Timer);
        }

        [Test]
        public void FreeForcedCast_BypassesKnowledgeAndCost_ButStillRegistersDuration()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program();
            spell.FatigueCost = 100;
            int fatigue = caster.Stats.Fatigue;
            CastOutcome cast = Casting.Cast(caster, spell, caster,
                options: CastOptions.BypassKnowledge | CastOptions.Free);
            Assert.AreEqual(CastResult.Ok, cast.Result);
            Assert.AreEqual(fatigue, caster.Stats.Fatigue);
            Assert.AreEqual(1, Casting.Maintenance.Active.Count);
        }

        [Test]
        public void ComponentChain_RetainsAttacker_AndDoesNotChargeParentOrRequireKnowledge()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell parent = Program(duration: 0);
            parent.Components.Clear();
            parent.Components.Add(new SpellComponent { Type = SpellComponentType.Cast, SpellId = 2 });
            Spell child = Program(2, 0);
            child.FatigueCost = 100;
            child.Components.Clear();
            child.Components.Add(new SpellComponent { Type = SpellComponentType.Damage, Min = 100, Max = 100, DamageType = 0 });
            Casting.SpellResolver = id => id == 2 ? child : null;
            Critter actualTarget = null, attacker = null;
            Casting.LethalDamage = (victim, source) => { actualTarget = victim; attacker = source; };
            int fatigue = caster.Stats.Fatigue;
            Assert.AreEqual(CastResult.Ok, Cast(caster, parent, target).Result);
            Assert.AreSame(target, actualTarget);
            Assert.AreSame(caster, attacker);
            Assert.AreEqual(fatigue, caster.Stats.Fatigue);
        }

        [Test]
        public void WorldSpellChargesOnceAtBeginOrOnInterruption()
        {
            NpcCharacter actor = Critter(), target = Critter();
            Spell spell = Program();
            actor.Spells.Learn(spell);
            spell.FatigueCost = 5;
            Casting.BeginPresentation = run => true;
            int initial = actor.Stats.Fatigue;
            var cancelled = Casting.Cast(actor, spell, target, options: CastOptions.WorldAction).Instance;
            Assert.AreEqual(initial, actor.Stats.Fatigue);
            Casting.Maintenance.End(cancelled);
            Casting.Maintenance.End(cancelled);
            Assert.AreEqual(initial - 5, actor.Stats.Fatigue);
            Assert.IsEmpty(cancelled.EffectBindings);
            actor.Stats.FatigueDamage = actor.Stats.MaxFatigue - 5;
            var cast = Casting.Cast(actor, spell, target, options: CastOptions.WorldAction).Instance;
            Assert.AreEqual(5, actor.Stats.Fatigue);
            Assert.AreEqual(CastResult.Ok, Casting.ResumeBegin(cast));
            Assert.Zero(actor.Stats.Fatigue);
            Assert.IsNotEmpty(cast.EffectBindings);
            Casting.Maintenance.Tick(0.01f);
            Assert.IsTrue(cast.Ended);
            Assert.Zero(actor.Stats.Fatigue);
        }

        [Test]
        public void TurnActionCommitsOnceAfterAdmissionAndRechecksFlagsAtImpact()
        {
            NpcCharacter actor = Critter(), target = Critter();
            int actions = 0;
            Spell spell = Program();
            actor.Spells.Learn(spell);
            spell.DisallowedTargetSpellFlags = 0x40;
            Casting.SpendAction = (caster, friendly) => ++actions == 1;
            Casting.BeginPresentation = run => true;
            target.Body.SpellFlags = 0x40;
            Assert.AreEqual(CastResult.Disallowed, Casting.Cast(actor, spell, target, options: CastOptions.WorldAction).Result);
            Assert.Zero(actions);
            target.Body.SpellFlags = 0;
            var cast = Casting.Cast(actor, spell, target, options: CastOptions.WorldAction);
            Assert.AreEqual(1, actions);
            target.Body.SpellFlags = 0x40;
            Assert.AreEqual(CastResult.Disallowed, Casting.ResumeBegin(cast.Instance));
            Assert.IsTrue(cast.Instance.Ended);
            Assert.AreEqual(1, actions);
            Assert.IsFalse(Casting.Forbidden(null, spell, target.Body));
        }

        [Test]
        public void ConcentrationIsRequiredEvenWhenFreeAndLostBeforeUpkeepPayment()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program();
            spell.MinWillpower = 6;
            spell.MaintainPeriod = spell.MaintainCost = 1;
            caster.Spells.Learn(spell);
            caster.Stats.SetBase(Stat.Willpower, 5);
            Assert.AreEqual(CastResult.LostConcentration, Casting.Cast(caster, spell, caster, options: CastOptions.Free).Result);
            caster.Stats.SetBase(Stat.Willpower, 6);
            var outcome = Casting.Cast(caster, spell, caster);
            Assert.IsTrue(outcome.Ok);
            caster.Stats.SetBase(Stat.Willpower, 5);
            Casting.Maintenance.Tick(1.1f);
            Assert.IsTrue(outcome.Instance.Ended);
            Assert.Zero(caster.Stats.FatigueDamage);
        }

        [Test]
        public void DeferredCostRequiresFullPriceWithoutDebitingOrApplyingMastery()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program(4);
            spell.ChargeBeginCost = false;
            spell.FatigueCost = 50;
            Casting.IsCollegeMastered = (actor, definition) => true;
            caster.Spells.Learn(spell);
            // Both sides of the -15 price boundary must fit in the caster's pool.
            caster.Stats.FatiguePts = 2;
            caster.Stats.RecalculateDerived();
            caster.Stats.FatigueDamage = caster.Stats.MaxFatigue - 35;
            Assert.AreEqual(CastResult.NotEnoughFatigue, Casting.PayCost(caster, spell));
            caster.Stats.FatigueDamage--;
            Assert.AreEqual(CastResult.Ok, Casting.PayCost(caster, spell));
            Assert.AreEqual(36, caster.Stats.Fatigue);
        }

        [Test]
        public void TechSkipsTheOrdinaryBeginCharge()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program(200);
            spell.IsTech = spell.ChargesFromCells = true;
            spell.FatigueCost = 5;
            Assert.AreEqual(CastResult.Ok, Casting.PayCost(caster, spell, options: CastOptions.BypassKnowledge));
            Assert.Zero(caster.Stats.FatigueDamage);
        }

        [Test]
        public void DelayedHealReadsTheInvocationAptitude()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            spell.Components.Clear();
            spell.Components.Add(new SpellComponent { Stage = SpellStage.Begin, Type = SpellComponentType.Heal, Scaled = true, Min = 2, Max = 10 });
            caster.SetAptitudePoints(22, 10);
            target.Stats.HpDamage = 10;
            Casting.BeginPresentation = run => true;
            var outcome = Cast(caster, spell, target);
            caster.SetAptitudePoints(22, 0);
            Assert.AreEqual(CastResult.Ok, Casting.ResumeBegin(outcome.Instance));
            Assert.AreEqual(4, target.Stats.HpDamage);
        }

        [Test]
        public void Mastery_DoublesDurationAndMaintainInterval_AndHalvesBeginCostOnly()
        {
            NpcCharacter caster = Critter();
            Casting.IsCollegeMastered = (actor, spell) => true;
            Spell spell = Program();
            spell.MaintainPeriod = 2;
            spell.MaintainCost = 3;
            spell.FatigueCost = 4;
            int fatigue = caster.Stats.Fatigue;
            CastOutcome cast = Cast(caster, spell, caster);
            Assert.AreEqual(fatigue - 2, caster.Stats.Fatigue);
            Casting.Maintenance.Tick(2);
            Assert.AreEqual(fatigue - 2, caster.Stats.Fatigue);
            Casting.Maintenance.Tick(2);
            Assert.AreEqual(fatigue - 5, caster.Stats.Fatigue);
            Casting.Maintenance.End(cast.Instance);
            spell.MaintainPeriod = 0;
            Assert.AreEqual(20, Casting.EffectDuration(spell, caster));
        }

        [Test]
        public void Nullification_BlocksSelfPayload_WhileItsOwnShellRemainsUsable()
        {
            NpcCharacter caster = Critter();
            caster.Body.SpellFlags = 0x800;
            Spell spell = Program();
            CastOutcome cast = Cast(caster, spell, caster);
            Assert.AreEqual(CastResult.Resisted, cast.Result);
            Assert.AreEqual(0, caster.Effects.Active.Count); // shell check precedes the self-cast exemption
            Casting.Maintenance.End(cast.Instance);
            Assert.AreEqual(0x800u, caster.Body.SpellFlags);
        }

        [Test]
        public void Reflection_RedirectsEveryComponentToSource_WithoutChangingAttacker()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.Damage, Min = 3, Max = 3 });
            target.Body.SpellFlags = 0x2000;
            int hp = caster.Stats.Hp;
            CastOutcome cast = Cast(caster, spell, target);
            Assert.AreEqual(CastResult.Ok, cast.Result);
            Assert.AreEqual(1, caster.Effects.Active.Count);
            Assert.AreEqual(hp - 3, caster.Stats.Hp);
            Assert.AreEqual(0, target.Effects.Active.Count);
            Assert.AreEqual(0, target.Stats.HpDamage);
            Assert.AreSame(caster, cast.Instance.Caster);
        }

        [Test]
        public void PoisonHealing_ChangesPoisonPool_WithoutHealingHitPoints()
        {
            NpcCharacter caster = Critter();
            caster.Stats.PoisonLevel = 100;
            caster.Stats.HpDamage = 7;
            Spell spell = Program(duration: 0);
            spell.Components.Clear();
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.Heal, DamageType = 1, Min = 50, Max = 50 });
            Cast(caster, spell, caster);
            Assert.AreEqual(50, caster.Stats.PoisonLevel);
            Assert.AreEqual(7, caster.Stats.HpDamage);
        }

        [Test]
        public void AnonymousSpell_RollsAgainstTarget_AndNeverPretendsToBeASelfCast()
        {
            NpcCharacter target = Critter();
            target.Body.Resistances = new[] { 0, 0, 0, 0, 100 };
            Spell spell = Program();
            spell.NoResist = false;
            CastOutcome cast = Casting.CastObject(null, spell, target.Body,
                options: CastOptions.Free | CastOptions.BypassKnowledge);
            Assert.AreEqual(CastResult.Resisted, cast.Result);
            Assert.AreEqual(0, target.Effects.Active.Count);
            Assert.IsNull(cast.Instance.Caster);
        }

        [Test]
        public void FailedChargeBranch_SkipsToNativeComponentIndexPlusOne()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program(duration: 0);
            spell.Components.Clear();
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.ChargeNBranch, Cost = 1000, Branch = 1 });
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.Damage, Min = 20, Max = 20 });
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.Damage, Min = 2, Max = 2 });
            Cast(caster, spell, caster);
            Assert.AreEqual(2, caster.Stats.HpDamage);
        }

        [Test]
        public void TestBranch_IsEvaluatedPerStageTarget_AndTerminateOnlyEndsThatProgram()
        {
            NpcCharacter caster = Critter(), first = Critter(), second = Critter();
            first.Stats.HpDamage = 0;
            second.Stats.HpDamage = 5;
            Spell spell = Program(duration: 0);
            spell.Components.Clear();
            spell.Components.Add(new SpellComponent
            {
                Type = SpellComponentType.TestNBranch,
                TraitField = "obj_f_hp_damage",
                Comparison = "Equal",
                Value = 0,
                Branch = 2
            });
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.Damage, Min = 2, Max = 2 });
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.Terminate });
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.Damage, Min = 3, Max = 3 });
            Casting.ResolveStageTargets = (run, phase) => new[] { new SpellTargetRow(first.Body), new SpellTargetRow(second.Body) };
            Cast(caster, spell, first);
            Assert.AreEqual(2, first.Stats.HpDamage);
            Assert.AreEqual(8, second.Stats.HpDamage);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void InstantAndDurationEnd_WaitForEndAnimationCallback_BeforeRetiringTheRun(int duration)
        {
            NpcCharacter caster = Critter();
            Spell spell = Program(duration: duration);
            spell.Components.Add(new SpellComponent { Stage = SpellStage.End, Type = SpellComponentType.EyeCandy });
            spell.Components.Add(new SpellComponent { Stage = SpellStage.EndCallback, Type = SpellComponentType.Noop });
            Casting.ExecuteWorldComponent = (run, component, target) => run.AwaitingCallback = true;
            CastOutcome cast = Cast(caster, spell, caster);
            int ended = 0;
            cast.Instance.OnEnded += () => ended++;
            Casting.Maintenance.Tick(1);
            Assert.IsTrue(cast.Instance.Ending);
            Assert.IsFalse(cast.Instance.Ended);
            Assert.AreEqual(0, ended);
            Casting.Callback(cast.Instance, endCallback: true);
            Assert.IsTrue(cast.Instance.Ended);
            Assert.AreEqual(1, ended);
        }

        [Test]
        public void InterruptedRevealStillRunsBeforeTheDismissalCallback()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program(duration: 0);
            spell.MaintainPeriod = 10;
            foreach (SpellStage stage in new[] { SpellStage.Begin, SpellStage.Callback, SpellStage.End, SpellStage.EndCallback })
                spell.Components.Add(new SpellComponent { Stage = stage, Type = SpellComponentType.EyeCandy });
            var stages = new List<SpellStage>();
            Casting.ExecuteWorldComponent = (run, component, target) =>
            {
                stages.Add(component.Stage);
                if (component.Stage == SpellStage.Begin || component.Stage == SpellStage.End) run.AwaitingCallback = true;
            };
            MaintainedSpell invocation = Cast(caster, spell, caster).Instance;
            Assert.AreEqual(SpellStage.Maintain, invocation.Stage);
            Casting.Maintenance.End(invocation);
            Casting.Callback(invocation);
            Assert.IsFalse(invocation.Ended);
            Assert.IsTrue(invocation.AwaitingCallback);
            Assert.AreEqual(SpellStage.End, invocation.Stage);
            Casting.Callback(invocation, endCallback: true);
            Assert.IsTrue(invocation.Ended);
            CollectionAssert.AreEqual(new[] { SpellStage.Begin, SpellStage.End, SpellStage.Callback, SpellStage.EndCallback }, stages);
        }

        [Test]
        public void ConflictsFollowTheSourceAndPrecedeTheNewTargetsSave()
        {
            NpcCharacter caster = Critter(), other = Critter(), first = Critter(), second = Critter();
            Spell spell = Program();
            spell.CancelsSpellFlags = 0x800000;
            var earlier = Cast(caster, spell, first).Instance;
            var independent = Cast(other, spell, second).Instance;
            second.Body.Resistances = new[] { 0, 0, 0, 0, 100 };
            Casting.Rng = new MinimumRandom();
            Assert.AreEqual(CastResult.Resisted, Cast(caster, spell, second).Result);
            Assert.IsTrue(earlier.Ended);
            Assert.IsFalse(independent.Ended);
        }

        [Test]
        public void DisintegrateImmunityPrecedesTheChargeBranchAndIgnoresUnresistable()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program(34);
            spell.Components.Insert(0, new SpellComponent { Type = SpellComponentType.ChargeNBranch, Cost = 2 });
            target.Body.CritterFlags2 = 0x2000;
            Assert.AreEqual(CastResult.Resisted, Cast(caster, spell, target).Result);
            Assert.Zero(caster.Stats.FatigueDamage);
            Assert.IsTrue(Casting.Cast(caster, spell, target, options: CastOptions.Unresistable).Ok);
            Assert.AreEqual(2, caster.Stats.FatigueDamage);
        }

        [Test]
        public void EmptyAreaSucceedsAndRedirectedSummonDoesNotSaveAgainstItsOwnSetup()
        {
            NpcCharacter caster = Critter(), summon = Critter();
            summon.Body.Resistances = new[] { 0, 0, 0, 0, 100 };
            Casting.Rng = new MinimumRandom();
            Spell spell = Program();
            Casting.ResolveStageTargets = (run, stage) => System.Array.Empty<SpellTargetRow>();
            Assert.IsTrue(Cast(caster, spell, caster).Ok);
            Casting.ResolveStageTargets = (run, stage) => new[] { new SpellTargetRow(null, Vector2Int.zero) };
            Casting.ResolveComponentTargets = (run, component) => new[] { summon.Body };
            var outcome = Cast(caster, spell, caster);
            Assert.IsTrue(outcome.Ok);
            Assert.AreEqual(1, summon.Effects.Active.Count);
            Assert.IsFalse(outcome.Instance.Resistance.ContainsKey(summon));
        }

        [Test]
        public void RequiredSpellFlags_RequireEveryBit()
        {
            NpcCharacter caster = Critter();
            Spell spell = Program();
            spell.Components[0].Targets.RequiredSpellFlags = 0x18;
            caster.Body.SpellFlags = 0x8;
            Assert.AreEqual(CastResult.Ok, Cast(caster, spell, caster).Result, "the component is filtered after the save");
            Assert.AreEqual(0, caster.Effects.Active.Count);
            caster.Body.SpellFlags = 0x18;
            Assert.AreEqual(CastResult.Ok, Cast(caster, spell, caster).Result);
            Assert.AreEqual(1, caster.Effects.Active.Count);
        }

        [Test]
        public void Reflection_UsesTheLastRequestAndRestoresSourceAfterTheRow()
        {
            NpcCharacter caster = Critter(), owner = Critter(), target = Critter();
            var shield = Casting.Maintenance.Add(owner, target, Program(2));
            Casting.SetObjectFlag(shield, target.Body, "obj_f_spell_flags", 0x2000, true);
            Casting.BeginPresentation = run => true;
            Spell spell = Program();
            spell.FatigueCost = 2;
            var outcome = Cast(caster, spell, target);
            Assert.IsTrue(SpellResources.CanPay(owner, spell, 7));
            WorldObject observed = null;
            Casting.ResolveComponentTargets = (run, component) =>
            {
                observed = run.SourceObject;
                return new[] { run.CurrentTargetObject };
            };
            Assert.AreEqual(CastResult.Ok, Casting.ResumeBegin(outcome.Instance));
            Assert.AreSame(target.Body, observed);
            Assert.AreSame(caster.Body, outcome.Instance.SourceObject);
            Assert.AreEqual(7, owner.Stats.FatigueDamage);
        }

        [Test]
        public void SelfResistanceUsesTheInvocationParentEvenWhenItsThrowerIsTheTarget()
        {
            NpcCharacter actor = Critter();
            WorldObject item = Critter().Body;
            item.Critter = null;
            item.Type = ObjectType.Weapon;
            actor.Body.Resistances = new[] { 0, 0, 0, 0, 100 };
            Casting.Rng = new MinimumRandom();
            Spell spell = Program();
            actor.Spells.Learn(spell);
            Assert.AreEqual(CastResult.Resisted, Casting.CastObject(actor, spell, actor.Body, sourceItem: item,
                itemTrigger: 0x00800000, origin: new SpellOrigin(item, item, actor.Body)).Result);
            Assert.AreEqual(CastResult.Ok, Casting.CastObject(actor, spell, actor.Body).Result);
        }

        [Test]
        public void AnonymousReflectionRestoresAnEmptySourceAfterEachRow()
        {
            NpcCharacter target = Critter();
            target.Body.SpellFlags = 0x2000;
            Spell spell = Program();
            var run = Casting.BeginPaidCast(null, spell, target, options: CastOptions.AnonymousSource);
            run.TargetObject = target.Body;
            Casting.ExecuteBegin(run);
            Assert.IsTrue(run.Reflected);
            Assert.IsTrue(run.AnonymousSource);
            Assert.IsFalse(run.SourceObject);
        }

        [Test]
        public void ResistanceReadsTheRawFieldOnCrittersAndScenery()
        {
            NpcCharacter caster = Critter(), target = Critter();
            WorldObject armor = Critter().Body;
            armor.Type = ObjectType.Armor;
            armor.InvLocation = 1000;
            armor.ArmorResist = new[] { 0, 0, 0, 0, 100 };
            target.Body.EnsureInventory();
            target.Body.Inventory.Add(armor);
            Casting.Rng = new MinimumRandom();
            Spell spell = Program();
            Assert.IsTrue(Cast(caster, spell, target).Ok);
            WorldObject scenery = Critter().Body;
            scenery.Type = ObjectType.Scenery;
            scenery.Critter = null;
            scenery.Resistances = new[] { 0, 0, 0, 0, 100 };
            Assert.AreEqual(CastResult.Resisted, Casting.CastObject(caster, spell, scenery).Result);
            spell.ResistStat = (int)Stat.Willpower;
            spell.MaintainPeriod = 2;
            SpellResistOutcome result = SpellRules.ResistRoll(spell, false, false, 100, 0, 8, true, Casting.Rng);
            Assert.AreEqual(106, result.DamageReductionPercent);
        }

        [Test]
        public void Reflection_ChargesShieldOwnerOncePerTargetProgram()
        {
            NpcCharacter caster = Critter(), shieldOwner = Critter(), target = Critter();
            Spell shield = Program(2);
            shield.Components.Clear();
            shield.Components.Add(new SpellComponent
            {
                Type = SpellComponentType.ObjFlag,
                FlagField = "obj_f_spell_flags",
                FlagMask = 0x2000,
                FlagOn = true
            });
            Cast(shieldOwner, shield, target);
            Spell spell = Program();
            spell.FatigueCost = 3;
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.Effect, EffectNum = 161 });
            int before = shieldOwner.Stats.Fatigue;
            Cast(caster, spell, target);
            Assert.AreEqual(before - 3, shieldOwner.Stats.Fatigue);
            Assert.AreEqual(2, caster.Effects.Active.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnresistableInvocation_BypassesTimerScheduling_AndRunsEnd(bool definitionNoResist)
        {
            NpcCharacter caster = Critter();
            Spell spell = Program();
            spell.NoResist = definitionNoResist;
            caster.Spells.Learn(spell);
            CastOutcome cast = Casting.Cast(caster, spell, caster,
                options: definitionNoResist ? CastOptions.None : CastOptions.Unresistable);
            Assert.AreEqual(CastResult.Ok, cast.Result);
            Assert.IsTrue(cast.Instance.Ended);
            Assert.AreEqual(0, Casting.Maintenance.Active.Count);
        }

        [TestCase(4, 8, 3, 602)]
        [TestCase(8, 4, 3, 602)]
        [TestCase(8, 8, 5, 0)]
        [TestCase(4, 8, 3, 601, 1)]
        [TestCase(8, 8, 5, 601, 1)]
        public void ResistedUpkeepChecksTheExtraChargeEvenWhenTerminating(int intelligence, int will,
            int debit, int warning, int fatigue = 20)
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            spell.MinWillpower = 5;
            spell.MaintainPeriod = 1;
            spell.MaintainCost = 2;
            target.Body.Resistances = new[] { 0, 0, 0, 0, 51 };
            Casting.Rng = new MinimumRandom();
            MaintainedSpell run = Cast(caster, spell, target).Instance;
            caster.Stats.SetBase(Stat.Intelligence, intelligence);
            caster.Stats.SetBase(Stat.Willpower, will);
            caster.Stats.FatigueDamage = caster.Stats.MaxFatigue - fatigue;
            int message = 0;
            Casting.ConcentrationLost = _ => message = 602;
            Casting.MaintainTerminated = _ => message = 601;
            try
            {
                Casting.Maintenance.Tick(1);
                Assert.AreEqual(fatigue - debit, caster.Stats.Fatigue);
                Assert.AreEqual(warning, message);
                Assert.AreEqual(warning != 0, run.Ended);
            }
            finally
            {
                Casting.ConcentrationLost = null;
                Casting.MaintainTerminated = null;
            }
        }

        [Test]
        public void ResistedMaintain_PaysBaseUpkeepThenTheAdditionalNativeCharge()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            spell.MaintainPeriod = 1;
            spell.MaintainCost = 2;
            target.Body.Resistances = new[] { 0, 0, 0, 0, 51 };
            Casting.Rng = new MinimumRandom(); // 51 resistance minus d100=1 gives50percent
            CastOutcome cast = Cast(caster, spell, target);
            int before = caster.Stats.Fatigue;
            Casting.Maintenance.Tick(1);
            Assert.AreEqual(before - 5, caster.Stats.Fatigue); //2 + (2 + max(1, 2*50/100))
            Assert.IsFalse(cast.Instance.Ended);
        }

        [Test]
        public void ProjectileArrival_StartsBeginPayloadAndDuration_ExactlyOnce()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            Casting.BeginPresentation = run => true;
            CastOutcome cast = Cast(caster, spell, target);
            Assert.IsTrue(cast.Instance.PendingBegin);
            Assert.AreEqual(0, target.Effects.Active.Count);
            Casting.Maintenance.Tick(100);
            Assert.IsFalse(cast.Instance.Ended);
            Assert.AreEqual(CastResult.Ok, Casting.ResumeBegin(cast.Instance));
            Assert.AreEqual(1, target.Effects.Active.Count);
            Assert.AreEqual(CastResult.NoTarget, Casting.ResumeBegin(cast.Instance));
            Assert.AreEqual(1, target.Effects.Active.Count);
            Casting.Maintenance.Tick(10);
            Assert.AreEqual(0, target.Effects.Active.Count);
        }

        [Test]
        public void SaveGraph_DoesNotResurrectAnEffectAlreadyRemovedByTheSpellProgram()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            spell.Components.Add(new SpellComponent
            {
                Stage = SpellStage.Maintain,
                Type = SpellComponentType.Effect,
                EffectNum = 161,
                Remove = true
            });
            spell.DurationTriggerCount = 1;
            CastOutcome cast = Cast(caster, spell, target);
            Casting.Maintenance.Tick(10);
            Assert.AreEqual(0, target.Effects.Active.Count);
            Assert.AreEqual(1, cast.Instance.EffectBindings.Count); // identity history may retain a removed reference
            List<ActiveSpellRecord> records = SpellSaveMapper.CaptureRuns(Casting.Maintenance, "test", Vector2Int.zero, 1);
            Assert.AreEqual(1, records.Count);
            Assert.AreEqual(0, records[0].Effects.Count);
        }

        [Test]
        public void SavedPendingGraphIds_AreReservedBeforeNewCasts()
        {
            NpcCharacter caster = Critter();
            Casting.Maintenance.ReserveIdsThrough(700);
            Assert.AreEqual(701, Cast(caster, Program(), caster).Instance.Id);
        }

        [Test]
        public void MaintainSlotFailure_HappensAfterCostAndBeginPayload()
        {
            NpcCharacter caster = Critter();
            for (int id = 1; id <= 2; id++)
            {
                Spell active = Program(id);
                active.MaintainPeriod = 10;
                Cast(caster, active, caster);
            }
            Spell overflow = Program(3);
            overflow.MaintainPeriod = 10;
            overflow.FatigueCost = 2;
            overflow.Components.Add(new SpellComponent { Type = SpellComponentType.Damage, Min = 1, Max = 1 });
            int fatigue = caster.Stats.Fatigue, hp = caster.Stats.Hp;
            CastOutcome cast = Cast(caster, overflow, caster);
            Assert.AreEqual(CastResult.TooManyMaintained, cast.Result);
            Assert.AreEqual(fatigue - 2, caster.Stats.Fatigue);
            Assert.AreEqual(hp - 1, caster.Stats.Hp);
            Assert.AreEqual(2, Casting.Maintenance.CountFor(caster));
            Assert.IsTrue(cast.Instance.Ended);
        }

        [Test]
        public void FreeMaintainedSpell_BypassesOrdinaryUpkeep_ButStillPaysResistanceSurcharge()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            spell.MaintainPeriod = 1;
            spell.MaintainCost = 2;
            target.Body.Resistances = new[] { 0, 0, 0, 0, 51 };
            Casting.Rng = new MinimumRandom();
            caster.Spells.Learn(spell);
            int before = caster.Stats.Fatigue;
            Casting.Cast(caster, spell, target, options: CastOptions.Free);
            Casting.Maintenance.Tick(1);
            Assert.AreEqual(before - 3, caster.Stats.Fatigue); // native FREE skips basecharge, not sub_453370
        }

        [Test]
        public void SaveGraph_RestoresAnonymousSourceTimersAndExactEffectBindingWithoutRecasting()
        {
            NpcCharacter caster = Critter(), target = Critter();
            Spell spell = Program();
            caster.Spells.Learn(spell);
            CastOutcome cast = Casting.Cast(caster, spell, target,
                options: CastOptions.Free | CastOptions.AnonymousSource);
            cast.Instance.UpkeepResistance = 27;
            cast.Instance.LastResourceCost = 13;
            Casting.Maintenance.Tick(3);
            List<ActiveSpellRecord> records = SpellSaveMapper.CaptureRuns(Casting.Maintenance, "test", Vector2Int.zero, 1);
            Casting.Maintenance.End(cast.Instance);
            int before = caster.Stats.Fatigue;
            Casting.Maintenance = new SpellMaintenance();
            MaintainedSpell restored = SpellSaveMapper.RestoreRun(records[0], Casting.Maintenance,
                id => spell, oid => oid == caster.Body.Oid ? caster.Body : oid == target.Body.Oid ? target.Body : null);
            Assert.IsNotNull(restored);
            Assert.IsNull(restored.SourceObject);
            Assert.AreEqual(27, restored.UpkeepResistance);
            Assert.AreEqual(13, restored.LastResourceCost);
            Assert.AreEqual(7, restored.Timer);
            Assert.AreEqual(before, caster.Stats.Fatigue);
            Assert.AreEqual(1, target.Effects.Active.Count);
            Assert.AreEqual(restored.Id, target.Effects.Active[0].SpellInstanceId);
            Assert.AreSame(target, restored.EffectBindings[0].Target);
            Casting.Maintenance.Tick(7);
            Assert.AreEqual(0, target.Effects.Active.Count);
        }

        [Test]
        public void ConsumedScroll_PendingProjectileRestoresWithoutTheDestroyedSourceOrAnotherCharge()
        {
            NpcCharacter caster = Critter(), target = Critter();
            var itemObject = new GameObject("scroll");
            _objects.Add(itemObject);
            WorldObject scroll = itemObject.AddComponent<WorldObject>();
            scroll.Type = ObjectType.Scroll;
            scroll.Oid = "consumed-scroll";
            scroll.SpellMana = 1;
            Spell spell = Program();
            spell.FatigueCost = 5;
            Casting.BeginPresentation = run => true;
            int fatigue = caster.Stats.Fatigue;
            CastOutcome cast = Casting.Cast(caster, spell, target, sourceItem: scroll);
            Assert.IsTrue(cast.Instance.PendingBegin);
            Assert.AreEqual(0, scroll.SpellMana);
            Assert.AreEqual(0, target.Effects.Active.Count);
            Casting.DetachSourceItem(scroll);
            Object.DestroyImmediate(itemObject);
            List<ActiveSpellRecord> records = SpellSaveMapper.CaptureRuns(Casting.Maintenance, "test", Vector2Int.zero, 1);
            Assert.IsNull(records[0].SourceItemOid);
            Assert.IsNull(records[0].SourceObjectOid);
            Casting.Maintenance = new SpellMaintenance();
            MaintainedSpell restored = SpellSaveMapper.RestoreRun(records[0], Casting.Maintenance,
                id => spell, oid => oid == caster.Body.Oid ? caster.Body : oid == target.Body.Oid ? target.Body : null);
            Assert.IsNotNull(restored);
            Assert.AreSame(caster, restored.Caster);
            Assert.IsTrue(restored.PendingBegin);
            Assert.IsTrue(restored.AnonymousSource);
            Assert.AreEqual(5, restored.LastResourceCost);
            Assert.AreEqual(CastResult.Ok, Casting.ResumeBegin(restored));
            Assert.AreEqual(1, target.Effects.Active.Count);
            Assert.AreEqual(fatigue, caster.Stats.Fatigue);
            Assert.AreEqual(CastResult.NoTarget, Casting.ResumeBegin(restored));
            Assert.AreEqual(1, target.Effects.Active.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FullHeal_ResurrectionVetoRunsBeforeHealthChanges(bool permit)
        {
            NpcCharacter caster = Critter(), target = Critter();
            target.Body.IsDead = true;
            target.Stats.HpDamage = target.Stats.MaxHp;
            target.Stats.PoisonLevel = 50;
            target.Stats.FatigueDamage = 3;
            int before = target.Stats.HpDamage;
            var spell = new Spell { Id = 1, Target = SpellTarget.Other };
            spell.Components.Add(new SpellComponent
            {
                Type = SpellComponentType.Heal,
                DamageType = 1,
                DamageFlags = 3
            }); // FULL | RESURRECT; FULL supplies only normal healing in native combat_heal.
            int callbacks = 0;
            Casting.ExecuteWorldComponent = (run, component, obj) =>
            {
                callbacks++;
                Assert.AreEqual(before, target.Stats.HpDamage);
                if (!permit) return;
                target.Body.IsDead = false;
                target.Stats.HpDamage = target.Stats.MaxHp - 1;
            };
            Cast(caster, spell, target);
            Assert.AreEqual(1, callbacks);
            Assert.AreEqual(permit ? 0 : before, target.Stats.HpDamage);
            Assert.AreEqual(50, target.Stats.PoisonLevel);
            Assert.AreEqual(3, target.Stats.FatigueDamage);
        }

        [Test]
        public void DetachedScroll_RechecksParentMasteryAtEachDeadlineWithoutChargingTheParent()
        {
            NpcCharacter caster = Critter();
            var item = new GameObject("scroll");
            _objects.Add(item);
            WorldObject scroll = item.AddComponent<WorldObject>();
            scroll.Type = ObjectType.Scroll;
            scroll.SpellMana = 1;
            Spell spell = Program();
            spell.MaintainPeriod = 5;
            spell.MaintainCost = 2;
            bool mastered = true;
            Casting.IsCollegeMastered = (parent, definition) => mastered && parent == caster && definition == spell;
            MaintainedSpell run = Casting.Cast(caster, spell, caster, sourceItem: scroll).Instance;
            Casting.DetachSourceItem(scroll);
            int fatigue = caster.Stats.Fatigue;
            Assert.AreEqual(10, run.Timer);
            Casting.Maintenance.Tick(10);
            Assert.AreEqual(10, run.Timer);
            mastered = false;
            Casting.Maintenance.Tick(9);
            Assert.AreEqual(1, run.Timer);
            Casting.Maintenance.Tick(1);
            Assert.AreEqual(5, run.Timer);
            Assert.AreEqual(fatigue, caster.Stats.Fatigue);
        }

        [Test]
        public void ConsumedMaintainedSource_UsesFiniteAnonymousBudgetWithoutChargingItsParent()
        {
            NpcCharacter caster = Critter(), target = Critter();
            var itemObject = new GameObject("maintained scroll");
            _objects.Add(itemObject);
            WorldObject scroll = itemObject.AddComponent<WorldObject>();
            scroll.Type = ObjectType.Scroll;
            scroll.SpellMana = 1;
            Spell spell = Program();
            spell.FatigueCost = 2;
            spell.MaintainPeriod = 1;
            spell.MaintainCost = 2;
            Casting.BeginPresentation = run => true;
            MaintainedSpell run = Casting.Cast(caster, spell, target, sourceItem: scroll).Instance;
            Casting.DetachSourceItem(scroll);
            Casting.ResumeBegin(run);
            int fatigue = caster.Stats.Fatigue;
            Assert.AreEqual(8, run.RemainingTriggers);
            Casting.Maintenance.Tick(7);
            Assert.IsFalse(run.Ended);
            Assert.AreEqual(1, run.RemainingTriggers);
            Casting.Maintenance.Tick(1);
            Assert.IsTrue(run.Ended);
            Assert.AreEqual(fatigue, caster.Stats.Fatigue);
            Assert.AreEqual(0, target.Effects.Active.Count);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void TraitChanges_RemainAfterInstantRetirement_AndRevertAfterDuration(int duration)
        {
            NpcCharacter caster = Critter();
            Spell spell = Program(duration: duration);
            spell.Components.Clear();
            spell.Components.Add(new SpellComponent { Type = SpellComponentType.Trait, TraitField = "art_num" });
            uint original = caster.Body.ArtId;
            Casting.ExecuteWorldComponent = (run, component, target) =>
            {
                run.Traits.Add(new SpellTraitBinding { Target = target, Field = "art_num", OriginalValue = unchecked((int)target.ArtId) });
                target.ArtId = 123;
            };
            int reversals = 0;
            Casting.RestoreTrait = binding =>
            {
                binding.Target.ArtId = unchecked((uint)binding.OriginalValue);
                reversals++;
            };
            MaintainedSpell run = Cast(caster, spell, caster).Instance;
            Assert.AreEqual(123, caster.Body.ArtId);
            Casting.Maintenance.Tick(1);
            Assert.IsTrue(run.Ended);
            Assert.AreEqual(duration == 0 ? 123u : original, caster.Body.ArtId);
            Assert.AreEqual(duration == 0 ? 0 : 1, reversals);
        }
    }
}
