using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class ThrownItemTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldObject _actor, _item;
        private System.Func<WorldObject, WorldObject, Sap, WorldObject, bool> _oldCallback;

        [SetUp]
        public void SetUp()
        {
            _oldCallback = CombatScriptCallbacks.Execute;
            _root = new GameObject("Thrown item fixture");
            _root.SetActive(false);
            _world = _root.AddComponent<ArcanumSectorDemo>();
            var state = new WorldState();
            typeof(ArcanumSectorDemo).GetField("_worldState", PrivateInstance).SetValue(_world, state);
            _actor = Body("thrower", ObjectType.Npc);
            _item = Body("projectile", ObjectType.Generic);
            _actor.EnsureCritter().Stats.SetBase(Stat.Strength, 10);
        }

        [TearDown]
        public void TearDown()
        {
            CombatScriptCallbacks.Execute = _oldCallback;
            Object.DestroyImmediate(_root);
        }

        private WorldObject Body(string name, ObjectType type)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            var body = go.AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = name;
            _world.World.RegisterByOid(body);
            return body;
        }

        [TestCase(100, SkillTraining.None, 10)]
        [TestCase(100, SkillTraining.Expert, 15)]
        [TestCase(0, SkillTraining.None, 100)]
        [TestCase(10000, SkillTraining.Expert, 1)]
        public void ThrowRangeUsesStrengthWeightAndExpertTraining(int weight, SkillTraining training, int range)
        {
            _item.Weight = weight;
            _actor.Critter.Skills.SetBasicTraining(BasicSkill.Throwing, training);
            Assert.AreEqual(range, SkillActions.ThrowingDistance(_actor.Critter, _item));
        }

        private void Restore(ThrownItemRecord flight)
        {
            ItemSaveMapper.Apply(new ItemRecord { Oid = _item.Oid, ObjectFlags = 2, Off = true, PendingThrow = flight }, _item);
            var restored = (List<WorldObject>)typeof(ArcanumSectorDemo).GetField("_restoredThrows", PrivateInstance).GetValue(_world);
            restored.Add(_item);
            typeof(ArcanumSectorDemo).GetMethod("RestoreThrownItems", PrivateInstance).Invoke(_world, null);
        }

        [TestCase(2, 10, 2, Sap.Hit)]
        [TestCase(10, 2, 3, Sap.Miss)]
        public void RestoredItemLandsOnceAndRunsTheItemCallbackAtItsFinalLocation(int target, int range, int landing, Sap sap)
        {
            var calls = new List<Sap>();
            CombatScriptCallbacks.Execute = (actor, item, attachment, extra) =>
            {
                Assert.AreSame(_actor, actor);
                Assert.AreSame(_item, item);
                Assert.AreEqual(new Vector2Int(landing, 0), item.Tile);
                Assert.IsFalse(item.Off);
                Assert.IsNull(extra);
                calls.Add(attachment);
                return true;
            };
            Restore(new ThrownItemRecord { ActorOid = _actor.Oid, LandingX = target, Range = range });
            CollectionAssert.AreEqual(new[] { sap }, calls);
            Assert.AreEqual(new Vector2Int(landing, 0), _item.Tile);
            Assert.AreSame(_item, _world.World.ByOid(_item.Oid));
            Assert.IsNull(ItemSaveMapper.Capture(_item).PendingThrow);
            Assert.IsFalse(_world.IsThrowPending(_actor));
        }

        [Test]
        public void RestoringWindupReturnsTheReservedInstanceToItsOwner()
        {
            Restore(new ThrownItemRecord { ActorOid = _actor.Oid, Preparing = true, PreviousSlot = 17 });
            Assert.AreSame(_item, _actor.Inventory[0]);
            Assert.AreEqual(17, _item.InvLocation);
            Assert.IsFalse(_item.Off);
            Assert.AreEqual(_actor.Oid, _item.ParentOid);
            Assert.IsNull(ItemSaveMapper.Capture(_item).PendingThrow);
        }

        [Test]
        public void SavedFlightCopiesOwnTheirCheckpoint()
        {
            var record = new ItemRecord { PendingThrow = new ThrownItemRecord { ActorOid = _actor.Oid, Sample = 5, Progress = 0.25f } };
            ItemSaveMapper.Apply(record, _item);
            ItemRecord copy = ItemSaveMapper.Capture(_item).Clone();
            record.PendingThrow.Sample = 9;
            Assert.AreEqual(5, copy.PendingThrow.Sample);
            copy.PendingThrow.Progress = 0.5f;
            Assert.AreEqual(0.25f, ItemSaveMapper.Capture(_item).PendingThrow.Progress);
        }

        [Test]
        public void GroundItemTriggerKeepsTheThrowerAndTheDestroySelfRecipientDistinct()
        {
            WorldObject victim = Body("victim", ObjectType.Npc);
            var run = new MaintainedSpell
            {
                Caster = _actor.Critter,
                SourceObject = _item,
                SourceItem = _item,
                CurrentTargetObject = victim,
                ItemTrigger = 0x00800000u,
                Spell = new Spell(),
            };
            var component = new SpellComponent { ApplyTargets = new SpellTargetParameters { Flags = SpellTargetFlags.Self } };
            MethodInfo resolve = typeof(ArcanumSectorDemo).GetMethod("ResolveSpellComponentTargets", PrivateInstance);
            var selected = (IEnumerable<WorldObject>)resolve.Invoke(_world, new object[] { run, component });
            CollectionAssert.AreEqual(new[] { _item }, selected);
            run.SourceItem = run.SourceObject = null; // A prior component destroyed the grenade.
            selected = (IEnumerable<WorldObject>)resolve.Invoke(_world, new object[] { run, component });
            CollectionAssert.DoesNotContain(new List<WorldObject>(selected), _actor);
        }

        [Test]
        public void GrenadeSafetyRadiusReadsTheNativeEmptySlotSentinel()
        {
            var fallback = new Spell { Id = 16 };
            fallback.StageTargets[(int)SpellStage.Begin] = new SpellTargetParameters { Radius = 2 };
            typeof(ArcanumSectorDemo).GetField("_spellCatalog", PrivateInstance).SetValue(_world, new List<Spell> { fallback });
            _item.ItemSpell = 175;
            Assert.Zero(_world.ThrowRadius(_item));
            _item.ItemSpell = -1;
            Assert.AreEqual(2, _world.ThrowRadius(_item));
        }
    }
}
