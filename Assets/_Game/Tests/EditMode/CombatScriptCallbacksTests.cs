using System;
using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Dev;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class CombatScriptCallbacksTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private CastingWorldProbe _magick;
        private CombatWorldProbe _combat;
        private int _modePreference;
        private bool _hadModePreference;

        [SetUp]
        public void SetUp()
        {
            Casting.World = _magick = new CastingWorldProbe();
            CombatScriptCallbacks.World = _combat = new CombatWorldProbe();
            _hadModePreference = PlayerPrefs.HasKey("combat.turnbased");
            _modePreference = PlayerPrefs.GetInt("combat.turnbased");
            PlayerPrefs.SetInt("combat.turnbased", 0);
        }

        [TearDown]
        public void TearDown()
        {
            Casting.World = null;
            CombatScriptCallbacks.World = null;
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
            if (_hadModePreference) PlayerPrefs.SetInt("combat.turnbased", _modePreference);
            else PlayerPrefs.DeleteKey("combat.turnbased");
        }

        private WorldObject Body(ObjectType type)
        {
            var obj = new GameObject("combat SAP " + type);
            _objects.Add(obj);
            WorldObject body = obj.AddComponent<WorldObject>();
            body.Type = type;
            return body;
        }

        private NpcCharacter Npc()
        {
            WorldObject body = Body(ObjectType.Npc);
            var critter = new NpcCharacter(body, CritterStats.Default(), 0);
            body.Critter = critter;
            return critter;
        }

        [Test]
        public void NearDeathIsReportedOnEachCrossingOfAFifthOfTheHealth()
        {
            // combat.c:1774: ratio >= 20 before the damage, < 20 after it; no "once only".
            NpcCharacter target = Npc();
            int max = target.Stats.MaxHp;
            var reported = new List<WorldObject>();
            _combat.NearDeath = reported.Add;

            int toQuarter = max - max / 4 - target.Stats.HpDamage; // down to a quarter: still above the line
            Assert.IsTrue(CombatStats.TryApplyDamage(target, new[] { toQuarter, 0, 0, 0, 0 }, out _, ignoreResistance: true));
            Assert.That(reported, Is.Empty);

            int toTenth = target.Stats.Hp - max / 10;
            Assert.IsTrue(CombatStats.TryApplyDamage(target, new[] { toTenth, 0, 0, 0, 0 }, out _, ignoreResistance: true));
            CollectionAssert.AreEqual(new[] { target.Body }, reported);

            Assert.IsTrue(CombatStats.TryApplyDamage(target, new[] { 1, 0, 0, 0, 0 }, out _, ignoreResistance: true));
            Assert.AreEqual(1, reported.Count, "already below: no second report");

            target.Stats.HpDamage = 0; // healed, then struck down again
            Assert.IsTrue(CombatStats.TryApplyDamage(target, new[] { max - max / 10, 0, 0, 0, 0 }, out _, ignoreResistance: true));
            Assert.AreEqual(2, reported.Count);
        }

        [Test]
        public void PlayersCriticalsAreAnnouncedHitOrMiss()
        {
            var attacker = new PlayerCharacter(Body(ObjectType.Pc), CritterStats.Default());
            attacker.Body.Critter = attacker;
            NpcCharacter target = Npc(), npcAttacker = Npc();
            var seen = new List<(WorldObject attacker, WorldObject target, bool miss)>();
            _combat.CriticalByPc = (a, t, miss) => seen.Add((a, t, miss));
            Weapon fists = Weapon.Unarmed();

            CombatAction.ApplyAttack(attacker, target, fists, new AttackResult { Hit = true, Critical = false, Damage = new int[5] });
            Assert.That(seen, Is.Empty, "an ordinary hit is not a critical");
            CombatAction.ApplyAttack(attacker, target, fists, new AttackResult { Hit = true, Critical = true, Damage = new int[5] });
            CombatAction.ApplyAttack(attacker, attacker, fists, new AttackResult { Hit = true, Fumble = true, Damage = new int[5] });
            Assert.AreEqual(2, seen.Count);
            Assert.IsFalse(seen[0].miss);
            Assert.IsTrue(seen[1].miss);
            Assert.AreSame(target.Body, seen[0].target);

            CombatAction.ApplyAttack(npcAttacker, target, Weapon.Unarmed(), new AttackResult { Hit = true, Critical = true, Damage = new int[5] });
            Assert.AreEqual(2, seen.Count, "only a PC's criticals are commented on");
            var bow = new Weapon { Range = 10, Skill = WeaponSkill.Bow };
            CombatAction.ApplyAttack(attacker, target, bow, new AttackResult { Damage = new int[5] });
            Assert.AreEqual(2, seen.Count, "an ordinary miss is nothing to talk about");
            CombatAction.ApplyAttack(attacker, target, bow, new AttackResult { Hit = true, Critical = true, Damage = new int[5] });
            Assert.AreEqual(3, seen.Count, "a ranged critical hit has a witness");
            Assert.IsFalse(seen[2].miss);
        }

        [Test]
        public void TakingDamageVeto_PreventsHealthFatiguePoisonAndExperienceMutation()
        {
            var attacker = new PlayerCharacter(Body(ObjectType.Pc), CritterStats.Default());
            NpcCharacter target = Npc();
            target.Body.ExperienceWorth = 100;
            target.Body.ExperiencePool = 100;
            int calls = 0;
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                calls++;
                Assert.AreEqual(Sap.TakingDamage, sap);
                Assert.AreSame(attacker.Body, triggerer);
                Assert.AreSame(target.Body, attachee);
                Assert.IsFalse(extra);
                return false;
            };

            Assert.IsFalse(CombatStats.TryApplyDamage(target, new[] { 7, 8, 9, 10, 11 }, out int dealt, attacker));

            Assert.AreEqual(1, calls);
            Assert.AreEqual(0, dealt);
            Assert.AreEqual(0, target.Stats.HpDamage);
            Assert.AreEqual(0, target.Stats.FatigueDamage);
            Assert.AreEqual(0, target.Stats.PoisonLevel);
            Assert.AreEqual(100, target.Body.ExperiencePool);
            Assert.AreEqual(0, attacker.Xp);
        }

        [Test]
        public void TakingDamageGuard_IsGlobalAndAllowsNestedDamageWhileVetoingOnlyOuterDamage()
        {
            NpcCharacter outer = Npc(), nested = Npc();
            int calls = 0;
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                calls++;
                if (attachee != outer.Body) return true;
                Assert.AreEqual(3, CombatStats.ApplyDamage(nested, new[] { 3, 0, 0, 0, 0 }));
                return false;
            };

            Assert.AreEqual(0, CombatStats.ApplyDamage(outer, new[] { 7, 0, 0, 0, 0 }));
            Assert.AreEqual(1, calls);
            Assert.AreEqual(0, outer.Stats.HpDamage);
            Assert.AreEqual(3, nested.Stats.HpDamage);
            Assert.AreEqual(2, CombatStats.ApplyDamage(nested, new[] { 2, 0, 0, 0, 0 }));
            Assert.AreEqual(2, calls); // guard is released after the outer veto
        }

        [Test]
        public void TakingDamageGuard_ResetsWhenScriptThrows()
        {
            NpcCharacter target = Npc();
            _combat.RunScript = (triggerer, attachee, sap, extra) => throw new InvalidOperationException();
            Assert.Throws<InvalidOperationException>(() => CombatStats.ApplyDamage(target, new[] { 1, 0, 0, 0, 0 }));
            int calls = 0;
            _combat.RunScript = (triggerer, attachee, sap, extra) => { calls++; return false; };
            Assert.AreEqual(0, CombatStats.ApplyDamage(target, new[] { 1, 0, 0, 0, 0 }));
            Assert.AreEqual(1, calls);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TakingDamage_RunsBeforeInvulnerabilityAndResistance(bool invulnerable)
        {
            NpcCharacter target = Npc();
            target.Body.Invulnerable = invulnerable;
            target.Body.CritterFlags |= WorldObject.OcfAnimal; // Only monstrous NPCs can fully resist damage.
            target.Body.Resistances = new[] { 100, 0, 0, 0, 0 };
            int calls = 0;
            _combat.RunScript = (triggerer, attachee, sap, extra) => { calls++; return true; };
            Assert.AreEqual(0, CombatStats.ApplyDamage(target, new[] { 7, 0, 0, 0, 0 }));
            Assert.AreEqual(1, calls);
            Assert.AreEqual(0, target.Stats.HpDamage);
        }

        [Test]
        public void TakingDamage_CanChangeInvulnerabilityBeforeNativeGate()
        {
            NpcCharacter target = Npc();
            target.Body.Invulnerable = true;
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            { attachee.Invulnerable = false; return true; };
            Assert.AreEqual(7, CombatStats.ApplyDamage(target, new[] { 7, 0, 0, 0, 0 }));
        }

        [TestCase(0, false)]
        [TestCase(-5, false)]
        [TestCase(0, true)]
        [TestCase(-5, true)]
        public void ScriptDamageHost_NonpositiveDamageStillInvokesTakingDamage(int amount, bool unresistable)
        {
            var root = new GameObject("script damage host");
            root.SetActive(false);
            _objects.Add(root);
            ArcanumSectorDemo world = root.AddServed<ArcanumSectorDemo>();
            NpcCharacter target = Npc();
            int calls = 0;
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                calls++;
                Assert.AreSame(target.Body, attachee);
                Assert.IsFalse(triggerer);
                Assert.AreEqual(Sap.TakingDamage, sap);
                return false;
            };
            if (unresistable) TestServices.PartOf<ScriptHost>(world).DamageUnresistable(target.Body, amount, 0);
            else TestServices.PartOf<ScriptHost>(world).Damage(target.Body, amount, 0);
            Assert.AreEqual(1, calls);
            Assert.AreEqual(0, target.Stats.HpDamage);
        }

        [Test]
        public void PoisonTick_UsesAnonymousTakingDamageAndHonorsVeto()
        {
            NpcCharacter target = Npc();
            target.Stats.PoisonLevel = 600;
            int calls = 0;
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                calls++;
                Assert.IsFalse(triggerer);
                Assert.AreEqual(Sap.TakingDamage, sap);
                return false;
            };
            Assert.AreEqual(0, PoisonEffects.Tick(target, 15f));
            Assert.AreEqual(1, calls);
            Assert.AreEqual(0, target.Stats.HpDamage);
            Assert.AreEqual(600, target.Stats.PoisonLevel);
        }

        [Test]
        public void DamageSpellVeto_SkipsAdditionalDamageConditions()
        {
            NpcCharacter caster = Npc(), target = Npc();
            var run = new MaintainedSpell { Caster = caster, SourceObject = caster.Body, Spell = new Spell() };
            var component = new SpellComponent { Type = SpellComponentType.Damage, Min = 5, Max = 5, DamageFlags = 0x40 };
            int conditionCalls = 0;
            _magick.ExecuteComponent = (invocation, rule, body) => conditionCalls++;
            _combat.RunScript = (triggerer, attachee, sap, extra) => false;
            typeof(Casting).GetMethod("ApplyComponentDamage", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { run, component, target, 0 });
            Assert.AreEqual(0, target.Stats.HpDamage);
            Assert.AreEqual(0, conditionCalls);
        }

        [Test]
        public void CriticalDamage_NotifiesOnlyWornArmorInSlotOrderAndIgnoresArmorVeto()
        {
            NpcCharacter attacker = Npc(), target = Npc();
            WorldObject armor = Body(ObjectType.Armor), shield = Body(ObjectType.Armor), loose = Body(ObjectType.Armor);
            armor.InvLocation = 1000;
            shield.InvLocation = 1005;
            loose.InvLocation = 5;
            target.Body.EnsureInventory().AddRange(new[] { loose, shield, armor });
            var notified = new List<WorldObject>();
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                Assert.AreSame(attacker.Body, triggerer);
                Assert.AreEqual(attachee == target.Body ? Sap.TakingDamage : Sap.CriticalHit, sap);
                notified.Add(attachee);
                if (attachee == target.Body) { Assert.IsFalse(extra); return true; }
                Assert.AreSame(target.Body, extra);
                return false;
            };

            target.Body.CritHitChart = (int)CriticalBodyChart.Amorphous;
            System.Func<int, int, int> rng = CriticalRules.Rng;
            CriticalRules.Rng = (min, max) => max; // only the least bonus, no broken gear
            int dealt;
            try
            {
                Assert.IsTrue(CombatStats.TryApplyDamage(target, new[] { 4, 0, 0, 0, 0 }, out dealt, attacker, critical: true));
            }
            finally { CriticalRules.Rng = rng; }
            Assert.AreEqual(6, dealt);
            CollectionAssert.AreEqual(new[] { target.Body, armor, shield }, notified);
        }

        [TestCase(true, Sap.Hit, Sap.CriticalHit)]
        [TestCase(false, Sap.Miss, Sap.CriticalMiss)]
        public void AttackCallbacks_UseWeaponAndAttackerSlotsWithNativeObjectRoles(bool hit, Sap normal, Sap critical)
        {
            NpcCharacter attacker = Npc(), target = Npc();
            WorldObject weapon = Body(ObjectType.Weapon);
            var events = new List<Sap>();
            int aiCycles = 0;
            _combat.ProcessAi = body => { Assert.AreSame(target.Body, body); aiCycles++; };
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                events.Add(sap);
                if (sap == Sap.CritterHits)
                {
                    Assert.AreSame(target.Body, triggerer);
                    Assert.AreSame(attacker.Body, attachee);
                    Assert.IsFalse(extra);
                }
                else
                {
                    Assert.AreSame(attacker.Body, triggerer);
                    Assert.AreSame(weapon, attachee);
                    Assert.AreSame(target.Body, extra);
                }
                return false; // notifications do not veto an attack
            };
            CombatScriptCallbacks.AttackResolved(attacker.Body, target.Body, weapon, hit, true);
            CollectionAssert.AreEqual(hit ? new[] { normal, critical, Sap.CritterHits } : new[] { normal, critical }, events);
            Assert.AreEqual(hit ? 0 : 1, aiCycles);
        }

        [Test]
        public void WeaponResolver_PreservesExactScriptedItemIdentity()
        {
            NpcCharacter actor = Npc();
            WorldObject weapon = Body(ObjectType.Weapon);
            weapon.InvLocation = WeaponResolver.WeaponSlot;
            weapon.WeaponData = new WeaponFields();
            actor.Body.EnsureInventory().Add(weapon);
            Assert.AreSame(weapon, WeaponResolver.For(actor.Body, Weapon.Unarmed()).SourceItem);
        }

        [TestCase(typeof(NpcCombatant))]
        [TestCase(typeof(FollowerController))]
        [TestCase(typeof(PlayerController))]
        public void InventoryEquipmentChanges_RefreshControllerWeaponAndScriptIdentity(Type controllerType)
        {
            var root = new GameObject("equipment callback host");
            root.SetActive(false);
            _objects.Add(root);
            ArcanumSectorDemo world = root.AddServed<ArcanumSectorDemo>();
            var state = new WorldState();
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            world.Map = new LoadedMap(null, state);
            bool player = controllerType == typeof(PlayerController);
            WorldObject holder = Body(player ? ObjectType.Pc : ObjectType.Npc);
            holder.Oid = "HOLDER";
            holder.transform.SetParent(root.transform, false);
            holder.CritterFlags = CombatScriptCallbacks.CombatModeFlag;
            state.RegisterByOid(holder);
            Component controller = holder.gameObject.AddComponent(controllerType);
            if (controller is PlayerController hero)
            {
                typeof(ArcanumSectorDemo).GetField("_playerObject", fields).SetValue(world, holder);
                typeof(ArcanumSectorDemo).GetField("_playerCtrl", fields).SetValue(world, hero);
                hero.Init(world, world.RenderPixelsPerUnit, 0, Vector2Int.zero);
            }
            else controllerType.GetField("_world", fields).SetValue(controller, world);
            if (controller is FollowerController follower)
            {
                follower.Init(world, holder, world.RenderPixelsPerUnit);
                WorldObject enemy = Body(ObjectType.Npc);
                follower.ConsiderCombatTarget(enemy);
                Assert.AreSame(enemy, follower.CurrentTarget);
                controller = holder.GetComponent<NpcCombatant>();
            }
            else if (!player) controllerType.GetField("_self", fields).SetValue(controller, holder);
            Weapon Held() => controller is PlayerController armed ? armed.Body.Weapon
                : (Weapon)controller.GetType().GetField("_weapon", fields).GetValue(controller);
            WorldObject original = Body(ObjectType.Weapon), replacement = Body(ObjectType.Weapon);
            original.Oid = "ITEM:first";
            replacement.Oid = "ITEM:replacement";
            original.WeaponData = new WeaponFields { BonusToHit = 11 };
            replacement.WeaponData = new WeaponFields { BonusToHit = 22 };
            foreach (WorldObject item in new[] { original, replacement })
            {
                item.ParentOid = holder.Oid;
                holder.EnsureInventory().Add(item);
                state.RegisterByOid(item);
            }
            int slot = EquipmentSlots.LocOf(EquipmentSlots.Weapon);

            Assert.IsTrue(TestServices.PartOf<Packs>(world).SetLocation(original, holder, slot));
            Assert.AreSame(original, Held().SourceItem);
            Assert.AreEqual(11, Held().BonusToHit);
            Assert.IsTrue(TestServices.PartOf<Packs>(world).SetLocation(replacement, holder, slot));
            Assert.AreSame(replacement, Held().SourceItem);
            Assert.AreEqual(22, Held().BonusToHit);
            Assert.IsTrue(TestServices.PartOf<Packs>(world).SetLocation(replacement, holder, 2));
            Weapon unarmed = Held();
            Assert.IsTrue(unarmed.IsUnarmed);
            Assert.IsFalse(unarmed.SourceItem);
        }

        [Test]
        public void FightingTransitions_AreIdempotentUseDangerSourceAndMutateFlagBeforeNotification()
        {
            NpcCharacter actor = Npc(), enemy = Npc(), replacement = Npc();
            var events = new List<Sap>();
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                events.Add(sap);
                Assert.AreSame(actor.Body, attachee);
                Assert.AreSame(sap == Sap.EnterCombat ? enemy.Body : replacement.Body, triggerer);
                Assert.AreEqual(sap == Sap.EnterCombat, (attachee.NpcFlags & CombatScriptCallbacks.FightingFlag) != 0);
                return false;
            };
            CombatScriptCallbacks.SetFighting(actor.Body, enemy.Body, true);
            CombatScriptCallbacks.SetFighting(actor.Body, replacement.Body, true);
            CombatScriptCallbacks.SetFighting(actor.Body, replacement.Body, false);
            CombatScriptCallbacks.SetFighting(actor.Body, null, false);
            CollectionAssert.AreEqual(new[] { Sap.EnterCombat, Sap.ExitCombat }, events);
        }

        [Test]
        public void AiCycles_EmitRealTimeEndThenStartAndTurnBasedStartWithoutEnteringAgain()
        {
            NpcCharacter actor = Npc(), enemy = Npc();
            actor.Body.CritterFlags |= CombatScriptCallbacks.CombatModeFlag;
            var events = new List<Sap>();
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                Assert.AreSame(enemy.Body, triggerer);
                Assert.AreSame(actor.Body, attachee);
                events.Add(sap);
                return false;
            };
            CombatScriptCallbacks.AiCycle(actor.Body, enemy.Body, false);
            CombatScriptCallbacks.AiCycle(actor.Body, enemy.Body, false);
            CombatScriptCallbacks.AiCycle(actor.Body, enemy.Body, true);
            CollectionAssert.AreEqual(new[] { Sap.EndCombat, Sap.StartCombat, Sap.EndCombat, Sap.StartCombat,
                Sap.StartCombat }, events);
            actor.Body.SpellFlags = 0x10000;
            CombatScriptCallbacks.AiCycle(actor.Body, enemy.Body, false);
            Assert.AreEqual(5, events.Count);
        }

        [Test]
        public void NpcTargetChange_EntersForActualEnemyAndTemporaryDisableDoesNotExit()
        {
            NpcCharacter actor = Npc(), first = Npc(), second = Npc();
            var host = new GameObject("combat focus callback host");
            _objects.Add(host);
            host.SetActive(false);
            ArcanumSectorDemo world = host.AddServed<ArcanumSectorDemo>();
            first.Body.transform.position = IsoProjection.TileToWorld(3, 0, world.RenderPixelsPerUnit);
            second.Body.transform.position = IsoProjection.TileToWorld(1, 0, world.RenderPixelsPerUnit);
            NpcCombatant controller = actor.Body.gameObject.AddComponent<NpcCombatant>();
            var events = new List<Sap>();
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                events.Add(sap);
                if (sap == Sap.EnterCombat) Assert.AreSame(first.Body, triggerer);
                return true;
            };
            controller.Init(world, world.RenderPixelsPerUnit, first.Body);
            Assert.AreSame(first.Body, controller.CurrentTarget);
            controller.SetTarget(second.Body);
            Assert.AreSame(second.Body, controller.CurrentTarget);
            controller.enabled = false;
            CollectionAssert.AreEqual(new[] { Sap.EnterCombat }, events);
            controller.StopFighting();
            Assert.IsFalse(controller.CurrentTarget);
            CollectionAssert.AreEqual(new[] { Sap.EnterCombat, Sap.ExitCombat }, events);
        }

        [Test]
        public void TurnBasedEnd_UsesNpcSelfAndGlobalBattleEndDoesNotAliasAiCallbacks()
        {
            var player = new PlayerCharacter(Body(ObjectType.Pc), CritterStats.Default());
            NpcCharacter npc = Npc();
            var manager = new CombatManager();
            manager.Join(player);
            manager.Join(npc);
            manager.ToggleMode();
            manager.EnterPlayerMode(player);
            var events = new List<Sap>();
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                events.Add(sap);
                Assert.AreEqual(Sap.EndCombat, sap);
                Assert.AreSame(npc.Body, triggerer);
                Assert.AreSame(npc.Body, attachee);
                return true;
            };
            manager.EndTurn(); // PC subturn does not run END_COMBAT
            Assert.IsEmpty(events);
            manager.EndTurn(); // NPC subturn does
            CollectionAssert.AreEqual(new[] { Sap.EndCombat }, events);
            manager.EndCombat();
            Assert.AreEqual(1, events.Count);
        }

        [Test]
        public void EndSubturnScript_CanRemoveCurrentActorWithoutDoubleAdvanceOrRefill()
        {
            NpcCharacter first = Npc(), second = Npc(), third = Npc();
            var manager = new CombatManager();
            var pc = new PlayerCharacter(Body(ObjectType.Pc), CritterStats.Default());
            manager.EnterPlayerMode(pc);
            manager.Join(first);
            manager.Join(second);
            manager.Join(third);
            manager.ToggleMode();
            long initialSequence = manager.TurnSequence;
            _combat.RunScript = (triggerer, attachee, sap, extra) =>
            {
                if (sap == Sap.EndCombat) manager.Leave(first);
                return true;
            };
            manager.EndTurn();
            Assert.AreSame(second, manager.Current);
            Assert.AreEqual(initialSequence + 1, manager.TurnSequence);
        }
    }
}
