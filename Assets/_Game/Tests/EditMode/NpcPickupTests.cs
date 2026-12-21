using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class NpcPickupTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldObject _actor;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("NPC pickup fixture");
            _root.SetActive(false);
            _world = _root.AddComponent<ArcanumSectorDemo>();
            typeof(ArcanumSectorDemo).GetField("_worldState", Instance).SetValue(_world, new WorldState());
            _actor = Spawn("actor", ObjectType.Npc, Vector2Int.zero);
            _actor.EnsureCritter().Stats.SetBase(Stat.Perception, 10);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private WorldObject Spawn(string name, ObjectType type, Vector2Int tile)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(_root.transform, false);
            var body = obj.AddComponent<WorldObject>();
            body.Type = type;
            body.Oid = name;
            body.Tile = tile;
            body.Worth = 1;
            _world.World.Register(body);
            _world.World.RegisterByOid(body);
            return body;
        }

        private WorldObject Find(ObjectType category)
        {
            object[] args = { _actor, category, null };
            return (WorldObject)typeof(ArcanumSectorDemo).GetMethod("FindNpcPickup", Instance).Invoke(_world, args);
        }

        [Test]
        public void ClosestVisibleLooseItemWinsAheadOfJunkAndRespectsWeight()
        {
            WorldObject junk = Spawn("junk", ObjectType.Container, Vector2Int.zero);
            junk.PrototypeNumber = 3043;
            var stored = Spawn("in junk", ObjectType.Weapon, Vector2Int.zero);
            stored.ObjectFlags |= 0x1000;
            stored.ParentOid = junk.Oid;
            junk.EnsureInventory().Add(stored);
            WorldObject near = Spawn("near", ObjectType.Weapon, new Vector2Int(1, 0));
            WorldObject far = Spawn("far", ObjectType.Weapon, new Vector2Int(2, 0));
            WorldObject beyond = Spawn("beyond", ObjectType.Weapon, new Vector2Int(6, 0));
            Assert.AreSame(near, Find(ObjectType.Weapon));
            near.ItemFlags = 0x80000;
            Assert.AreSame(far, Find(ObjectType.Weapon));
            far.Weight = int.MaxValue;
            Assert.AreSame(stored, Find(ObjectType.Weapon));
            stored.Worth = 0;
            Assert.IsNull(Find(ObjectType.Weapon));
            Assert.IsTrue(beyond);
        }

        [Test]
        public void IdleSearchPrefersLooseItemsAndRespectsSleepWaitAndTheRoll()
        {
            WorldObject junk = Spawn("junk", ObjectType.Container, Vector2Int.zero);
            junk.PrototypeNumber = 3043;
            WorldObject stored = Spawn("stored", ObjectType.Food, Vector2Int.zero);
            stored.ObjectFlags |= 0x1000;
            stored.ParentOid = junk.Oid;
            junk.EnsureInventory().Add(stored);
            WorldObject loose = Spawn("loose", ObjectType.Generic, Vector2Int.zero);
            Assert.IsFalse(_world.TryIdlePickup(_actor, 2));
            _actor.CritterFlags |= 0x1000;
            Assert.IsFalse(_world.TryIdlePickup(_actor, 1));
            _actor.CritterFlags &= ~0x1000;
            _actor.NpcFlags |= WorldObject.OnfAiWaitHere;
            Assert.IsFalse(_world.TryIdlePickup(_actor, 1));
            _actor.NpcFlags &= ~WorldObject.OnfAiWaitHere;
            Assert.IsTrue(_world.TryIdlePickup(_actor, 1));
            Assert.IsFalse(_world.TryIdlePickup(_actor, 1));
            Step(_actor);
            Assert.AreEqual(_actor.Oid, loose.ParentOid);
            Assert.AreEqual(junk.Oid, stored.ParentOid);
        }

        [Test]
        public void TwoRequestsForOneItemTransferOnlyOnce()
        {
            WorldObject rival = Spawn("rival", ObjectType.Npc, Vector2Int.zero);
            WorldObject item = Spawn("sword", ObjectType.Weapon, Vector2Int.zero);
            _actor.NpcFlags = rival.NpcFlags = 0x02000000;
            Assert.IsTrue(_world.TryStartNpcPickup(_actor));
            Assert.IsTrue(_world.TryStartNpcPickup(rival));
            Step(rival);
            Step(_actor);
            Assert.AreEqual(rival.Oid, item.ParentOid);
            CollectionAssert.AreEqual(new[] { item }, rival.Inventory);
            Assert.IsFalse(_actor.Inventory?.Contains(item) ?? false);
            Assert.IsFalse(_world.IsNpcPickupPending(_actor));
            Assert.IsFalse(_world.IsNpcPickupPending(rival));
        }

        [Test]
        public void AQueuedItemSurvivesItsPileDisappearing()
        {
            WorldObject pile = Spawn("pile", ObjectType.Container, Vector2Int.zero);
            pile.PrototypeNumber = ArcanumSectorDemo.JunkPilePrototype;
            WorldObject item = Spawn("sword", ObjectType.Weapon, Vector2Int.zero);
            _world.NotifyItemMoved(item, pile);
            _actor.NpcFlags = 0x02000000;
            Assert.IsTrue(_world.TryStartNpcPickup(_actor));
            // Model the completed collapse. The live pile destruction uses deferred Unity destruction.
            pile.Inventory.Clear();
            item.ParentOid = null;
            _world.NotifyItemDropped(item, pile.Tile);
            _world.World.Deregister(pile);
            Object.DestroyImmediate(pile.gameObject);
            Step(_actor);
            Assert.AreEqual(_actor.Oid, item.ParentOid);
            Assert.IsFalse(_world.IsNpcPickupPending(_actor));
        }

        [Test]
        public void NeitherDeletionNorAConversationCanCompleteAPickupRemotely()
        {
            WorldObject item = Spawn("sword", ObjectType.Weapon, new Vector2Int(2, 0));
            _actor.NpcFlags = 0x02000000;
            Assert.IsTrue(_world.TryStartNpcPickup(_actor));
            _actor.GetComponent<ScriptedSkillController>().FinishNow();
            Assert.IsNull(item.ParentOid);
            Assert.IsFalse(_world.IsNpcPickupPending(_actor));
            _actor.NpcFlags = 0x02000000;
            Assert.IsTrue(_world.TryStartNpcPickup(_actor));
            item.ObjectFlags |= 1;
            Step(_actor);
            Assert.IsNull(item.ParentOid);
            Assert.IsFalse(_world.IsNpcPickupPending(_actor));
        }

        private static void Step(WorldObject actor)
        {
            var goal = actor.GetComponent<ScriptedSkillController>();
            typeof(ScriptedSkillController).GetMethod("Update", Instance).Invoke(goal, null);
        }

        [Test]
        public void IdleEquipmentRequestDoesNotNeedTheRandomRollAndWaitsForSight()
        {
            Spawn("armour", ObjectType.Armor, Vector2Int.zero);
            _actor.NpcFlags = 0x04000000;
            _actor.CritterFlags |= 0x80;
            Assert.IsFalse(_world.TryIdlePickup(_actor, 100));
            Assert.AreEqual(0x04000000, _actor.NpcFlags);
            _actor.CritterFlags &= ~0x80;
            Assert.IsTrue(_world.TryIdlePickup(_actor, 100));
            Assert.AreEqual(0, _actor.NpcFlags);
        }

        [Test]
        public void PickupUsesTheAmmoRequestFirstAndCompletesOnlyAtItsActualCell()
        {
            WorldObject weapon = Spawn("weapon", ObjectType.Weapon, Vector2Int.zero);
            WorldObject ammo = Spawn("ammo", ObjectType.Ammo, Vector2Int.zero);
            _actor.NpcFlags = 0x0E000000;
            bool began = (bool)typeof(ArcanumSectorDemo).GetMethod("TryStartNpcPickup", Instance).Invoke(_world, new object[] { _actor });
            Assert.IsTrue(began);
            Assert.AreEqual(0x06000000, _actor.NpcFlags);
            var goal = _actor.GetComponent<ScriptedSkillController>();
            Assert.IsTrue(goal.Busy);
            typeof(ScriptedSkillController).GetMethod("Update", Instance).Invoke(goal, null);
            Assert.AreEqual(_actor.Oid, ammo.ParentOid);
            Assert.IsNull(weapon.ParentOid);
            Assert.IsFalse(goal.Busy);
            Assert.AreNotEqual(0, _actor.NpcFlags & 0x40);
        }
    }
}
