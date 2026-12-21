using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class FollowerSectorTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _demo;
        private WorldState _world;
        private Dictionary<Vector2Int, SectorHandle> _sectors;
        private HashSet<WorldObject> _pins;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("follower sector test");
            _root.SetActive(false);
            _demo = _root.AddComponent<ArcanumSectorDemo>();
            _world = new WorldState();
            typeof(ArcanumSectorDemo).GetField("_worldState", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_demo, _world);
            _sectors = Field<Dictionary<Vector2Int, SectorHandle>>("_sectors");
            _pins = Field<HashSet<WorldObject>>("_pinnedSpellObjects");
        }

        [TearDown]
        public void TearDown()
        {
            if (_root) Object.DestroyImmediate(_root);
        }

        [Test]
        public void DepartingFollowerUsesCurrentSectorAndKeepsNestedInventoryWithItsOwner()
        {
            SectorHandle home = Sector(Vector2Int.zero, true);
            SectorHandle destination = Sector(new Vector2Int(2, 0), true);
            WorldObject follower = Body("follower", ObjectType.Npc);
            WorldObject bag = Body("bag", ObjectType.Container);
            WorldObject item = Body("item", ObjectType.Weapon);
            follower.Inventory = new List<WorldObject> { bag };
            bag.Inventory = new List<WorldObject> { item };
            bag.ParentOid = follower.Oid;
            item.ParentOid = bag.Oid;
            home.Objects.AddRange(new[] { follower, bag, item });
            follower.Tile = Vector2Int.zero;
            Vector2Int actual = new Vector2Int(129, 2);
            follower.transform.position = IsoProjection.TileToWorld(actual.x, actual.y, _world.PixelsPerUnit);

            Call("ReturnNpcToSector", follower);

            Assert.That(follower.Tile, Is.EqualTo(actual));
            Assert.That(follower.transform.parent, Is.SameAs(destination.Root.transform));
            Assert.That(home.Objects, Is.Empty);
            CollectionAssert.AreEqual(new[] { follower }, destination.Objects);
            Assert.That(bag.transform.parent, Is.SameAs(follower.transform));
            Assert.That(item.transform.parent, Is.SameAs(bag.transform));
            Assert.That(bag.ParentOid, Is.EqualTo(follower.Oid));
            Assert.That(item.ParentOid, Is.EqualTo(bag.Oid));
            Assert.That(_world.ByOid(follower.Oid), Is.SameAs(follower));
            Assert.That(_world.ObjectsAt(actual), Does.Contain(follower));
            Assert.That(_pins, Has.No.Member(follower));
            Call("ReturnNpcToSector", follower);
            Assert.That(destination.Objects.Count, Is.EqualTo(1), "A repeated lifecycle refresh cannot duplicate handle ownership.");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void APatrolCrossingTheBoundarySurvivesItsHomeSector(bool loaded)
        {
            SectorHandle old = Sector(Vector2Int.zero, true);
            var dest = new Vector2Int(1, 0);
            SectorHandle next = loaded ? Sector(dest, true) : null;
            WorldObject body = Body("patrol", ObjectType.Npc);
            WorldObject gear = Body("gear", ObjectType.Armor);
            body.Inventory = new List<WorldObject> { gear };
            gear.ParentOid = body.Oid;
            old.Objects.AddRange(new[] { body, gear });
            body.transform.SetParent(old.Root.transform);
            body.Tile = new Vector2Int(65, 0);
            body.transform.position = IsoProjection.TileToWorld(65, 0, _world.PixelsPerUnit);
            Call("TransferDepartedNpcs", old);
            Assert.IsEmpty(old.Objects);
            Assert.AreSame(body.transform, gear.transform.parent);
            Assert.IsFalse(body.transform.IsChildOf(old.Root.transform));
            if (!loaded)
            {
                Assert.Contains(body, new List<WorldObject>(_pins));
                next = Sector(dest, true);
                Call("ReleaseInactiveSpellPins");
            }
            Assert.AreSame(next.Root.transform, body.transform.parent);
            Assert.AreSame(body, _world.ByOid(body.Oid));
            CollectionAssert.AreEqual(new[] { body }, next.Objects);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MissingOrLoadingSectorRetainsIdentityUntilExistingPinCleanupCanAttach(bool loading)
        {
            WorldObject follower = Body("waiting", ObjectType.Npc);
            follower.LeaderOid = "player";
            follower.NpcFlags |= WorldObject.OnfAiWaitHere;
            follower.WaitUntilMs = 123456;
            SectorHandle handle = loading ? Sector(Vector2Int.zero, false) : null;
            Call("ReturnNpcToSector", follower);
            Assert.That(_pins, Does.Contain(follower));
            Assert.That(follower.transform.parent, Is.SameAs(_root.transform));
            Assert.That(_world.ByOid(follower.Oid), Is.SameAs(follower));
            if (handle == null) handle = Sector(Vector2Int.zero, true);
            else _world.MarkSectorLoaded(Vector2Int.zero);
            Call("ReleaseInactiveSpellPins");
            Assert.That(_pins, Has.No.Member(follower));
            Assert.That(follower.transform.parent, Is.SameAs(handle.Root.transform));
            Assert.That(handle.Objects, Does.Contain(follower));
            Assert.That(follower.LeaderOid, Is.EqualTo("player"));
            Assert.That(follower.WaitUntilMs, Is.EqualTo(123456));
        }

        [Test]
        public void TravellingFollowerAndPermanentSummonKeepTheirExistingLifetimeOwners()
        {
            SectorHandle handle = Sector(Vector2Int.zero, true);
            WorldObject follower = Body("member", ObjectType.Npc);
            follower.IsFollower = true;
            WorldObject summon = Body("summon", ObjectType.Npc);
            Field<List<WorldObject>>("_permanentSpellObjects").Add(summon);
            Call("ReturnNpcToSector", follower);
            Call("ReturnNpcToSector", summon);
            Assert.That(handle.Objects, Is.Empty);
            Assert.That(_pins, Is.Empty);
            Assert.That(follower.transform.parent, Is.SameAs(_root.transform));
            Assert.That(summon.transform.parent, Is.SameAs(_root.transform));
        }

        private WorldObject Body(string oid, ObjectType type)
        {
            var obj = new GameObject(oid);
            obj.transform.SetParent(_root.transform);
            WorldObject body = obj.AddComponent<WorldObject>();
            body.Oid = oid;
            body.Type = type;
            body.transform.position = IsoProjection.TileToWorld(0, 0, _world.PixelsPerUnit);
            _world.Register(body);
            _world.RegisterByOid(body);
            return body;
        }

        private SectorHandle Sector(Vector2Int coordinate, bool loaded)
        {
            var root = new GameObject("sector");
            root.transform.SetParent(_root.transform);
            var handle = new SectorHandle { Sector = coordinate, Root = root };
            _sectors.Add(coordinate, handle);
            if (loaded) _world.MarkSectorLoaded(coordinate);
            return handle;
        }

        private T Field<T>(string name) => (T)typeof(ArcanumSectorDemo)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_demo);

        private void Call(string name, params object[] args) => typeof(ArcanumSectorDemo)
            .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(_demo, args);
    }
}
