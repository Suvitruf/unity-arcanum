using System.Reflection;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>NPCs that sleep (ai_standpoints_process, ai_wake_up, ai_waypoints_process — ai.c:2600-2840):
    /// the bed on the standpoint's own tile, the "tried once" latch, waking, and the patrol that comes
    /// before the bed.</summary>
    public sealed class NpcSleepTests
    {
        private const int Sleeping = 0x1000; // OCF_SLEEPING
        private const uint NotDrawn = 0x100; // OF_DONTDRAW
        private const uint BedArt = (4u << 28) | (22u << 6); // scenery art of the BEDS kind
        private const float PixelsPerUnit = 100f;            // the world's scale

        private static readonly Vector2Int BedTile = new Vector2Int(10, 10);

        private GameObject _root;
        private ArcanumSectorDemo _world;
        private WorldState _state;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("sleep test");
            _root.SetActive(false);
            _world = _root.AddComponent<ArcanumSectorDemo>();
            _state = new WorldState();
            typeof(ArcanumSectorDemo).GetField("_worldState", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_world, _state);
            _state.MarkSectorLoaded(Vector2Int.zero);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private WorldObject Place(ObjectType type, Vector2Int tile, uint art = 0)
        {
            var go = new GameObject(type.ToString());
            go.transform.SetParent(_root.transform, false);
            go.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            var obj = go.AddComponent<WorldObject>();
            obj.Type = type;
            obj.Tile = tile;
            obj.ArtId = art;
            obj.Oid = System.Guid.NewGuid().ToString();
            _state.Register(obj);
            return obj;
        }

        private static long Pack(Vector2Int tile) => ((long)tile.x & 0xFFFFFFFFL) | ((long)tile.y << 32);

        private WorldObject Sleeper(Vector2Int at)
        {
            WorldObject npc = Place(ObjectType.Npc, at);
            npc.StandpointNight = Pack(BedTile);
            return npc;
        }

        [Test]
        public void DarkWanderAcceptsEqualOrDimmerTilesAndLimitsTheWalkToFourSteps()
        {
            WorldObject npc = Sleeper(BedTile);
            void Ambient(Vector2Int tile, out Color32 indoor, out Color32 outdoor, out bool outside)
            {
                outside = true;
                indoor = outdoor = new Color32((byte)(tile.x * 10), 0, 0, 255);
            }

            var light = new RouteLighting(Ambient);
            Assert.IsNull(_world.WanderPath(npc, BedTile + Vector2Int.right, 4, light));
            Assert.AreEqual(1, _world.WanderPath(npc, BedTile + Vector2Int.right, 4, null).Count);
            Assert.AreEqual(1, _world.WanderPath(npc, BedTile + Vector2Int.up, 4, light).Count);
            Assert.AreEqual(4, _world.WanderPath(npc, BedTile + Vector2Int.left * 4, 4, light).Count);
            Assert.AreEqual(4, _world.WanderPath(npc, BedTile + Vector2Int.left * 5, 4, light).Count);
            Assert.IsNull(_world.WanderPath(npc, BedTile + Vector2Int.left * 6, 4, light));
            Place(ObjectType.Scenery, BedTile + Vector2Int.left * 3);
            Assert.AreEqual(2, _world.WanderPath(npc, BedTile + Vector2Int.left * 3, 4, light).Count);
            Assert.IsNull(_world.WanderPath(npc, BedTile, 4, light));
        }

        [Test]
        public void AnNpcGetsIntoTheBedOnItsStandpointAndTheNextOneFindsItTaken()
        {
            WorldObject bed = Place(ObjectType.Scenery, BedTile, BedArt);
            WorldObject first = Sleeper(BedTile + Vector2Int.right), second = Sleeper(BedTile + Vector2Int.up);

            _world.ArrivedAtStandpoint(first, BedTile);
            Assert.AreNotEqual(0, first.CritterFlags & Sleeping);
            Assert.AreNotEqual(0u, first.ObjectFlags & NotDrawn);
            Assert.AreSame(first, bed.WhosInMe);
            Assert.AreEqual(first.Oid, bed.WhosInMeOid);
            Assert.AreNotEqual(0, first.NpcFlags & WorldObject.OnfWaypointsBed);

            // The bed is taken: the latch is set all the same, and the NPC stands by it.
            _world.ArrivedAtStandpoint(second, BedTile);
            Assert.AreEqual(0, second.CritterFlags & Sleeping);
            Assert.AreNotEqual(0, second.NpcFlags & WorldObject.OnfWaypointsBed);
            Assert.AreSame(first, bed.WhosInMe);

            // Once the bed is free the latch still keeps the second NPC out, until it has been away.
            _world.WakeUp(first);
            Assert.IsNull(bed.WhosInMe);
            _world.ArrivedAtStandpoint(second, BedTile);
            Assert.AreEqual(0, second.CritterFlags & Sleeping);
            second.NpcFlags &= ~WorldObject.OnfWaypointsBed;
            _world.ArrivedAtStandpoint(second, BedTile);
            Assert.AreSame(second, bed.WhosInMe);
        }

        [Test]
        public void TheBedMustStandOnTheStandpointsOwnTile()
        {
            Place(ObjectType.Scenery, BedTile + Vector2Int.right, BedArt);
            Place(ObjectType.Scenery, BedTile); // some other scenery on the tile itself
            WorldObject npc = Sleeper(BedTile);
            _world.ArrivedAtStandpoint(npc, BedTile);
            Assert.AreEqual(0, npc.CritterFlags & Sleeping);
            Assert.AreNotEqual(0, npc.NpcFlags & WorldObject.OnfWaypointsBed, "it has looked, and will not look again");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ADaytimeStandpointInsideTheWanderRadiusReleasesTheNightBed(bool anotherBed)
        {
            WorldObject night = Place(ObjectType.Scenery, BedTile, BedArt);
            Vector2Int dayTile = BedTile + Vector2Int.right * 2;
            WorldObject day = anotherBed ? Place(ObjectType.Scenery, dayTile, BedArt) : null;
            WorldObject npc = Sleeper(BedTile + Vector2Int.up);
            npc.StandpointDay = Pack(dayTile);
            npc.NpcFlags |= WorldObject.OnfWanders;
            _world.ArrivedAtStandpoint(npc, BedTile);
            _world.ArrivedAtStandpoint(npc, BedTile);
            Assert.AreSame(npc, night.WhosInMe);
            Assert.IsTrue(ArcanumSectorDemo.IsAsleep(npc));

            _world.ArrivedAtStandpoint(npc, dayTile);
            Assert.IsFalse(ArcanumSectorDemo.IsAsleep(npc));
            Assert.IsNull(night.WhosInMe);
            Assert.IsNull(night.WhosInMeOid);
            Assert.AreEqual(0, npc.NpcFlags & WorldObject.OnfWaypointsBed);
            Assert.AreEqual(0u, npc.ObjectFlags & NotDrawn);
            if (day)
            {
                Assert.IsNull(day.WhosInMe);
                _world.ArrivedAtStandpoint(npc, dayTile);
                Assert.AreSame(npc, day.WhosInMe);
            }
        }

        [Test]
        public void WakingLeavesTheBedAndClearsTheLatch()
        {
            WorldObject bed = Place(ObjectType.Scenery, BedTile, BedArt);
            WorldObject npc = Sleeper(BedTile + Vector2Int.right);
            _world.ArrivedAtStandpoint(npc, BedTile);

            _world.WakeUp(npc);
            Assert.AreEqual(0, npc.CritterFlags & Sleeping);
            Assert.AreEqual(0u, npc.ObjectFlags & NotDrawn);
            Assert.AreEqual(0, npc.NpcFlags & WorldObject.OnfWaypointsBed);
            Assert.IsNull(bed.WhosInMe);
            Assert.IsNull(bed.WhosInMeOid);
            Assert.AreEqual(BedTile + Vector2Int.right, npc.Tile, "it is not moved");
        }

        [Test]
        public void ASleeperWhoseBedNamesAnotherStaysAsleep()
        {
            // ai_wake_up frees the NPC only from a bed whose occupant it is.
            WorldObject bed = Place(ObjectType.Scenery, BedTile, BedArt);
            WorldObject npc = Sleeper(BedTile + Vector2Int.right), other = Sleeper(BedTile + Vector2Int.up);
            _world.ArrivedAtStandpoint(npc, BedTile);
            bed.WhosInMe = other;
            _world.WakeUp(npc);
            Assert.AreNotEqual(0, npc.CritterFlags & Sleeping);
        }

        // A sleeper as a save gives it back: asleep, not drawn, the latch set — and the bed knows nothing.
        private WorldObject SavedSleeper(Vector2Int at)
        {
            WorldObject npc = Sleeper(at);
            npc.CritterFlags |= Sleeping;
            npc.ObjectFlags |= NotDrawn;
            npc.NpcFlags |= WorldObject.OnfWaypointsBed;
            return npc;
        }

        [Test]
        public void ASleeperOutOfASaveClaimsTheBedThatSavedNothing()
        {
            // Most beds carry no object id, so a save holds no record of who lies in them.
            WorldObject bed = Place(ObjectType.Scenery, BedTile, BedArt);
            WorldObject npc = SavedSleeper(BedTile + Vector2Int.right);

            _world.RelinkBedOccupant(npc);
            Assert.AreSame(npc, bed.WhosInMe);
            Assert.AreEqual(npc.Oid, bed.WhosInMeOid);

            _world.WakeUp(npc);
            Assert.AreEqual(0, npc.CritterFlags & Sleeping, "and so it can be woken");
            Assert.IsNull(bed.WhosInMe);
        }

        [Test]
        public void ABedThatComesInLaterIsClaimedByTheSleeperWaitingForIt()
        {
            WorldObject npc = SavedSleeper(BedTile + Vector2Int.right);
            _world.RelinkBedOccupant(npc); // its bed is in a sector that is not in yet

            WorldObject elsewhere = Place(ObjectType.Scenery, BedTile + new Vector2Int(5, 0), BedArt);
            _world.RelinkBedOccupant(elsewhere);
            Assert.IsNull(elsewhere.WhosInMe, "a bed off its standpoint is not its bed");

            WorldObject bed = Place(ObjectType.Scenery, BedTile, BedArt);
            _world.RelinkBedOccupant(bed);
            Assert.AreSame(npc, bed.WhosInMe);
        }

        [Test]
        public void ABedThatNamesItsSleeperIsNotClaimedByAnother()
        {
            WorldObject bed = Place(ObjectType.Scenery, BedTile, BedArt);
            WorldObject owner = SavedSleeper(BedTile + Vector2Int.up);
            bed.WhosInMeOid = owner.Oid;

            WorldObject npc = SavedSleeper(BedTile + Vector2Int.right);
            _world.RelinkBedOccupant(npc);
            Assert.IsNull(bed.WhosInMe);

            _world.RelinkBedOccupant(owner);
            Assert.AreSame(owner, bed.WhosInMe);
        }

        [Test]
        public void OfTwoFreeBedsTheSleeperTakesTheOneItLiesBy()
        {
            Vector2Int dayTile = BedTile + new Vector2Int(8, 0);
            WorldObject nightBed = Place(ObjectType.Scenery, BedTile, BedArt);
            WorldObject dayBed = Place(ObjectType.Scenery, dayTile, BedArt);
            WorldObject npc = SavedSleeper(dayTile + Vector2Int.right);
            npc.StandpointDay = Pack(dayTile);

            _world.RelinkBedOccupant(npc);
            Assert.AreSame(npc, dayBed.WhosInMe);
            Assert.IsNull(nightBed.WhosInMe);
        }

        [Test]
        public void AnNpcStandingOnTheBedsTileIsMovedAside()
        {
            WorldObject bed = Place(ObjectType.Scenery, BedTile, BedArt);
            WorldObject npc = Sleeper(BedTile);
            _world.ArrivedAtStandpoint(npc, BedTile);
            Assert.AreSame(npc, bed.WhosInMe);
            Assert.AreEqual(BedTile + Vector2Int.one, npc.Tile, "direction 4: one tile to (x + 1, y + 1)");
        }

        [Test]
        public void ThePatrolComesBeforeTheBedAndWakesTheSleeper()
        {
            Place(ObjectType.Scenery, BedTile, BedArt);
            WorldObject guard = Sleeper(BedTile + Vector2Int.right);
            guard.Waypoints = new[] { Pack(new Vector2Int(30, 30)), Pack(new Vector2Int(40, 30)) };
            guard.NpcFlags |= WorldObject.OnfWaypointsNight;
            _world.ArrivedAtStandpoint(guard, BedTile);
            Assert.AreNotEqual(0, guard.CritterFlags & Sleeping);

            // By day it has no patrol: the standpoint (and the bed) is looked at.
            Assert.IsFalse(_world.ProcessWaypoints(guard, forced: false, day: true));
            Assert.AreNotEqual(0, guard.CritterFlags & Sleeping);

            // By night the patrol takes the tick, and first of all wakes it.
            Assert.IsTrue(_world.ProcessWaypoints(guard, forced: false, day: false));
            Assert.AreEqual(0, guard.CritterFlags & Sleeping);

            // The load-time pass puts a patrolling NPC on its route.
            Assert.IsTrue(_world.ProcessWaypoints(guard, forced: true, day: false));
            Assert.AreEqual(new Vector2Int(30, 30), guard.Tile);
            // Within three tiles of a waypoint the next one is taken, and after the last the first.
            Assert.IsTrue(_world.ProcessWaypoints(guard, forced: true, day: false));
            Assert.AreEqual(1, guard.WaypointCurrent);
            Assert.AreEqual(new Vector2Int(40, 30), guard.Tile);
            Assert.IsTrue(_world.ProcessWaypoints(guard, forced: true, day: false));
            Assert.AreEqual(0, guard.WaypointCurrent);
        }

        [Test]
        public void AnNpcWithoutARouteOrOffDutyIsLeftToItsStandpoint()
        {
            WorldObject npc = Sleeper(BedTile);
            Assert.IsFalse(_world.ProcessWaypoints(npc, forced: false, day: false), "no route");
            npc.Waypoints = new[] { Pack(new Vector2Int(30, 30)) };
            Assert.IsFalse(_world.ProcessWaypoints(npc, forced: false, day: false), "a route, but no flag for the night");
            npc.NpcFlags |= WorldObject.OnfWaypointsDay;
            Assert.IsFalse(_world.ProcessWaypoints(npc, forced: false, day: false));
        }
    }
}
