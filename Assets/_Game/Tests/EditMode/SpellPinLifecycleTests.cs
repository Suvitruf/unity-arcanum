using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SpellPinLifecycleTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldState _state;
        private SectorHandle _sector;
        private HashSet<WorldObject> _pins;
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("spell pin lifecycle");
            _root.SetActive(false);
            _world = _root.AddComponent<ArcanumSectorDemo>();
            _state = new WorldState();
            typeof(ArcanumSectorDemo).GetField("_worldState", PrivateInstance).SetValue(_world, _state);
            _pins = Field<HashSet<WorldObject>>("_pinnedSpellObjects");
            var sectorRoot = new GameObject("sector");
            sectorRoot.transform.SetParent(_root.transform, false);
            _sector = new SectorHandle { Sector = Vector2Int.zero, Root = sectorRoot };
            Field<Dictionary<Vector2Int, SectorHandle>>("_sectors").Add(Vector2Int.zero, _sector);
            _state.MarkSectorLoaded(Vector2Int.zero);
            Casting.Maintenance = new SpellMaintenance();
        }

        [TearDown]
        public void TearDown()
        {
            Casting.Maintenance = null;
            if (_root) Object.DestroyImmediate(_root);
        }

        private T Field<T>(string name) => (T)typeof(ArcanumSectorDemo).GetField(name, PrivateInstance).GetValue(_world);
        private void Release() => typeof(ArcanumSectorDemo).GetMethod("ReleaseInactiveSpellPins", PrivateInstance).Invoke(_world, null);
        private void Rebind(WorldObject body) => typeof(ArcanumSectorDemo).GetMethod("RebindPinnedSpellObject", PrivateInstance)
            .Invoke(_world, new object[] { body, _sector, body.Tile });

        private WorldObject Body(bool critter = false)
        {
            var go = new GameObject("pinned body");
            go.transform.SetParent(_root.transform, false);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = critter ? ObjectType.Npc : ObjectType.Scenery;
            body.Oid = "pin:" + go.GetInstanceID();
            if (critter) body.Critter = new NpcCharacter(body, CritterStats.Default(), 0);
            _state.Register(body);
            _state.RegisterByOid(body);
            _pins.Add(body);
            return body;
        }

        [Test]
        public void TemporaryNpc_WaitsForAiAndReattachesIfSectorComesBack()
        {
            WorldObject body = Body(true);
            body.CritterFlags |= WorldObject.OcfEncounter;
            Vector2Int far = new Vector2Int(31, 0);
            Assert.That(_world.ShouldExpireEncounter(body, far), Is.False);
            body.IsDead = true;
            Assert.That(_world.ShouldExpireEncounter(body, far), Is.False);
            _state.MarkSectorUnloaded(_sector.Sector);
            Field<Dictionary<Vector2Int, SectorHandle>>("_sectors").Clear();
            Release();
            Assert.That(_pins.Contains(body), Is.True);
            Assert.That(_world.ShouldExpireEncounter(body, Vector2Int.zero), Is.True);
            body.IsDead = false;
            Assert.That(_world.ShouldExpireEncounter(body, new Vector2Int(30, 30)), Is.False);
            Assert.That(_world.ShouldExpireEncounter(body, far), Is.True);
            typeof(Arcanum.Runtime.Combat.CombatManager).GetProperty("TurnBasedActive").SetValue(_world.Combat, true);
            Assert.That(_world.ShouldExpireEncounter(body, far), Is.False);
            _world.Combat.LeavePlayerMode();
            _state.MarkSectorLoaded(_sector.Sector);
            Field<Dictionary<Vector2Int, SectorHandle>>("_sectors").Add(_sector.Sector, _sector);
            Release();
            Assert.That(_pins, Is.Empty);
            Assert.That(_sector.Objects, Is.EqualTo(new[] { body }));
        }

        [Test]
        public void OrdinaryAmbushNpc_DoesNotExpireOutsideLoadedSectors()
        {
            WorldObject body = Body(true);
            _state.MarkSectorUnloaded(_sector.Sector);
            Assert.That(_world.ShouldExpireEncounter(body, new Vector2Int(40, 0)), Is.False);
            body.IsDead = true;
            Assert.That(_world.ShouldExpireEncounter(body, Vector2Int.zero), Is.False);
        }

        [Test]
        public void ExpiredInvocation_ReturnsObjectToLoadedSectorExactlyOnce()
        {
            WorldObject body = Body();
            MaintainedSpell run = Casting.Maintenance.Add(null, null, new Spell { DurationPeriod = 10 });
            Casting.Maintenance.IncludeObject(run, body);
            Release();
            Assert.That(body.transform.parent, Is.EqualTo(_root.transform));
            Assert.That(_pins.Contains(body), Is.True);
            Casting.Maintenance.End(run);
            Release();
            Release();
            Assert.That(body.transform.parent, Is.EqualTo(_sector.Root.transform));
            Assert.That(_sector.Objects, Is.EqualTo(new[] { body }));
            Assert.That(_state.ByOid(body.Oid), Is.SameAs(body));
            Assert.That(_pins, Is.Empty);
        }

        [Test]
        public void PartyAndPermanentObjects_KeepTheirIndependentOwnership()
        {
            WorldObject follower = Body(true), permanent = Body();
            var party = new Party();
            party.Add(follower.Critter);
            typeof(ArcanumSectorDemo).GetField("_party", PrivateInstance).SetValue(_world, party);
            Field<List<WorldObject>>("_permanentSpellObjects").Add(permanent);
            Release();
            Assert.That(follower.transform.parent, Is.EqualTo(_root.transform));
            Assert.That(permanent.transform.parent, Is.EqualTo(_root.transform));
            Assert.That(_sector.Objects, Is.Empty);
            Assert.That(_pins, Is.Empty);
        }

        [Test]
        public void ActiveCombatOwnership_IsRetainedUntilCombatEnds()
        {
            WorldObject combatant = Body(true), opponent = Body(true);
            _world.Combat.Join(combatant.Critter);
            _world.Combat.Join(opponent.Critter);
            Release();
            Assert.That(_pins.Count, Is.EqualTo(2));
            Assert.That(_sector.Objects, Is.Empty);
            _world.Combat.EndCombat();
            Release();
            Assert.That(_pins, Is.Empty);
            Assert.That(_sector.Objects.Count, Is.EqualTo(2));
        }

        [Test]
        public void LargeExpiredArea_ReleasesAtMostThirtyTwoObjectsPerPass()
        {
            for (int i = 0; i < 40; i++) Body();
            Release();
            Assert.That(_pins.Count, Is.EqualTo(8));
            Assert.That(_sector.Objects.Count, Is.EqualTo(32));
            Release();
            Assert.That(_pins, Is.Empty);
            Assert.That(_sector.Objects.Count, Is.EqualTo(40));
        }

        [TestCase(false, 0u, true)]
        [TestCase(true, 0u, false)]
        [TestCase(false, 0x400u, false)]
        [TestCase(false, 2u, false)]
        public void ActivePortalReentry_UsesCurrentOpenAndObjectFlags(bool open, uint flags, bool blocked)
        {
            WorldObject body = Body();
            body.Type = ObjectType.Portal;
            body.IsOpen = open;
            body.ObjectFlags = flags;
            body.Off = (flags & 2) != 0;
            MaintainedSpell run = Casting.Maintenance.Add(null, null, new Spell { DurationPeriod = 10 });
            Casting.Maintenance.IncludeObject(run, body);
            _state.Block(body.Tile); // authored blocking was inserted before its retained OID was found
            Rebind(body);
            Assert.That(body.transform.parent, Is.EqualTo(_sector.Root.transform));
            Assert.That(_sector.Objects, Is.EqualTo(new[] { body }));
            Assert.That(_pins, Is.Empty);
            Assert.That(_state.IsWalkable(0, 0), Is.EqualTo(!blocked));
            Assert.That(run.Ended, Is.False);
        }

        [Test]
        public void PasswallReentry_RemovesAuthoredBlockButPreservesOtherObjectsAndTerrain()
        {
            WorldObject wall = Body();
            wall.Type = ObjectType.Wall;
            wall.ObjectFlags = 0x400;
            _state.Block(wall.Tile);
            Rebind(wall);
            Assert.That(_state.IsWalkable(0, 0), Is.True);
            WorldObject other = Body(); // a separate live scenery blocker shares the tile
            Rebind(wall);
            Assert.That(_state.IsWalkable(0, 0), Is.False);
            other.ObjectFlags = 0x400;
            _state.BlockTerrain(wall.Tile);
            Rebind(wall);
            Assert.That(_state.IsWalkable(0, 0), Is.False);
            Assert.That(_state.IsTerrainBlocked(wall.Tile), Is.True);
        }

        [Test]
        public void ExpiredPortalReattachment_ReinstatesItsCurrentClosedBlock()
        {
            WorldObject body = Body();
            body.Type = ObjectType.Portal;
            Assert.That(_state.IsWalkable(0, 0), Is.True);
            Release();
            Assert.That(_state.IsWalkable(0, 0), Is.False);
            Assert.That(_sector.Blocked, Does.Contain(body.Tile));
        }

        [Test]
        public void ObjectFlagChanges_PreserveOtherBlockersAndOffDoesNotBlock()
        {
            WorldObject first = Body(), second = Body();
            MethodInfo write = typeof(ArcanumSectorDemo).GetMethod("WriteSpellObjectFlags", PrivateInstance);
            _state.Block(first.Tile);
            write.Invoke(_world, new object[] { first, "obj_f_flags", 0x400u });
            Assert.That(_state.IsWalkable(0, 0), Is.False);
            write.Invoke(_world, new object[] { second, "obj_f_flags", 2u });
            Assert.That(_state.IsWalkable(0, 0), Is.True);
            write.Invoke(_world, new object[] { first, "obj_f_flags", 0u });
            Assert.That(_state.IsWalkable(0, 0), Is.False);
            Assert.That(first.Blocks, Is.True);
        }
    }
}
