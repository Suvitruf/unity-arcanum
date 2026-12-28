using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Saves;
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
            _demo = _root.AddServed<ArcanumSectorDemo>();
            _world = new WorldState();
            _demo.Map = new LoadedMap(null, _world);
            _sectors = _demo.Map.Sectors;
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

        [Test]
        public void LegacyCallsFollowSavedOwnersAndPreserveExplicitAddresses()
        {
            _demo.Map = new LoadedMap("home", _world);
            var save = new WorldSaveData
            {
                Map = "home",
                WorldItems = new List<WorldItemRecord>
                {
                    new WorldItemRecord { Oid = "wand", Map = "home", ParentOid = "bag", Item = new ItemRecord { ManaRechargeDebt = 2 } },
                    new WorldItemRecord { Oid = "bag", Map = "home", ParentOid = "npc", Item = new ItemRecord() },
                    new WorldItemRecord { Oid = "lost", Removed = true },
                },
                ScriptCalls = new List<ScriptCallRecord>
                {
                    new ScriptCallRecord { TriggererOid = "wand", AttacheeOid = WorldDeltas.SectorObjectKey(1234, 5) },
                    new ScriptCallRecord { TriggererOid = "npc", TriggerSector = 42, AttacheeOid = "lost" },
                    new ScriptCallRecord { TriggererOid = "away", AttacheeOid = "PLAYER" },
                    new ScriptCallRecord { TriggererOid = "native", AttacheeOid = "sbad." },
                }
            };
            var actors = Field<Dictionary<string, WorldActorRecord>>("_worldActors");
            actors["npc"] = new WorldActorRecord { Map = "home", X = 128, Y = 255, Actor = new FollowerRecord(), WaitUntilMs = -1 };
            actors["away"] = new WorldActorRecord { Map = "mine", X = 8, Y = 8, Actor = new FollowerRecord() };
            Field<WorldItemStore>("_worldItems").LoadFrom(save);
            Call("RestoreScriptCalls", save);
            Call("RecoverEventLocations", new Dictionary<string, Vector2Int>
            {
                ["npc"] = Vector2Int.zero,
                ["lost"] = Vector2Int.zero,
                ["native"] = new Vector2Int(4, 5),
            });

            var calls = Field<ScriptTimeEvents>("_scriptTimeEvents").Pending;
            Assert.That(calls[0].TriggerSector, Is.EqualTo(SectorBlockList.Id(2, 3)));
            Assert.That(calls[0].AttacheeSector, Is.EqualTo(1234));
            Assert.That(calls[1].TriggerSector, Is.EqualTo(42));
            Assert.That(calls[1].AttacheeSector, Is.Null);
            Assert.That(calls[2].ParkedMap, Is.EqualTo("mine"));
            Assert.That(calls[2].TriggerSector, Is.Null);
            Assert.That(calls[3].TriggerSector, Is.EqualTo(SectorBlockList.Id(4, 5)));
            Assert.That(calls[3].AttacheeSector, Is.Null);
            CollectionAssert.AreEquivalent(new[] { SectorBlockList.Id(2, 3) }, Field<Dictionary<string, HashSet<long>>>("_clockSectors")["home"]);
        }

        [Test]
        public void LegacyClockIndexSkipsDeadAndRemovedActorsAndKeepsExistingMaps()
        {
            var save = new WorldSaveData();
            save.Maps["home"] = new Dictionary<string, ObjectDelta>
            {
                ["poison"] = new ObjectDelta { PoisonLevel = 5 },
                ["dead"] = new ObjectDelta { Dead = true, HpDamage = 10 },
                [WorldDeltas.SectorObjectKey(12, 1)] = new ObjectDelta { HpDamage = 10 },
                ["gone"] = new ObjectDelta { Removed = true, WaitUntilMs = 100 },
            };
            Field<WorldDeltas>("_worldDeltas").LoadFrom(save);
            var clocks = Field<Dictionary<string, HashSet<long>>>("_clockSectors");
            clocks["mine"] = new HashSet<long> { 77 };
            _demo.Map = new LoadedMap("home", _world);
            Call("RecoverEventLocations", new Dictionary<string, Vector2Int>
            {
                ["poison"] = new Vector2Int(3, 5),
                ["dead"] = Vector2Int.zero,
                ["gone"] = Vector2Int.one,
            });
            CollectionAssert.AreEquivalent(new[] { SectorBlockList.Id(3, 5) }, clocks["home"]);
            _demo.Map = new LoadedMap("mine", _world);
            Call("RecoverEventLocations", new Dictionary<string, Vector2Int>());
            CollectionAssert.AreEquivalent(new long[] { 77 }, clocks["mine"]);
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
