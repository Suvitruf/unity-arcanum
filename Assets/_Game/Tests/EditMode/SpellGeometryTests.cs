using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public class SpellGeometryTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private readonly Dictionary<Vector2Int, IReadOnlyList<WorldObject>> _tiles = new Dictionary<Vector2Int, IReadOnlyList<WorldObject>>();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject obj in _objects) Object.DestroyImmediate(obj);
            _objects.Clear();
            _tiles.Clear();
        }

        private WorldObject Put(Vector2Int tile, ObjectType type, uint flags = 0, int facing = 0, int piece = 0)
        {
            var go = new GameObject("spell geometry");
            _objects.Add(go);
            WorldObject obj = go.AddComponent<WorldObject>();
            obj.Type = type;
            obj.ObjectFlags = flags;
            obj.ArtId = (uint)((facing << 11) | (piece << 14));
            _tiles[tile] = new[] { obj };
            return obj;
        }

        private IReadOnlyList<WorldObject> At(Vector2Int tile) => _tiles.TryGetValue(tile, out var objects) ? objects : null;

        [TestCase(0u, false)]
        [TestCase(0x20u, true)]
        public void Wall_ReturnsItsBlockingHandle_BeforeProjectileCoverAccounting(uint flags, bool expected)
        {
            Put(Vector2Int.zero, ObjectType.Wall, flags, facing: 5);
            Assert.AreEqual(expected, SpellGeometry.CanReach(Vector2Int.zero, new Vector2Int(2, 0), At));
        }

        [TestCase(0u, false)]
        [TestCase(0x30u, true)]
        public void Passwall_RemovesWallBlock_ButStillUsesProjectileFlags(uint flags, bool expected)
        {
            WorldObject wall = Put(Vector2Int.zero, ObjectType.Wall, flags, facing: 5);
            wall.SpellFlags = 0x100000;
            Assert.AreEqual(expected, SpellGeometry.CanReach(Vector2Int.zero, new Vector2Int(2, 0), At));
        }

        [Test]
        public void OpenPortal_DoesNotObstruct_ClosedPortalDoes()
        {
            WorldObject portal = Put(Vector2Int.zero, ObjectType.Portal, facing: 5);
            Assert.IsFalse(SpellGeometry.CanReach(Vector2Int.zero, new Vector2Int(2, 0), At));
            portal.IsOpen = true;
            Assert.IsTrue(SpellGeometry.CanReach(Vector2Int.zero, new Vector2Int(2, 0), At));
        }

        [Test]
        public void OpaqueShootThroughCover_AccumulatesUntilOneHundred()
        {
            Put(new Vector2Int(1, 0), ObjectType.Scenery, 0x20);
            Assert.IsTrue(SpellGeometry.CanReach(Vector2Int.zero, new Vector2Int(3, 0), At));
            Put(new Vector2Int(2, 0), ObjectType.Scenery, 0x20);
            Assert.IsFalse(SpellGeometry.CanReach(Vector2Int.zero, new Vector2Int(3, 0), At));
        }

        [TestCase(12, -12, true)]
        [TestCase(12, -13, false)]
        [TestCase(24, 0, true)]
        [TestCase(25, 0, false)]
        [TestCase(24, 25, true)]
        [TestCase(25, 25, false)]
        public void NobodyShootsOrCastsOverAThousandPixels(int x, int y, bool expected)
        {
            var target = new Vector2Int(x, y);
            Assert.AreEqual(expected, CombatGeometry.InAttackRange(Vector2Int.zero, target, 30, (_, _) => true));
            Assert.AreEqual(expected, SpellGeometry.CanReach(Vector2Int.zero, target, At));
            Assert.IsTrue(SpellGeometry.CanReach(Vector2Int.zero, target, At, ignoreCoverCost: true)); // to throw a grenade
        }

        [Test]
        public void TargetTile_SkipsObjects_ButIntermediateObjectsBlock()
        {
            Put(new Vector2Int(2, 0), ObjectType.Scenery);
            Assert.IsTrue(SpellGeometry.CanReach(Vector2Int.zero, new Vector2Int(2, 0), At));
            Put(new Vector2Int(1, 0), ObjectType.Scenery);
            Assert.IsFalse(SpellGeometry.CanReach(Vector2Int.zero, new Vector2Int(2, 0), At));
        }
    }
}
