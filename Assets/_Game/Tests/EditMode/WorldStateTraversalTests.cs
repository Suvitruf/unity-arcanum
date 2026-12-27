using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class WorldStateTraversalTests
    {
        [TestCase(64f)]
        [TestCase(100f)]
        [TestCase(160f)]
        public void HoverFollowsNegativeBucketsAndPreservesRegistrationTies(float ppu)
        {
            var root = new GameObject("picking");
            var sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 2, 2), Vector2.one * 0.5f, 1);
            var world = new WorldState { PixelsPerUnit = ppu };
            WorldObject Add(int x)
            {
                var obj = new GameObject().AddComponent<WorldObject>();
                obj.transform.SetParent(root.transform);
                obj.Tile = new Vector2Int(x, 0);
                obj.View = obj.gameObject.AddComponent<SpriteRenderer>();
                obj.View.sprite = sprite;
                world.Register(obj);
                return obj;
            }

            try
            {
                WorldObject first = Add(-1), second = Add(0), last = Add(-1);
                Vector3 point = Vector3.zero;
                Assert.AreSame(last, world.ObjectUnder(point));
                first.View.sortingOrder = 2;
                Assert.AreSame(first, world.ObjectUnder(point));
                Assert.AreSame(last, world.ObjectUnder(point, o => o == first));
                first.ClickThrough = true;
                last.Tile = new Vector2Int(-100, 8);
                Assert.AreSame(second, world.ObjectUnder(point));
                last.Tile = Vector2Int.zero;
                second.Tile = new Vector2Int(-1, 0);
                Assert.AreSame(last, world.ObjectUnder(point));
                using (new WorldState.RemovalBatch(world))
                {
                    world.Deregister(last);
                    Assert.AreSame(second, world.ObjectUnder(point));
                    second.gameObject.SetActive(false);
                    Assert.IsNull(world.ObjectUnder(point));
                }
                world.Register(last);
                Assert.AreSame(last, world.ObjectUnder(point));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(sprite);
            }
        }

        [TestCase(true, 0u)]
        [TestCase(false, 0x4u)]
        public void DeadAndFlatObjectsSortUnderStandingOnesUntilTheyRise(bool dead, uint flags)
        {
            var obj = new GameObject("body").AddComponent<WorldObject>();
            obj.View = obj.gameObject.AddComponent<SpriteRenderer>();
            try
            {
                obj.IsDead = dead;
                obj.ObjectFlags = flags;
                obj.SortAt(42);
                obj.RefreshSortBand();
                Assert.That(obj.View.sortingOrder, Is.EqualTo(41 - 10000));
                Assert.That(obj.PickDepth, Is.EqualTo(42));

                obj.SortAt(44);
                Assert.That(obj.View.sortingOrder, Is.EqualTo(43 - 10000));

                obj.IsDead = false;
                obj.ObjectFlags = 0;
                obj.RefreshSortBand();
                Assert.That(obj.View.sortingOrder, Is.EqualTo(44));
            }
            finally
            {
                Object.DestroyImmediate(obj.gameObject);
            }
        }

        [Test]
        public void BloodSortsUnderABodyOnlyFromItsOwnTileBackwards()
        {
            var body = new GameObject("body").AddComponent<WorldObject>();
            var blood = new GameObject("blood").AddComponent<WorldObject>();
            body.View = body.gameObject.AddComponent<SpriteRenderer>();
            blood.View = blood.gameObject.AddComponent<SpriteRenderer>();
            try
            {
                body.IsDead = true;
                body.Tile = new Vector2Int(10, 10);
                body.SortAt(42);
                blood.PrototypeNumber = ArcanumSectorDemo.PoolOfBloodPrototype;
                blood.Tile = body.Tile;
                blood.SortAt(41);
                blood.RefreshSortBand();
                Assert.That(blood.View.sortingOrder, Is.LessThan(body.View.sortingOrder));
                Assert.That(blood.PickDepth, Is.EqualTo(41));

                blood.Tile = new Vector2Int(11, 10);
                blood.SortAt(44);
                Assert.That(blood.View.sortingOrder, Is.GreaterThan(body.View.sortingOrder));
            }
            finally
            {
                Object.DestroyImmediate(body.gameObject);
                Object.DestroyImmediate(blood.gameObject);
            }
        }

        [Test]
        public void BatchedDeparturePreservesOrderAcrossTransfersAndReentry()
        {
            var root = new GameObject("retirement test");
            try
            {
                var world = new WorldState();
                var other = new WorldState();
                var first = root.AddComponent<WorldObject>();
                var moved = root.AddComponent<WorldObject>();
                var last = root.AddComponent<WorldObject>();
                var gear = root.AddComponent<WorldObject>();
                world.Register(first);
                world.Register(moved);
                world.Register(last);
                gear.Oid = first.Oid = "replacement";
                world.RegisterByOid(gear);
                world.RegisterByOid(first);
                using (new WorldState.RemovalBatch(world))
                {
                    world.Deregister(gear);
                    Assert.AreSame(first, world.ByOid(gear.Oid));
                    using (new WorldState.RemovalBatch(world))
                    {
                        other.Register(moved);
                        world.Deregister(first);
                        Assert.IsNull(world.ByOid(first.Oid));
                        CollectionAssert.AreEqual(new[] { last }, world.ObjectsAt(last.Tile));
                    }
                    world.Register(first);
                    CollectionAssert.AreEqual(new[] { last, first }, world.Objects);
                    world.Deregister(last);
                    CollectionAssert.AreEqual(new[] { first }, world.Objects);
                    world.Deregister(first);
                }
                Assert.IsEmpty(world.Objects);
                CollectionAssert.AreEqual(new[] { moved }, other.Objects);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void RemovingObjectBlock_DoesNotEraseUnderlyingTerrain()
        {
            var world = new WorldState();
            var tile = new Vector2Int(2, 3);
            world.MarkSectorLoaded(Vector2Int.zero);
            world.BlockTerrain(tile, isTileArtBlock: true);
            world.Block(tile);
            Assert.AreEqual(1, world.BlockedCount);
            world.Unblock(tile);
            Assert.IsTrue(world.IsTerrainBlocked(tile));
            Assert.IsFalse(world.IsWalkable(tile.x, tile.y));
            world.UnblockTerrain(tile);
            Assert.IsTrue(world.IsWalkable(tile.x, tile.y));
        }

        [Test]
        public void TerrainQuery_ExcludesObjectsAndPreservesSectorAndFacadeBlocks()
        {
            var world = new WorldState();
            var tile = new Vector2Int(2, 3);
            world.MarkSectorLoaded(Vector2Int.zero);
            world.Block(tile);
            Assert.IsFalse(world.IsTerrainBlocked(tile));
            world.BlockTerrain(tile, isTileArtBlock: true);
            Assert.IsTrue(world.IsTerrainBlocked(tile));
            Assert.IsFalse(world.IsTerrainBlocked(tile, ignoreTileArt: true));
            world.BlockTerrain(tile); // an overlapping sector-mask/facade block is unconditional
            Assert.IsTrue(world.IsTerrainBlocked(tile, ignoreTileArt: true));
            world.UnblockTerrain(tile);
            Assert.IsFalse(world.IsWalkable(tile.x, tile.y)); // terrain removal must not remove the object
        }

        [Test]
        public void NormalPaths_ContinueRejectingTileArtBlocksAndUnloadedSectors()
        {
            var world = new WorldState();
            var destination = new Vector2Int(1, 0);
            Assert.IsFalse(world.IsWalkable(0, 0));
            world.MarkSectorLoaded(Vector2Int.zero);
            world.BlockTerrain(destination, isTileArtBlock: true);
            Assert.IsEmpty(Pathfinding.FindPath(Vector2Int.zero, destination, world.IsWalkable));
            world.UnblockTerrain(destination);
            Assert.AreEqual(destination, Pathfinding.FindPath(Vector2Int.zero, destination, world.IsWalkable)[0]);
        }

        [Test]
        public void OpenPath_SteersWithTheEngineRotationAtEachStep()
        {
            var path = Pathfinding.FindPath(Vector2Int.zero, new Vector2Int(6, 2), (x, y) => true);
            CollectionAssert.AreEqual(new[]
            {
                new Vector2Int(1, 0), new Vector2Int(2, 0), new Vector2Int(3, 1),
                new Vector2Int(4, 1), new Vector2Int(5, 2), new Vector2Int(6, 2),
            }, path);
        }

        [Test]
        public void ObstructedPath_PrefersFewerTurnsThenRowMajorOrder()
        {
            var path = Pathfinding.FindCombatPath(Vector2Int.zero, new Vector2Int(4, 0), (x, y) => x != 2 || y != 0);
            CollectionAssert.AreEqual(new[]
            {
                new Vector2Int(1, -1), new Vector2Int(2, -2), new Vector2Int(3, -1), new Vector2Int(4, 0),
            }, path);
        }

        [Test]
        public void CombatPath_ValidatesTheRouteBeforeReturningItsFirstEightSteps()
        {
            var goal = new Vector2Int(32, 0);
            Assert.AreEqual(8, Pathfinding.FindCombatPath(Vector2Int.zero, goal, (x, y) => true).Count);
            Assert.IsEmpty(Pathfinding.FindCombatPath(Vector2Int.zero, goal, (x, y) => x != 20));
            int calls = 0;
            bool Open(int x, int y)
            {
                calls++;
                return true;
            }
            goal.x++;
            Assert.IsEmpty(Pathfinding.FindCombatPath(Vector2Int.zero, goal, Open));
            Assert.Zero(calls);
            Assert.AreEqual(33, Pathfinding.FindPath(Vector2Int.zero, goal, Open).Count);
        }

        [Test]
        public void ShortCombatRoute_RejectsADetourBeyondItsRotationBudget()
        {
            var goal = new Vector2Int(2, 0);
            bool Open(int x, int y) => x != 1 || y >= 7;
            Assert.IsEmpty(Pathfinding.FindCombatPath(Vector2Int.zero, goal, Open));
            Assert.IsNotEmpty(Pathfinding.FindPath(Vector2Int.zero, goal, Open));
        }

        [Test]
        public void NpcBudget_SharesElevenFullSearchesWhileDirectPathsAndBlockedGoalsAreFree()
        {
            long now = 0;
            var budget = new Pathfinding.NpcSearchBudget(() => now);
            var left = Vector2Int.zero;
            var right = new Vector2Int(4, 0);
            bool Detour(int x, int y) => x != 2 || y != 0;
            for (int i = 0; i < 11; i++)
            {
                Assert.IsEmpty(Pathfinding.FindCombatPath(left, right, (x, y) => false, budget: budget));
                Assert.IsNotEmpty(Pathfinding.FindCombatPath(left, right, (x, y) => true, budget: budget));
                Vector2Int from = i % 2 == 0 ? left : right;
                Vector2Int to = i % 2 == 0 ? right : left;
                Assert.IsNotEmpty(Pathfinding.FindCombatPath(from, to, Detour, budget: budget));
            }
            Assert.IsEmpty(Pathfinding.FindCombatPath(left, right, Detour, budget: budget));
            Assert.IsNotEmpty(Pathfinding.FindCombatPath(left, right, (x, y) => true, budget: budget));
            Assert.IsNotEmpty(Pathfinding.FindCombatPath(left, right, Detour)); // player search
            now = 999;
            Assert.IsEmpty(Pathfinding.FindCombatPath(left, right, Detour, budget: budget));
            now = 1000;
            Assert.IsNotEmpty(Pathfinding.FindCombatPath(left, right, Detour, budget: budget));
        }

        [Test]
        public void NpcBudget_ChargesFailedSearchTimeAndAllowsExactly250Milliseconds()
        {
            long now = 0;
            int charge = 250;
            bool solidWall = true;
            var budget = new Pathfinding.NpcSearchBudget(() => now);
            var goal = new Vector2Int(4, 0);
            bool Walkable(int x, int y)
            {
                // The direct walk only tests row zero. Advance the clock during the detour search.
                if (y != 0)
                {
                    now += charge;
                    charge = 0;
                }
                return x != 2 || (!solidWall && y != 0);
            }
            Assert.IsEmpty(Pathfinding.FindCombatPath(Vector2Int.zero, goal, Walkable, budget: budget));
            Assert.AreEqual(250, now);
            solidWall = false;
            charge = 1;
            Assert.IsNotEmpty(Pathfinding.FindCombatPath(Vector2Int.zero, goal, Walkable, budget: budget));
            Assert.AreEqual(251, now);
            Assert.IsEmpty(Pathfinding.FindCombatPath(Vector2Int.zero, goal, Walkable, budget: budget));
            now = 1000;
            Assert.IsNotEmpty(Pathfinding.FindCombatPath(Vector2Int.zero, goal, Walkable, budget: budget));
        }

        [Test]
        public void AdjacentAndBestEffortPaths_RespectBlockedGoalsAndFlanks()
        {
            var goal = new Vector2Int(4, 0);
            bool Corridor(int x, int y) => y == 0 && x > 0 && x < 4;
            var neighbor = new Vector2Int(3, 0);
            Assert.AreEqual(neighbor, Pathfinding.FindPathAdjacent(Vector2Int.zero, goal, Corridor)[2]);
            Assert.AreEqual(neighbor, Pathfinding.FindPathToward(Vector2Int.zero, goal, Corridor)[2]);
            Assert.IsEmpty(Pathfinding.FindPathAdjacent(neighbor, goal, Corridor));
            Assert.IsEmpty(Pathfinding.FindPath(goal, goal, Corridor));
            CollectionAssert.AreEqual(new[] { neighbor }, Pathfinding.FindPathAdjacent(goal, goal, Corridor));
            Assert.IsEmpty(Pathfinding.FindCombatPath(Vector2Int.zero, Vector2Int.one, (x, y) => x == 1 && y == 1));
            Assert.IsFalse(Pathfinding.CanStep(Vector2Int.zero, goal, (x, y) => true));
        }
    }
}
