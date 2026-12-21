using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SpellSaveTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();

        [SetUp]
        public void SetUp()
        {
            Casting.Maintenance = null;
            Casting.FlagChanged = null;
            Casting.ReadObjectFlags = null;
            Casting.WriteObjectFlags = null;
            Casting.RestoreTrait = null;
            Casting.IsCollegeMastered = null;
            Casting.ExecuteWorldComponent = null;
        }

        [TearDown]
        public void TearDown()
        {
            Casting.Maintenance = null;
            Casting.FlagChanged = null;
            foreach (GameObject obj in _objects) if (obj) Object.DestroyImmediate(obj);
            _objects.Clear();
        }

        private WorldObject Body(string oid)
        {
            var go = new GameObject("SpellSaveTests");
            go.SetActive(false);
            _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Oid = oid;
            body.Type = ObjectType.Npc;
            body.Critter = new NpcCharacter(body, CritterStats.Default(), 0);
            return body;
        }

        [TestCase(0, 0, 4, 0)]
        [TestCase(25, 0, 4, -1)]
        [TestCase(24, 0, 4, 25)]
        [TestCase(1, 0, 0, 2)]
        [TestCase(4, 4, 4, 5)]
        [TestCase(4, -4, 4, 9)]
        [TestCase(5, 0, 2, 11)]
        public void Flight_UsesTenPixelSamplesAndNativeStepCount(int x, int y, int speed, int expected)
            => Assert.AreEqual(expected, SpellVfx.SpellFlightTicks(new Vector2Int(x, y), speed));

        [Test]
        public void SlotReuse_AndReversedBindingKeepFirstMatchAndHudHoles()
        {
            WorldObject first = Body("first"), second = Body("second"), target = Body("target");
            var spell = new Spell { Id = 15, MaintainPeriod = 10 };
            var before = new SpellMaintenance();
            var retired = before.Add(first.Critter, target.Critter, spell);
            var older = before.Add(second.Critter, target.Critter, spell);
            older.HudSlot = 3;
            before.End(retired);
            var reused = before.Add(first.Critter, target.Critter, spell);
            Assert.AreEqual(0, reused.Slot);
            Assert.AreNotEqual(retired.Id, reused.Id);
            reused.ProjectileTicks = 11;
            reused.ProjectileElapsed = 0.14f;
            var saved = Json(SpellSaveMapper.CaptureRuns(before, "map", default, 100));
            var after = new SpellMaintenance();
            foreach (var record in saved) after.ReserveSlot(record.Id, record.Slot, record.HudSlot);
            var byId = new Dictionary<string, WorldObject> { { "first", first }, { "target", target }, { "second", second } };
            var bound = SpellSaveMapper.RestoreRun(saved[1], after, id => spell, oid => byId[oid]);
            Assert.AreEqual(3, bound.HudSlot);
            Assert.AreEqual(2, after.Add(second.Critter, target.Critter, spell).Slot);
            var rebound = SpellSaveMapper.RestoreRun(saved[0], after, id => spell, oid => byId[oid]);
            Assert.AreSame(rebound, after.Active[0]);
            Assert.AreEqual(11, rebound.ProjectileTicks);
            Assert.AreEqual(0.14f, rebound.ProjectileElapsed);
            Assert.IsTrue(after.StopSpell(target, 15));
            Assert.IsTrue(rebound.Ended);
            Assert.IsFalse(bound.Ended);
            Assert.AreEqual(12, Json(new WorldSaveData { SelectedSpellCollege = 12 }.Clone()).SelectedSpellCollege);
        }

        [Test]
        public void SlotPool_RefusesOverflowAndReleasesHoles()
        {
            var maintenance = new SpellMaintenance();
            var spell = new Spell { Id = 15, MaintainPeriod = 10 };
            for (int i = 0; i < 512; i++) Assert.AreEqual(i, maintenance.Add(null, null, spell).Slot);
            Assert.IsNull(maintenance.Add(null, null, spell));
            maintenance.End(maintenance.Active[256]);
            Assert.AreEqual(256, maintenance.Add(null, null, spell).Slot);
        }

        private static T Json<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));

        [Test]
        public void SummonSaveKeepsPhysicalIdAndInstanceAllegianceWithoutEditingPrototype()
        {
            WorldObject npc = Body("summon");
            int[] prototype = npc.StatBase = new int[24];
            npc.SetBaseAlignment(-37);
            npc.Faction = 0;
            npc.PrototypeNumber = 28330;
            SpellObjectRecord copy = Json(SpellSaveMapper.CaptureObject(npc, "test", default, 100));
            Assert.AreEqual(0, prototype[19]);
            Assert.AreEqual(-37, copy.BaseAlignment);
            Assert.AreEqual(0, copy.Faction);
            Assert.AreEqual(28330, copy.Proto);
            var old = JsonConvert.DeserializeObject<SpellObjectRecord>("{'Proto':4031}");
            Assert.AreEqual(4031, old.Proto);
            Assert.IsNull(old.Faction);
            Assert.IsNull(old.BaseAlignment);
        }

        [Test]
        public void JsonGraphRestoresMultipleTargetsAndExactOwnershipWithoutPayingOrRolling()
        {
            WorldObject caster = Body("caster"), first = Body("first"), second = Body("second"), item = Body("item");
            var spell = new Spell { Id = 7, DurationPeriod = 20 };
            Casting.Maintenance = new SpellMaintenance();
            MaintainedSpell run = Casting.Maintenance.Add(caster.Critter, first.Critter, spell, item, 321);
            run.TargetTile = new Vector2Int(3, -4);
            run.Timer = 7.5f;
            run.RemainingTriggers = 2;
            run.Stage = SpellStage.Maintain;
            run.Reflected = true;
            run.ParentAptitude = 100;
            run.SourceAptitude = 0;
            run.LastResourceCost = 6;
            run.UpkeepResistance = 25;
            foreach (WorldObject target in new[] { first, second })
            {
                Effect effect = Effect.StatMod("Owned strength", Stat.Strength, 3, EffectCause.Spell);
                effect.SpellInstanceId = run.Id;
                effect.Source = spell;
                effect.Modifiers = new[] { new EffectModifier { Attribute = "speed", Operation = EffectOperation.Percent, Value = 50 } };
                target.Critter.Effects.Add(effect);
                run.EffectBindings.Add(new SpellEffectBinding { Target = target.Critter, Effect = effect });
                Casting.Maintenance.IncludeTarget(run, target.Critter);
            }
            run.Resistance[second.Critter] = new SpellResistOutcome { DamageReductionPercent = 25 };
            run.Traits.Add(new SpellTraitBinding { Target = second, Field = "art_num", OriginalValue = 123 });
            Casting.SetObjectFlag(run, second, "obj_f_spell_flags", 0x80000, true);
            var origin = new Vector2Int(128, 256);
            ActiveSpellRecord saved = Json(SpellSaveMapper.CaptureRuns(Casting.Maintenance, "map", origin, 100)[0]);
            Assert.That(saved.TargetX, Is.EqualTo(131));
            Assert.That(saved.TargetY, Is.EqualTo(252));
            foreach (SpellEffectBinding binding in run.EffectBindings) binding.Target.Effects.Remove(binding.Effect);
            Casting.Maintenance = new SpellMaintenance();
            var byId = new Dictionary<string, WorldObject>
            {
                [caster.Oid] = caster,
                [first.Oid] = first,
                [second.Oid] = second,
                [item.Oid] = item
            };
            int fatigue = caster.Critter.Stats.Fatigue;
            MaintainedSpell restored = SpellSaveMapper.RestoreRun(saved, Casting.Maintenance,
                id => spell, oid => byId[oid], new Vector2Int(64, 192));
            Assert.That(restored.Id, Is.EqualTo(321));
            Assert.AreEqual(100, restored.ParentAptitude);
            Assert.Zero(restored.SourceAptitude);
            Assert.That(restored.TargetTile, Is.EqualTo(new Vector2Int(67, 60)));
            Assert.That(restored.SourceItem, Is.SameAs(item));
            Assert.That(restored.SourceObject, Is.SameAs(item));
            Assert.That(restored.Timer, Is.EqualTo(7.5f));
            Assert.That(restored.RemainingTriggers, Is.EqualTo(2));
            Assert.That(restored.Resistance[second.Critter].DamageReductionPercent, Is.EqualTo(25));
            Assert.That(restored.Traits[0].OriginalValue, Is.EqualTo(123));
            Assert.That(restored.OwnedFlags[0].Target, Is.SameAs(second));
            Assert.That(restored.EffectBindings.Count, Is.EqualTo(2));
            Assert.That(second.Critter.Effects.Active[0].Source, Is.SameAs(spell));
            Assert.That(second.Critter.Effects.Active[0].SpellInstanceId, Is.EqualTo(321));
            Assert.That(second.Critter.Effects.Active[0].Modifiers[0].Operation, Is.EqualTo(EffectOperation.Percent));
            Assert.That(caster.Critter.Stats.Fatigue, Is.EqualTo(fatigue));
            Assert.That(SpellSaveMapper.CaptureEffects(second.Critter), Is.Empty);
            Assert.That(SpellSaveMapper.RestoreRun(saved, Casting.Maintenance, id => spell, oid => byId[oid]), Is.SameAs(restored));
            Assert.That(second.Critter.Effects.Active.Count, Is.EqualTo(1));
            Assert.That(Casting.Maintenance.Add(caster.Critter, first.Critter, spell).Id, Is.GreaterThan(321));
        }

        [Test]
        public void MissingGraphReferenceDefersTheWholeRestoreWithoutPartiallyApplyingEffects()
        {
            WorldObject target = Body("target");
            var saved = new ActiveSpellRecord { Id = 15, Spell = 3, CasterOid = target.Oid, TargetOid = target.Oid };
            saved.Effects.Add(new SpellEffectRecord
            {
                TargetOid = target.Oid,
                Effect = SpellSaveMapper.CaptureEffect(Effect.StatMod("buff", Stat.Strength, 5))
            });
            saved.Flags.Add(new SpellFlagRecord { TargetOid = "unloaded", Field = "obj_f_spell_flags", Mask = 1 });
            var maintenance = new SpellMaintenance();
            Assert.That(SpellSaveMapper.RestoreRun(Json(saved), maintenance, id => new Spell { Id = id, DurationPeriod = 30 },
                oid => oid == target.Oid ? target : null), Is.Null);
            Assert.That(maintenance.Active, Is.Empty);
            Assert.That(target.Critter.Effects.Active, Is.Empty);
        }

        [Test]
        public void SnapshotCloneOwnsItsEffectArraysGenericModifiersAndVisualTimers()
        {
            var world = new WorldSaveData
            {
                ActiveSpells = new List<ActiveSpellRecord> { new ActiveSpellRecord() },
                SpellVisuals = new List<SpellVisualRecord> { new SpellVisualRecord { Spell = 3, TargetOid = "corpse",
                    Loop = true, Elapsed = 4.5f, LastDamageTurn = 123 } }
            };
            Effect effect = Effect.StatMod("buff", Stat.Strength, 5);
            effect.Modifiers = new[] { new EffectModifier { Attribute = "rf", Operation = EffectOperation.Minimum, Value = 95 } };
            world.ActiveSpells[0].Effects.Add(new SpellEffectRecord { Effect = SpellSaveMapper.CaptureEffect(effect) });
            WorldSaveData copy = Json(world.Clone());
            world.ActiveSpells[0].Effects[0].Effect.StatDeltas[0] = 99;
            world.ActiveSpells[0].Effects[0].Effect.Modifiers[0].Value = 1;
            world.SpellVisuals[0].Elapsed = 0;
            Assert.That(copy.ActiveSpells[0].Effects[0].Effect.StatDeltas[0], Is.EqualTo(5));
            Assert.That(copy.ActiveSpells[0].Effects[0].Effect.Modifiers[0].Value, Is.EqualTo(95));
            Assert.That(copy.SpellVisuals[0].Elapsed, Is.EqualTo(4.5f));
            Assert.That(copy.SpellVisuals[0].LastDamageTurn, Is.EqualTo(123));
        }

        [Test]
        public void PlayerPermanentFlagsAndOriginalGenderSurviveMorphCaptureAndJson()
        {
            WorldObject body = Body("player");
            var pc = new PlayerCharacter(body, CritterStats.Default());
            body.Critter = pc;
            body.ObjectFlags = 0;
            body.SpellFlags = 0x2000000;
            body.CritterFlags2 = 0x400;
            body.ArtId = (uint)Arcanum.Formats.Art.ArtId.TypeMonster << 28;
            var save = new PlayerSaveData { Female = false };
            PlayerSaveMapper.Capture(pc, save);
            save = Json(save.Clone());
            Assert.That(save.ObjectFlags, Is.Zero);
            Assert.That(save.Female, Is.False, "monster species bits must not replace the player's original gender");
            body.ObjectFlags = 99;
            body.SpellFlags = 0;
            body.CritterFlags2 = 0;
            body.ArtId = 0;
            PlayerSaveMapper.Apply(save, pc);
            Assert.That(body.ArtId, Is.EqualTo((uint)Arcanum.Formats.Art.ArtId.TypeMonster << 28));
            Assert.That(body.ObjectFlags, Is.Zero);
            Assert.That(body.SpellFlags, Is.EqualTo(0x2000000u));
            Assert.That(body.CritterFlags2, Is.EqualTo(0x400u));
            PlayerSaveMapper.Apply(new PlayerSaveData(), pc);
            Assert.That(body.SpellFlags, Is.EqualTo(0x2000000u), "legacy null flags retain authored defaults");
        }

        [Test]
        public void TravellingPermanentVisualUsesCurrentMapAndSupersedesItsQueuedOldMapCopy()
        {
            var scene = new GameObject("visual map test");
            scene.SetActive(false);
            _objects.Add(scene);
            ArcanumSectorDemo world = scene.AddComponent<ArcanumSectorDemo>();
            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ArcanumSectorDemo).GetField("_mapFolder", Private).SetValue(world, "maps/new");
            WorldObject target = Body("traveller");
            var saved = new SpellVisualRecord { Map = "maps/old", TargetOid = target.Oid, Spell = 5, Slot = 3, Loop = true };
            typeof(ArcanumSectorDemo).GetMethod("QueueStandaloneSpellVisuals", Private)
                .Invoke(world, new object[] { new List<SpellVisualRecord> { saved } });
            System.Type visualType = typeof(ArcanumSectorDemo).GetNestedType("SpellVisual", BindingFlags.NonPublic);
            object visual = System.Activator.CreateInstance(visualType);
            visualType.GetField("Run").SetValue(visual, new MaintainedSpell { Ended = true, Spell = new Spell { Id = 5 } });
            visualType.GetField("Target").SetValue(visual, target);
            visualType.GetField("Saved").SetValue(visual, saved);
            ((System.Collections.IList)typeof(ArcanumSectorDemo).GetField("_spellVisuals", Private).GetValue(world)).Add(visual);
            var records = (List<SpellVisualRecord>)typeof(ArcanumSectorDemo).GetMethod("CaptureStandaloneSpellVisuals", Private)
                .Invoke(world, null);
            Assert.That(records.Count, Is.EqualTo(1));
            Assert.That(records[0].Map, Is.EqualTo("maps/new"));
            Assert.That(records[0].TargetOid, Is.EqualTo(target.Oid));
        }

        [Test]
        public void ConsumedItemReferencesDoNotStrandASameFrameSavedSpellGraph()
        {
            WorldObject caster = Body("caster"), survivor = Body("survivor"), item = Body("consumed");
            item.Type = ObjectType.Weapon;
            var spell = new Spell { Id = 7, DurationPeriod = 20 };
            Casting.Maintenance = new SpellMaintenance();
            MaintainedSpell run = Casting.Maintenance.Add(caster.Critter, item.Critter, spell, item, 321);
            Casting.Maintenance.IncludeTarget(run, survivor.Critter);
            run.SummonedObjects.Add(item);
            run.Traits.Add(new SpellTraitBinding { Target = item, Field = "art_num", OriginalValue = 123 });
            Casting.SetObjectFlag(run, item, "obj_f_spell_flags", 0x80000, true);
            Casting.SetObjectFlag(run, survivor, "obj_f_spell_flags", 0x80000, true);
            run.Timer = 7.5f;
            var items = new WorldItemStore();
            items.MarkRemoved(item); // It is still a live Unity object until end-of-frame destruction.
            ActiveSpellRecord saved = Json(SpellSaveMapper.CaptureRuns(Casting.Maintenance, "map", default, 100)[0]);
            Assert.AreEqual(item.Oid, saved.TargetOid);
            Assert.IsTrue(item);

            SpellSaveMapper.RemoveDeletedReferences(saved, items.IsRemoved);

            Assert.IsNull(saved.TargetOid);
            Assert.IsNull(saved.SourceItemOid);
            Assert.IsNull(saved.SourceObjectOid);
            Assert.IsTrue(saved.AnonymousSource);
            Assert.IsEmpty(saved.SpawnedObjects);
            Assert.IsEmpty(saved.Traits);
            Assert.AreEqual(1, saved.Flags.Count);
            Assert.AreEqual(survivor.Oid, saved.Flags[0].TargetOid);
            var live = new Dictionary<string, WorldObject> { [caster.Oid] = caster, [survivor.Oid] = survivor };
            Casting.Maintenance = new SpellMaintenance();
            MaintainedSpell restored = SpellSaveMapper.RestoreRun(saved, Casting.Maintenance, id => spell,
                oid => live.TryGetValue(oid, out WorldObject obj) ? obj : null);
            Assert.IsNotNull(restored);
            Assert.AreEqual(321, restored.Id);
            Assert.AreEqual(7.5f, restored.Timer);
            Assert.Contains(survivor.Critter, restored.Targets);
        }

        [Test]
        public void DisarmDropsTheActualWieldedItemAndLeavesUnwornInventoryAlone()
        {
            var scene = new GameObject("spell world test");
            scene.SetActive(false);
            _objects.Add(scene);
            ArcanumSectorDemo world = scene.AddComponent<ArcanumSectorDemo>();
            var state = new WorldState();
            typeof(ArcanumSectorDemo).GetField("_worldState", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(world, state);
            WorldObject target = Body("target"), weapon = Body("weapon"), other = Body("loose");
            state.RegisterByOid(target);
            weapon.Type = ObjectType.Weapon;
            weapon.InvLocation = EquipmentSlots.LocOf(EquipmentSlots.Weapon);
            weapon.ParentOid = target.Oid;
            weapon.ObjectFlags = 0x1100;
            target.EnsureInventory().Add(weapon);
            target.Inventory.Add(other);
            var component = new SpellComponent { Type = SpellComponentType.Damage, DamageFlags = 0x2000 };
            var run = new MaintainedSpell { Caster = target.Critter, Spell = new Spell() };
            typeof(ArcanumSectorDemo).GetMethod("ExecuteSpellWorldComponent", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(world, new object[] { run, component, target });
            Assert.That(target.Inventory, Is.EqualTo(new[] { other }));
            Assert.That(weapon.ParentOid, Is.Null);
            Assert.That(weapon.InvLocation, Is.EqualTo(-1));
            Assert.That(weapon.ObjectFlags & 0x1100, Is.Zero);
            Assert.That(weapon.View.enabled, Is.True);
        }

        [Test]
        public void WorldOverlayRetainsExplicitCureManaDebtAndPermanentFlagChanges()
        {
            WorldObject source = Body("npc");
            source.Critter.Stats.PoisonLevel = 100;
            source.ManaStore = 20;
            var store = new WorldDeltas();
            store.OnMaterialized(source, "map");
            source.Critter.Stats.PoisonLevel = 0;
            source.Critter.Stats.PoisonDamageSeconds = 9f;
            source.Critter.Stats.PoisonRecoverySeconds = 67f;
            source.ManaStore = 0;
            source.ManaRechargeDebt = 20;
            source.ManaRechargeElapsed = 11.5f;
            source.SpellFlags = 0x02000000;
            source.ObjectFlags = 0x100;
            source.CritterFlags2 = 0x400;
            source.PortalFlags = 5;
            source.ContainerFlags = 7;
            source.SceneryFlags = 0x10;
            store.Flush(source);
            var data = new WorldSaveData();
            store.WriteTo(data);
            data = Json(data);
            ObjectDelta delta = data.Maps["map"]["npc"];
            Assert.That(delta.IsEmpty, Is.False);
            Assert.That(delta.PoisonLevel, Is.Zero);
            Assert.That(delta.ManaStore, Is.Zero);
            WorldObject target = Body("npc");
            target.Critter.Stats.PoisonLevel = 100;
            target.ManaStore = 20;
            var loaded = new WorldDeltas();
            loaded.LoadFrom(data);
            loaded.OnMaterialized(target, "map");
            Assert.That(target.Critter.Stats.PoisonLevel, Is.Zero);
            Assert.That(target.Critter.Stats.PoisonDamageSeconds, Is.EqualTo(9));
            Assert.That(target.Critter.Stats.PoisonRecoverySeconds, Is.EqualTo(67));
            Assert.That(target.ManaStore, Is.Zero);
            Assert.That(target.ManaRechargeDebt, Is.EqualTo(20));
            Assert.That(target.ManaRechargeElapsed, Is.EqualTo(11.5f));
            Assert.That(target.SpellFlags, Is.EqualTo(0x02000000u));
            Assert.That(target.ObjectFlags, Is.EqualTo(0x100u));
            Assert.That(target.CritterFlags2, Is.EqualTo(0x400u));
            Assert.That(target.PortalFlags, Is.EqualTo(5));
            Assert.That(target.ContainerFlags, Is.EqualTo(7));
            Assert.That(target.SceneryFlags, Is.EqualTo(0x10));
        }
    }
}
