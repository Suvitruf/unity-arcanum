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
            Assert.IsTrue(flight.Advance(1, Tile, _world.ObjectsAt, null, AssertUnexpectedIntercept));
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
            Assert.IsFalse(flight.Advance(0.61f, Tile, _world.ObjectsAt, null, () => true));
            var restored = new WeaponProjectile(Origin, Aim, 6, _shooter, _target, true);
            restored.Restore(flight.Sample, flight.Tile, flight.OnTarget, flight.TestEdges, flight.Progress);
            Assert.IsTrue(restored.Advance(1, Tile, _world.ObjectsAt, null, () => true));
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
            Assert.IsTrue(flight.Advance(1, Tile, _world.ObjectsAt, null, () => { attempts++; return false; }));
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
            Assert.IsTrue(flight.Advance(1, Tile, _world.ObjectsAt, null, AssertUnexpectedIntercept));
            Assert.AreSame(barrier, flight.Struck);
            Assert.IsTrue(flight.Diverted);
        }
    }
}
