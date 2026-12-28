using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class WeaponProjectileTests
    {
        private static readonly Vector2Int Origin = new Vector2Int(10, 10);
        private static readonly Vector2Int Aim = new Vector2Int(14, 10);
        private GameObject _root;
        private WorldState _world;
        private WorldObject _shooter, _target;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("flight");
            _world = new WorldState();
            _shooter = Place(Origin);
            _target = Place(Aim);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private WorldObject Place(Vector2Int tile, ObjectType type = ObjectType.Npc)
        {
            var o = new GameObject("occupant");
            o.transform.SetParent(_root.transform);
            var body = o.AddComponent<WorldObject>();
            body.Type = type;
            body.Tile = tile;
            _world.Register(body);
            return body;
        }

        private static Vector2Int Tile(WorldObject actor) => actor.Tile;

        [Test]
        public void HitRollFindsTheMovingTargetOnTheOriginalLineBeforeAim()
        {
            var flight = new WeaponProjectile(Origin, Aim, 6, _shooter, _target, true);
            _target.Tile = new Vector2Int(12, 10);
            Place(new Vector2Int(11, 10));
            Assert.IsTrue(flight.Advance(int.MaxValue, Tile, _world.ObjectsAt, AssertUnexpectedIntercept));
            Assert.AreSame(_target, flight.Struck);
            Assert.AreEqual(_target.Tile, flight.Tile);
            Assert.IsFalse(flight.Diverted);
        }

        private static bool AssertUnexpectedIntercept()
        {
            Assert.Fail("An on-target shot must not roll against bystanders before its aim tile.");
            return false;
        }

        [Test]
        public void VacatedAimEnablesStrayCollisionBehindItAfterCheckpoint()
        {
            var flight = new WeaponProjectile(Origin, Aim, 6, _shooter, _target, true);
            _target.Tile += Vector2Int.up;
            WorldObject bystander = Place(Aim + Vector2Int.right);
            Assert.IsFalse(flight.Advance(20, Tile, _world.ObjectsAt, () => true));
            var restored = new WeaponProjectile(Origin, Aim, 6, _shooter, _target, true);
            restored.Restore(flight.Sample, flight.Tile, flight.OnTarget, flight.TestEdges);
            Assert.AreEqual(flight.Offset, restored.Offset);
            Assert.IsTrue(restored.Advance(int.MaxValue, Tile, _world.ObjectsAt, () => true));
            Assert.AreSame(bystander, restored.Struck);
            Assert.IsTrue(restored.Diverted);
        }

        [Test]
        public void MissExcludesIntendedTargetAndExpiresOnFirstTileOutsideRange()
        {
            var flight = new WeaponProjectile(Origin, Aim, 6, _shooter, _target, false);
            var dead = Place(new Vector2Int(12, 10));
            dead.IsDead = true;
            int attempts = 0;
            Place(new Vector2Int(13, 10));
            Assert.IsTrue(flight.Advance(int.MaxValue, Tile, _world.ObjectsAt, () => { attempts++; return false; }));
            Assert.AreEqual(1, attempts);
            Assert.IsNull(flight.Struck);
            Assert.IsTrue(flight.Expired);
            Assert.AreEqual(new Vector2Int(17, 10), flight.Tile);
        }

        [Test]
        public void GroundShotChecksObstacleOnOutgoingEdgeBeforeOccupants()
        {
            var flight = new WeaponProjectile(Origin, Aim, 6, _shooter, null, false, groundTarget: true);
            WorldObject barrier = Place(new Vector2Int(12, 10), ObjectType.Scenery);
            Place(new Vector2Int(11, 10));
            Assert.IsTrue(flight.Advance(int.MaxValue, Tile, _world.ObjectsAt, AssertUnexpectedIntercept));
            Assert.AreSame(barrier, flight.Struck);
            Assert.IsTrue(flight.Diverted);
        }

        [TestCase(0u)]
        [TestCase(0x30u, TestName = "A shut gate stops it, whatever can be seen through it")]
        public void AShutDoorStopsWhateverTestsTheEdges(uint flags)
        {
            WorldObject door = Place(new Vector2Int(12, 10), ObjectType.Portal);
            door.ObjectFlags = flags;
            door.Facing = 5; // at the edge that it flies over
            var flight = new WeaponProjectile(Origin, Aim, 6, _shooter, null, false, groundTarget: true);
            Assert.IsTrue(flight.Advance(int.MaxValue, Tile, _world.ObjectsAt, AssertUnexpectedIntercept));
            Assert.AreSame(door, flight.Struck);

            door.IsOpen = true;
            flight = new WeaponProjectile(Origin, Aim, 6, _shooter, null, false, groundTarget: true);
            Assert.IsTrue(flight.Advance(int.MaxValue, Tile, _world.ObjectsAt, AssertUnexpectedIntercept));
            Assert.IsNull(flight.Struck);
            Assert.AreEqual(Aim, flight.Tile);
        }

        // The tenth sample takes it off the tile of the target. With that a step of two is done, one of four goes on to the twelfth.
        [TestCase(2, -10, -5)]
        [TestCase(4, -30, -15)]
        public void ABoomerangTurnsAtTheEndOfItsStepAndPassesEverybodyOnItsWayBack(int stride, float x, float y)
        {
            const float pixels = 1f;
            _target.Tile = new Vector2Int(12, 10);
            var flight = new WeaponProjectile(Origin, Aim, 6, _shooter, _target, true);
            Assert.IsTrue(flight.Advance(int.MaxValue, Tile, _world.ObjectsAt, AssertUnexpectedIntercept));
            Vector3 struck = flight.PlaceAt(pixels);

            Place(new Vector2Int(11, 10));
            Assert.AreEqual(10, flight.Sample);
            WeaponProjectile back = flight.Back(Origin, stride);
            Assert.AreEqual(new Vector3(x, y), back.PlaceAt(pixels) - struck);
            Assert.AreEqual(new Vector2Int(13, 10), back.Tile);
            Assert.IsFalse(back.Advance(1, Tile, _world.ObjectsAt, AssertUnexpectedIntercept));
            Assert.AreEqual(new Vector3(x + 9f, y + 5f), back.PlaceAt(pixels) - struck);
            Assert.IsTrue(back.Advance(int.MaxValue, Tile, _world.ObjectsAt, AssertUnexpectedIntercept));
            Assert.IsNull(back.Struck);
            Assert.AreEqual(Origin, back.Tile);
        }

        // Four tiles along the x axis are 160 pixels to the left and 80 down: 17 samples, then the same again.
        [TestCase(1, -9, 5)]
        [TestCase(16, -159, 80)]
        [TestCase(17, -160, 80)]
        [TestCase(18, -169, 85)]
        public void ItIsWhereTheOriginalSamplesThePath(int samples, int x, int y)
        {
            _target.Tile += 5 * Vector2Int.up;
            var flight = new WeaponProjectile(Origin, Aim, 6, _shooter, _target, true);
            Assert.IsFalse(flight.Advance(samples, Tile, _world.ObjectsAt, () => false));
            Assert.AreEqual(new Vector2Int(x, y), flight.Offset);
            Assert.AreEqual(1f, flight.Scale);
        }

        [Test]
        public void WhatIsThrownIsLargestInTheMiddleOfItsWay()
        {
            var sizes = new System.Collections.Generic.List<int>();
            var flight = new WeaponProjectile(Origin, Origin + 8 * Vector2Int.right, 20, _shooter, null, true, groundTarget: true, grows: true);
            for (int samples = 0; !flight.Advance(samples, Tile, _world.ObjectsAt, AssertUnexpectedIntercept); samples++)
            {
                int size = Mathf.RoundToInt(flight.Scale * 100f);
                if (sizes.Count == 0 || sizes[sizes.Count - 1] != size) sizes.Add(size);
            }

            // Seven tiles before the aim 6 * 150 / 8 is cut to 112.
            CollectionAssert.AreEqual(new[] { 100, 50, 88, 125, 163, 200, 163, 125, 88 }, sizes);
        }
    }
}
