using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Who covers whom (<c>object_draw</c>, <c>sub_4F20A0</c>).</summary>
    public sealed class DrawOrderTests
    {
        private const float PixelsPerUnit = 100f;
        private const int FarSide = 0, NearSide = 4;
        private const uint UnderAll = 0x200;
        private static readonly Vector2Int Tile = new Vector2Int(5, 7);

        private GameObject _root;
        private Sprite _sprite;
        private WorldState _world;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("draw order");
            _sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), Vector2.one * 0.5f, 4f);
            _world = new WorldState { PixelsPerUnit = PixelsPerUnit };
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_sprite);
        }

        [TestCase(-40, 8, 40, 7, TestName = "The next row of the map, however far to the side")]
        [TestCase(6, 7, 5, 7, TestName = "The next tile of the row")]
        [TestCase(3001, -900, 3000, -900, TestName = "Far from where the map was loaded")]
        public void WhatIsDrawnLaterCovers(int x, int y, int otherX, int otherY)
        {
            WorldObject later = Add(ObjectType.Scenery, new Vector2Int(x, y), offsetY: -10);
            for (int i = 0; i < 15; i++) Add(ObjectType.Scenery, new Vector2Int(otherX, otherY), offsetY: 10);
            foreach (WorldObject other in _world.ObjectsAt(new Vector2Int(otherX, otherY))) Assert.IsTrue(Covers(later, other));
        }

        [Test]
        public void TheThingsOfATileComeAlongTheMap()
        {
            WorldObject last = Add(ObjectType.Scenery, Tile, offsetY: 9), first = Add(ObjectType.Scenery, Tile, offsetY: -9);
            WorldObject third = Add(ObjectType.Scenery, Tile, offsetX: 2), second = Add(ObjectType.Scenery, Tile, offsetX: -20, offsetY: 9);
            WorldObject fourth = Add(ObjectType.Scenery, Tile, offsetX: 2);
            AssertOrder(first, second, third, fourth, last);
        }

        [TestCase(NearSide)]
        [TestCase(FarSide)]
        public void ADoorCoversItsWallAndNoWallAfterIt(int rotation)
        {
            WorldObject second = Add(ObjectType.Wall, Tile, rotation), door = Add(ObjectType.Portal, Tile, rotation);
            WorldObject first = Add(ObjectType.Wall, Tile, rotation);
            AssertOrder(second, first, door);

            WorldObject other = Add(ObjectType.Portal, Tile, rotation);
            AssertOrder(second, other, first, door);
        }

        [Test]
        public void AWallCoversWhoStandsOnItsTileOnlyFromTheNearSide(
            [NUnit.Framework.Range(0, 7)] int rotation, [Values(ObjectType.Wall, ObjectType.Portal)] ObjectType type)
        {
            WorldObject wall = Add(type, Tile, rotation), creature = Add(ObjectType.Npc, Tile);
            Assert.AreEqual(rotation is 2 or 3 or 4 or 5, Covers(wall, creature));
        }

        // By the offset in the data: along the y axis of the map, then along x (sub_4B93F0).
        [TestCase(0, 0, false, TestName = "In the middle, there before whoever comes")]
        [TestCase(0, 2, true)]
        [TestCase(0, -2, false)]
        [TestCase(2, 0, true)]
        [TestCase(-20, 9, false)]
        [TestCase(-10, 10, true)]
        public void ABushCoversTheFeetOfWhoStandsBehindIt(int offsetX, int offsetY, bool isBefore)
        {
            WorldObject bush = Add(ObjectType.Scenery, Tile, offsetX: offsetX, offsetY: offsetY), creature = Add(ObjectType.Npc, Tile);
            Assert.AreEqual(isBefore, Covers(bush, creature));
        }

        [Test]
        public void WhoeverWalksPassesThingAfterThing()
        {
            WorldObject creature = Add(ObjectType.Npc, Tile), far = Add(ObjectType.Scenery, Tile, offsetY: -12);
            WorldObject near = Add(ObjectType.Scenery, Tile, offsetY: 6), nearer = Add(ObjectType.Scenery, Tile, offsetY: 16);
            AssertOrder(far, creature, near, nearer);

            Vector2 step = Vector2.one * 0.025f; // a pixel down
            DrawOrder.Put(creature, Tile - 14f * step, PixelsPerUnit, _world);
            AssertOrder(creature, far, near, nearer);
            DrawOrder.Put(creature, Tile + 10f * step, PixelsPerUnit, _world);
            AssertOrder(far, near, creature, nearer);
            DrawOrder.Put(creature, Tile + 18f * step, PixelsPerUnit, _world);
            AssertOrder(far, near, nearer, creature);
            DrawOrder.Put(creature, Tile, PixelsPerUnit, _world);
            AssertOrder(far, creature, near, nearer);
        }

        [Test]
        public void AThingThatWasMovedStandsInTheMiddle()
        {
            WorldObject wall = Add(ObjectType.Wall, Tile, NearSide), chest = Add(ObjectType.Container, Tile + Vector2Int.up, offsetY: 18);
            chest.Tile = Tile;
            AssertOrder(chest, wall);
        }

        [Test]
        public void WhatLiesOnTheGroundIsUnderEverythingThatStands()
        {
            WorldObject wall = Add(ObjectType.Wall, Tile, FarSide), rug = Add(ObjectType.Scenery, Tile, flags: WorldObject.Flat);
            WorldObject coin = Add(ObjectType.Gold, Tile, flags: WorldObject.Flat), pool = Add(ObjectType.Scenery, Tile, flags: WorldObject.Flat, sceneryFlags: UnderAll);
            WorldObject nearer = Add(ObjectType.Gold, new Vector2Int(9, 90), flags: WorldObject.Flat);
            AssertOrder(pool, rug, coin, nearer, wall);
        }

        [Test]
        public void ACorpseLiesUnderAllThatStandsUntilItGetsUp()
        {
            WorldObject wall = Add(ObjectType.Wall, Tile, FarSide), body = Add(ObjectType.Npc, Tile);
            WorldObject coin = Add(ObjectType.Gold, Tile, flags: WorldObject.Flat);
            AssertOrder(coin, wall, body);
            body.ObjectFlags |= WorldObject.Flat;
            _world.Relist(body);
            WorldObject blood = Add(ObjectType.Gold, Tile, flags: WorldObject.Flat);
            AssertOrder(coin, body, blood, wall);
            body.ObjectFlags &= ~WorldObject.Flat;
            _world.Relist(body);
            AssertOrder(coin, blood, wall, body);
        }

        [Test]
        public void AHeapOfThingsLiesUnderAllThatStands()
        {
            var tile = new Vector2Int(5, -7); // a row before 0, the order a renderer is made with
            WorldObject wall = Add(ObjectType.Wall, tile, FarSide);
            for (int i = 0; i < 30; i++) Add(ObjectType.Gold, tile, flags: WorldObject.Flat);
            foreach (WorldObject thing in _world.ObjectsAt(tile)) Assert.IsTrue(thing == wall || Covers(wall, thing));
        }

        [Test]
        public void AMissileIsOneOfTheThingsOfTheTileUnderIt()
        {
            WorldObject far = Add(ObjectType.Wall, Tile, FarSide), near = Add(ObjectType.Wall, Tile, NearSide);
            var missile = new GameObject().AddComponent<SpriteRenderer>();
            missile.transform.SetParent(_root.transform);
            Vector3 middle = IsoProjection.TileToWorld(Tile.x, Tile.y, PixelsPerUnit);
            Assert.AreEqual(Tile, DrawOrder.Put(missile, middle, _world));
            Assert.IsTrue(Covers(missile, far.View) && Covers(near.View, missile));

            Vector3 up = Vector3.up / PixelsPerUnit; // a pixel
            DrawOrder.Put(missile, middle - 16f * up, _world);
            Assert.IsTrue(Covers(near.View, missile));
            Assert.AreEqual(Tile + Vector2Int.one, DrawOrder.Put(missile, middle - 22f * up, _world));
            Assert.IsTrue(Covers(missile, near.View));

            WorldObject creature = Add(ObjectType.Npc, Tile);
            foreach (int down in new[] { -16, 0, 16 })
            {
                DrawOrder.Put(missile, middle - down * up, _world);
                Assert.AreEqual(down >= 0, Covers(missile, creature.View));
            }
        }

        [Test]
        public void OfTwoCreaturesOnATileTheOneThatCameLaterCoversTheOther()
        {
            WorldObject far = Add(ObjectType.Scenery, Tile, offsetY: -9), near = Add(ObjectType.Scenery, Tile, offsetY: 9);
            WorldObject first = Add(ObjectType.Npc, Tile), second = Add(ObjectType.Npc, Tile), third = Add(ObjectType.Npc, Tile);
            AssertOrder(far, first, second, third, near);
            DrawOrder.Put(first, Tile, PixelsPerUnit, _world); // turns round where it stands
            AssertOrder(far, first, second, third, near);

            second.Tile += Vector2Int.up;
            second.Tile = Tile;
            Assert.IsTrue(Covers(second, first) && Covers(near, second));
        }

        [TestCase(-0.2f, false)]
        [TestCase(0.2f, true)]
        public void WhoWalksOverATilePassesBehindOrBeforeTheOneThatStandsThere(float aside, bool isBefore)
        {
            WorldObject standing = Add(ObjectType.Npc, Tile), walking = Add(ObjectType.Npc, Tile);
            DrawOrder.Put(walking, Tile + new Vector2(aside, aside), PixelsPerUnit, _world);
            Assert.AreEqual(isBefore, Covers(walking, standing));
            Assert.AreEqual(!isBefore, Covers(standing, walking));
        }

        // As the renderer sorts: by the order, then by the distance from the camera, which has fewer digits than the z.
        private static bool Covers(WorldObject one, WorldObject other) => Covers(one.View, other.View);

        private static bool Covers(SpriteRenderer one, SpriteRenderer other)
        {
            const float camera = 10f;
            return one.sortingOrder == other.sortingOrder
                ? camera + one.transform.position.z < camera + other.transform.position.z
                : one.sortingOrder > other.sortingOrder;
        }

        [Test]
        public void OfTwoWhoWalkOverATileTheNearerCoversTheOther()
        {
            WorldObject first = Add(ObjectType.Npc, Tile), second = Add(ObjectType.Npc, Tile), third = Add(ObjectType.Npc, Tile);
            var step = new Vector2(0.1f, 0.1f);
            DrawOrder.Put(second, Tile + 1f * step, PixelsPerUnit, _world);
            DrawOrder.Put(third, Tile + 2f * step, PixelsPerUnit, _world);
            DrawOrder.Put(first, Tile + 4f * step, PixelsPerUnit, _world);
            AssertOrder(second, third, first);

            DrawOrder.Put(third, Tile - 1f * step, PixelsPerUnit, _world);
            DrawOrder.Put(first, Tile - 2f * step, PixelsPerUnit, _world);
            DrawOrder.Put(second, Tile - 3f * step, PixelsPerUnit, _world);
            AssertOrder(second, first, third);
        }

        private static void AssertOrder(params WorldObject[] bodies)
        {
            for (int i = 1; i < bodies.Length; i++) Assert.IsTrue(Covers(bodies[i], bodies[i - 1]), $"{i - 1} and {i}");
        }

        private WorldObject Add(ObjectType type, Vector2Int tile, int rotation = 0, int offsetX = 0, int offsetY = 0, uint flags = 0, uint sceneryFlags = 0)
        {
            var body = new GameObject().AddComponent<WorldObject>();
            body.transform.SetParent(_root.transform);
            body.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            body.Type = type;
            body.Tile = tile;
            body.Facing = rotation;
            body.ObjectFlags = flags;
            body.SceneryFlags = sceneryFlags;
            body.TileKey = DrawOrder.KeyOf(type, rotation, offsetX, offsetY);
            body.View = body.gameObject.AddComponent<SpriteRenderer>();
            body.View.sprite = _sprite;
            _world.Register(body);
            return body;
        }
    }
}
