using System.Collections.Generic;
using System.Reflection;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class ActorTraversalTests
    {
        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldState _state;
        private WorldObject _actor;
        private ActorTraversal _movement;
        private const uint DoorArt = (3u << 28) | (1u << 11) | (1u << 10);
        private static readonly Vector2Int Origin = new Vector2Int(10, 10);
        private static readonly Vector2Int East = Origin + Vector2Int.right;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("movement test");
            _root.SetActive(false);
            _world = _root.AddServed<ArcanumSectorDemo>();
            _state = new WorldState();
            _world.Map = new LoadedMap(null, _state);
            _state.MarkSectorLoaded(Vector2Int.zero);
            _actor = Place(ObjectType.Pc, Origin, (uint)ArtId.TypeCritter << 28);
            _movement = _world.MovementFor(_actor, false);
        }

        [Test]
        public void TownLegLimitUsesTheWalkedLengthAndResetsAtEachWaypoint()
        {
            for (int i = 1; i <= 3; i++) _state.MarkSectorLoaded(new Vector2Int(i, 0));
            Vector2Int end = Origin + 200 * Vector2Int.right;
            Assert.IsTrue(Pathfinding.CanPlotTownLeg(Origin, end, _movement));
            Assert.IsFalse(Pathfinding.CanPlotTownLeg(Origin, end + Vector2Int.right, _movement));
            Assert.IsTrue(Pathfinding.CanPlotTownLeg(end, end + Vector2Int.right, _movement));
            Assert.IsFalse(Pathfinding.CanPlotTownLeg(Origin, Origin, _movement));

            for (int y = 0; y <= 18; y++) _state.BlockTerrain(new Vector2Int(East.x, y));
            Vector2Int near = East + Vector2Int.right;
            Assert.Greater(Pathfinding.FindPath(Origin, near, _movement).Count, 13);
            Assert.IsFalse(Pathfinding.CanPlotTownLeg(Origin, near, _movement));
        }

        [TestCase(0u, -1)]
        [TestCase(0x20u, 50)]
        [TestCase(0x4030u, 20)]
        [TestCase(0x30u, 0)]
        public void LivingInterveningCrittersAffectSightButNotTheTargetTile(uint flags, int cover)
        {
            WorldObject middle = Place(ObjectType.Npc, East);
            middle.ObjectFlags = flags;
            WorldObject target = Place(ObjectType.Npc, East + Vector2Int.right);
            _actor.transform.position = IsoProjection.TileToWorld(Origin.x, Origin.y, 100f);
            target.transform.position = IsoProjection.TileToWorld(target.Tile.x, target.Tile.y, 100f);
            Assert.AreEqual(cover, _world.SightCover(_actor, target));
            Assert.AreEqual(cover < 0, _world.SightBlocked(Origin, target.Tile, target));
            Assert.IsFalse(_world.SightBlocked(Origin, East, null));
            middle.IsDead = true;
            Assert.AreEqual(0, _world.SightCover(_actor, target));
        }

        [Test]
        public void SightIncludesThePlayerWithoutAddingItToThePickingIndex()
        {
            var player = new GameObject("local player");
            player.transform.SetParent(_root.transform, false);
            var body = player.AddComponent<WorldObject>();
            body.Type = ObjectType.Pc;
            _state.TrackPlayerSector(body, East);
            Assert.IsTrue(_world.SightBlocked(Origin, East + Vector2Int.right, null));
            Assert.IsNull(_state.ObjectsAt(East));
            _state.TrackPlayerSector(body, East + Vector2Int.up);
            Assert.IsFalse(_world.SightBlocked(Origin, East + Vector2Int.right, null));
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private WorldObject Place(ObjectType type, Vector2Int tile, uint art = 0)
        {
            var go = new GameObject(type.ToString());
            go.transform.SetParent(_root.transform, false);
            var obj = go.AddComponent<WorldObject>();
            obj.Type = type;
            obj.Tile = tile;
            obj.ArtId = art;
            _state.Register(obj);
            return obj;
        }

        [Test]
        public void BlockedEncounterSlot_SkipsBodiesButNotHiddenCritters()
        {
            typeof(ArcanumSectorDemo).GetField("_playerObject", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_world, _actor);
            _actor.Tile = Vector2Int.zero;
            Place(ObjectType.Npc, Vector2Int.right).IsDead = true;
            Place(ObjectType.Npc, Vector2Int.right * 2).Off = true;
            var meetings = new RandomEncounters(_world, null, null, null, null, null);
            Assert.That(meetings.FreeTiles(5)[0], Is.EqualTo(Vector2Int.right * 2));
            _state.BlockTerrain(Vector2Int.right * 6);
            Assert.That(meetings.FreeTiles(5), Is.Empty);
            Assert.That(meetings.FreeTiles(8), Is.Empty);
            _actor.Off = true;
            Assert.That(meetings.FreeTiles(8), Is.EqualTo(new[] { Vector2Int.zero }));
            Assert.That(meetings.FreeTiles(5), Is.EqualTo(new[] { Vector2Int.zero }));
        }

        [Test]
        public void ScriptedSearchMatchesExhaustiveRoutesForBlockedAndOffMapTargets()
        {
            // On a rectangular open sector with scenery blockers the callback grid is equivalent
            // to actor traversal and retains the exhaustive search, including the original tie order.
            var blockers = new HashSet<Vector2Int>();
            bool Open(int x, int y) => x >= 0 && x < 64 && y >= 0 && y < 64 && !blockers.Contains(new Vector2Int(x, y));
            void Block(Vector2Int tile)
            {
                if (blockers.Add(tile)) Place(ObjectType.Scenery, tile);
            }

            var goal = new Vector2Int(17, 15);
            foreach (Vector2Int delta in IsoProjection.DirDelta) Block(goal + delta);
            Block(new Vector2Int(5, 6));
            foreach (Vector2Int destination in new[]
            {
                goal, new Vector2Int(5, 6), new Vector2Int(13, -2), new Vector2Int(-3, -2),
                new Vector2Int(70, 19), new Vector2Int(91, 28), new Vector2Int(20, 17)
            })
            {
                foreach (int budget in new[] { 8, 48, 96, 4000 })
                    CollectionAssert.AreEqual(Pathfinding.FindPathToward(Origin, destination, Open, budget),
                        Pathfinding.FindPathToward(Origin, destination, _movement, budget), $"{destination}, budget {budget}");
            }
        }

        [Test]
        public void ScriptedSearchPreservesLongDetoursAndRechecksNewlyLoadedSectors()
        {
            for (int y = 0; y < 40; y++) Place(ObjectType.Scenery, new Vector2Int(12, y));
            var target = new Vector2Int(14, 10);
            List<Vector2Int> path = Pathfinding.FindPathToward(Origin, target, _movement, 4000);
            Assert.AreEqual(target, path[path.Count - 1]);
            Assert.IsTrue(path.Contains(new Vector2Int(12, 40)));

            var beyond = new Vector2Int(9, -5);
            path = Pathfinding.FindPathToward(Origin, beyond, _movement, 4000);
            Assert.AreEqual(new Vector2Int(9, 0), path[path.Count - 1]);
            _state.MarkSectorLoaded(Vector2Int.down);
            path = Pathfinding.FindPathToward(Origin, beyond, _movement, 4000);
            Assert.AreEqual(beyond, path[path.Count - 1]);
        }

        [Test]
        public void AnEnclosedRoomRetainsItsNearestEndpointWithoutExhaustingTheSearch()
        {
            for (int k = 20; k <= 31; k++)
            {
                Place(ObjectType.Scenery, new Vector2Int(k, 20));
                Place(ObjectType.Scenery, new Vector2Int(k, 31));
                Place(ObjectType.Scenery, new Vector2Int(20, k));
                Place(ObjectType.Scenery, new Vector2Int(31, k));
            }
            var destination = new Vector2Int(25, 25);
            int expanded = 0;
            void Observe(Vector2Int start, Vector2Int goal, Vector2Int end, int count) => expanded = count;
            Pathfinding.TowardSearch += Observe;
            try
            {
                List<Vector2Int> path = Pathfinding.FindPathToward(Origin, destination, _movement, 4000);
                Assert.AreEqual(new Vector2Int(25, 19), path[path.Count - 1]);
                Assert.That(expanded, Is.InRange(1, 500));
            }
            finally
            {
                Pathfinding.TowardSearch -= Observe;
            }
        }

        [Test]
        public void AReachabilityProbeDoesNotOpenOrUnlockPortals()
        {
            WorldObject door = Place(ObjectType.Portal, East, DoorArt);
            door.PortalFlags = 3;
            Assert.IsFalse(_movement.TryStep(Origin, East, out _));
            Assert.IsTrue(_movement.MayApproach(Origin, East));
            Assert.IsFalse(door.IsOpen);
            Assert.AreEqual(3, door.PortalFlags);
            door.PortalOpenable = false;
            Assert.IsFalse(_movement.MayApproach(Origin, East));
        }

        [Test]
        public void BackoffTriesTheOppositeRayThenItsNativeNeighborOrder()
        {
            Vector2Int danger = Origin + Vector2Int.right;
            List<Vector2Int> path = Pathfinding.FindBackoffPath(Origin, danger, 4, _movement);
            Assert.AreEqual(Origin + 3 * Vector2Int.left, path[2]);
            _state.BlockTerrain(Origin + Vector2Int.left);
            path = Pathfinding.FindBackoffPath(Origin, danger, 4, _movement);
            Assert.AreEqual(Origin + 3 * IsoProjection.DirDelta[2], path[2]);
            foreach (Vector2Int dir in IsoProjection.DirDelta) _state.BlockTerrain(Origin + dir);
            Assert.IsEmpty(Pathfinding.FindBackoffPath(Origin, danger, 4, _movement));
        }

        [Test]
        public void WallBlocksItsEdgeFromEitherSideAndBothDiagonalDecompositions()
        {
            WorldObject wall = Place(ObjectType.Wall, East, (1u << 28) | (1u << 11));
            Assert.IsFalse(_movement.TryStep(Origin, East, out _));
            Assert.IsFalse(_movement.TryStep(East, Origin, out _));
            Assert.IsTrue(_movement.CanStand(East.x, East.y));
            Assert.IsTrue(_movement.TryStep(East, East + Vector2Int.up, out _));
            Assert.IsFalse(_movement.TryStep(Origin, East + Vector2Int.up, out _));
            wall.SpellFlags = 0x100000; // Passwall
            Assert.IsTrue(_movement.TryStep(Origin, East + Vector2Int.up, out _));
            _state.BlockTerrain(East);
            Assert.IsTrue(_movement.TryStep(Origin, East + Vector2Int.up, out _));
            Assert.IsFalse(_movement.TryStep(Origin, East, out _));
        }

        [TestCase(ObjectType.Scenery)]
        [TestCase(ObjectType.Container)]
        [TestCase(ObjectType.Portal)]
        public void AThingBehindAWallIsReachedByAShortWayRoundOnly(ObjectType type)
        {
            WorldObject thing = Place(type, East);
            thing.IsOpen = true;
            Assert.IsFalse(_movement.WallCutsOff(Origin, thing));
            WorldObject wall = Place(ObjectType.Wall, East, (1u << 28) | (1u << 11));
            Assert.IsTrue(_movement.WallCutsOff(Origin, thing));
            Assert.IsFalse(_movement.WallCutsOff(East + Vector2Int.right, thing));

            List<Vector2Int> round = Pathfinding.FindPathToUse(Origin, thing, _movement);
            Assert.IsNotEmpty(round);
            Assert.IsFalse(_movement.WallCutsOff(round[round.Count - 1], thing));

            // A long wall leaves no way of nine steps or less.
            for (int y = 1; y < 24; y++)
                if (y != East.y) _state.BlockTerrain(new Vector2Int(East.x, y));
            Assert.IsEmpty(Pathfinding.FindPathToUse(Origin, thing, _movement));
            wall.SpellFlags = 0x100000; // Passwall
            Assert.IsFalse(_movement.WallCutsOff(Origin, thing));
        }

        [Test]
        public void AnActorAlreadyOnTheTargetTileHasNoApproachStep()
        {
            Assert.IsEmpty(Pathfinding.FindPathAdjacent(Origin, Origin, _movement));
            Assert.IsEmpty(Pathfinding.FindCombatPath(Origin, Origin, _movement, adjacent: true));
        }

        [Test]
        public void CombatOccupancyFollowsMovingAndDisappearingBodies()
        {
            WorldObject blocker = Place(ObjectType.Npc, East);
            Assert.IsFalse(_movement.TryStep(Origin, East, out _));
            Assert.IsTrue(_world.MovementFor(_actor, true).TryStep(Origin, East, out _));
            blocker.Tile += Vector2Int.up;
            Assert.IsTrue(_movement.TryStep(Origin, East, out _));
            Assert.IsFalse(_movement.TryStep(Origin, blocker.Tile, out _));
            blocker.IsDead = true;
            Assert.IsTrue(_movement.TryStep(Origin, blocker.Tile, out _));
            blocker.IsDead = false;
            blocker.Off = true;
            Assert.IsTrue(_movement.TryStep(Origin, blocker.Tile, out _));
            _state.Deregister(blocker);
            blocker.Off = false;
            Assert.IsTrue(_movement.TryStep(Origin, blocker.Tile, out _));
        }

        [Test]
        public void WindowCrossingRequiresACardinalStepAndVaultArtFamily()
        {
            Place(ObjectType.Wall, East, (1u << 28) | (1u << 11) | (10u << 14));
            Assert.IsTrue(_movement.TryStep(Origin, East, out bool window));
            Assert.IsTrue(window);
            Assert.IsFalse(_movement.TryStep(Origin, East + Vector2Int.up, out _));
            _actor.ArtId = (uint)ArtId.TypeMonster << 28; // wolf
            Assert.IsFalse(_movement.TryStep(Origin, East, out _));
            _actor.ArtId |= 2u << 23; // orc
            Assert.IsTrue(_movement.TryStep(Origin, East, out window));
            Assert.IsTrue(window);
            _actor.SpellFlags = 0x20000; // Polymorphed
            Assert.IsFalse(_movement.TryStep(Origin, East, out _));
        }

        [Test]
        public void CheaperDetourBeatsAWindowButARequiredWindowStillHasARoute()
        {
            Place(ObjectType.Wall, East, (1u << 28) | (1u << 11) | (10u << 14));
            Vector2Int goal = East + Vector2Int.right;
            List<Vector2Int> path = Pathfinding.FindCombatPath(Origin, goal, _movement);
            Assert.AreEqual(goal, path[path.Count - 1]);
            Assert.AreNotEqual(East, path[0]);
            foreach (Vector2Int offset in IsoProjection.DirDelta)
                if (offset != Vector2Int.right) _state.BlockTerrain(Origin + offset);
            CollectionAssert.AreEqual(new[] { East, goal }, Pathfinding.FindCombatPath(Origin, goal, _movement));
        }

        [Test]
        public void SpottedTrapChangesTheChosenRouteAndBothRoutesCanReachTheGoal()
        {
            WorldObject trap = Place(ObjectType.Trap, East);
            trap.ObjectFlags = 0x400; // Walkable pressure plate (OF_NO_BLOCK).
            Vector2Int goal = East + Vector2Int.right;
            CollectionAssert.AreEqual(new[] { East, goal }, Pathfinding.FindCombatPath(Origin, goal, _movement));
            trap.ObjectFlags |= 0x02000000;
            List<Vector2Int> path = Pathfinding.FindCombatPath(Origin, goal, _movement);
            Assert.AreEqual(goal, path[path.Count - 1]);
            Assert.IsFalse(path.Contains(East));
            foreach (Vector2Int offset in IsoProjection.DirDelta)
                if (offset != Vector2Int.right) _state.BlockTerrain(Origin + offset);
            CollectionAssert.AreEqual(new[] { East, goal }, Pathfinding.FindPath(Origin, goal, _movement));
        }

        [Test]
        public void TraversingOpensAnAllowedDoorAndGoesOnWhileItSwings()
        {
            WorldObject door = Place(ObjectType.Portal, East, DoorArt);
            door.View = door.gameObject.AddComponent<SpriteRenderer>();
            Assert.IsTrue(_movement.TryStep(Origin, East, out _));
            Assert.Zero((door.ArtId >> 14) & 31);
            Assert.AreEqual(MovementStep.Waiting, _movement.PrepareStep(Origin, East));
            uint openingFrame = door.ArtId;
            Assert.AreNotEqual(0u, (openingFrame >> 14) & 31);
            Assert.IsTrue(door.IsOpen && door.PortalAnimating && door.ClosesItself);
            Assert.AreEqual(MovementStep.Ready, _movement.PrepareStep(Origin, East));
            Assert.AreEqual(openingFrame, door.ArtId);
        }

        [Test]
        public void DoorChecksJamAndMagicBeforeNpcPrivilegeAndSharesKeysWithFollowers()
        {
            WorldObject npc = Place(ObjectType.Npc, Origin);
            WorldObject door = Place(ObjectType.Portal, East, DoorArt);
            door.KeyId = 42;
            door.PortalFlags = 1;
            Assert.IsTrue(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(npc, door, 5));
            Assert.IsFalse(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(_actor, door, 5));
            door.PortalFlags = 3;
            Assert.IsFalse(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(npc, door, 5));
            door.PortalFlags = 5;
            Assert.IsFalse(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(npc, door, 5));
            door.PortalFlags = 0x11;
            Assert.IsFalse(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(npc, door, 5));
            npc.Oid = "follower";
            _state.RegisterByOid(npc);
            _actor.FollowerOids = new List<string> { npc.Oid };
            WorldObject ring = Place(ObjectType.KeyRing, Origin);
            ring.KeyRingIds = new[] { 0, 7, 42 };
            npc.EnsureInventory().Add(ring);
            Assert.IsTrue(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(_actor, door, 5));
            ItemRecord saved = ItemSaveMapper.Capture(ring);
            ring.KeyRingIds = null;
            Assert.IsFalse(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(_actor, door, 5));
            ItemSaveMapper.Apply(saved.Clone(), ring);
            Assert.IsTrue(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(_actor, door, 5));
            ring.KeyRingIds = new[] { 1 };
            Assert.IsTrue(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(_actor, door, 5));
            door.KeyId = 0;
            Assert.IsFalse(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(_actor, door, 5));
        }

        [Test]
        public void OrdinaryLockPermitsLeavingAnIndoorTileInTheDirectionOfTravel()
        {
            WorldObject door = Place(ObjectType.Portal, East, DoorArt);
            door.PortalFlags = 1;
            Dictionary<Vector2Int, uint[]> terrain = _world.Map.Ground;
            var tiles = new uint[WorldState.SectorSize * WorldState.SectorSize];
            terrain[Vector2Int.zero] = tiles;
            tiles[East.y * WorldState.SectorSize + East.x] = 1u << 8; // outdoor tile
            Assert.IsTrue(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(_actor, door, 5));
            Assert.IsFalse(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(_actor, door, 1));
            door.PortalFlags |= 0x10;
            Assert.IsFalse(TestServices.PartOf<ScriptHost>(_world).CanOpenPortal(_actor, door, 5));
        }
    }
}
