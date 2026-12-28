using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>What the pointer is on (<c>sub_43D9F0</c>, 0x43D9F0; <c>sub_4F28A0</c>, 0x4F28A0).</summary>
    public sealed class PointerPickTests
    {
        private const float PixelsPerUnit = 100f;
        private const int Side = 20;
        private static readonly Vector2Int Tile = new Vector2Int(5, 7), Near = new Vector2Int(5, 8);

        private GameObject _root;
        private Texture2D _texture;
        private WorldState _world;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("pointer");
            _texture = new Texture2D(Side, Side);
            _world = new WorldState { PixelsPerUnit = PixelsPerUnit, Shapes = new SpriteShapes() };
        }

        [TearDown]
        public void TearDown()
        {
            foreach (SpriteRenderer view in _root.GetComponentsInChildren<SpriteRenderer>()) Object.DestroyImmediate(view.sprite);
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_texture);
        }

        [Test]
        public void WhatShowsThroughAPictureIsFound()
        {
            WorldObject creature = Add(ObjectType.Npc, Tile, 0, 0, Side, Side), fence = Add(ObjectType.Scenery, Near, 0, 0, 5, Side);
            Lay(fence, creature);
            Assert.AreSame(fence, At(creature, 2, 10));
            Assert.AreSame(creature, At(creature, 5, 10)); // though the edge of the fence is a pixel away
            Assert.AreSame(creature, At(creature, 15, 10));
        }

        [TestCase(7, 10, ExpectedResult = true)]
        [TestCase(8, 10, ExpectedResult = false)]
        [TestCase(6, 21, ExpectedResult = true)]
        [TestCase(6, 22, ExpectedResult = false)]
        [TestCase(-2, -2, ExpectedResult = true)]
        [TestCase(-3, 0, ExpectedResult = false)]
        public bool TwoPixelsAsideWillDo(int x, int y)
        {
            WorldObject pole = Add(ObjectType.Scenery, Tile, 0, 0, 6, Side);
            return At(pole, x, y) == pole;
        }

        [Test]
        public void AFingerNeedsNoMoreThanTheRectangle()
        {
            WorldObject creature = Add(ObjectType.Npc, Tile, 0, 0, 5, Side), bush = Add(ObjectType.Scenery, Near, 15, 0, 5, Side);
            Lay(bush, creature);
            Assert.IsNull(At(creature, 10, 10));
            Assert.AreSame(bush, At(creature, 10, 10, isFinger: true));
            Assert.AreSame(creature, At(creature, 6, 10, isFinger: true));
        }

        [Test]
        public void AWallHidesWhatIsBehindItAndIsNothingItself()
        {
            WorldObject creature = Add(ObjectType.Npc, Tile, 0, 0, Side, Side), wall = Add(ObjectType.Wall, Near, 0, 0, 10, Side);
            Lay(wall, creature);
            Assert.IsNull(At(creature, 5, 10));
            Assert.AreSame(creature, At(creature, 10, 10));
            wall.IsSeenThrough = true;
            Assert.AreSame(creature, At(creature, 5, 10));
        }

        [Test]
        public void OnAWallWhatStandsOnTheGroundUnderThePointerIsFound()
        {
            WorldObject wall = Add(ObjectType.Wall, Tile, 0, 0, Side, Side), chest = Add(ObjectType.Container, Tile, 0, 0, 1, 1);
            Vector3 middle = IsoProjection.TileToWorld(Tile.x, Tile.y, PixelsPerUnit);
            chest.transform.position = middle + Vector3.right;
            wall.transform.position = middle;
            Assert.AreSame(chest, _world.ObjectUnder(middle, isTarget: IsNoWall));
            Assert.IsNull(_world.ObjectUnder(middle, body => body == chest, IsNoWall));
            Assert.AreSame(wall, _world.ObjectUnder(middle));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void AMirroredPictureIsAskedTheWayItIsDrawn(bool isInPicture, bool isInView)
        {
            WorldObject door = Add(ObjectType.Portal, Tile, 0, 0, 5, Side, isInPicture);
            door.View.flipX = isInView;
            bool isLeft = isInPicture == isInView;
            Assert.AreEqual(isLeft, At(door, 2, 10) == door);
            Assert.AreEqual(!isLeft, At(door, 17, 10) == door);
        }

        [Test]
        public void WhoStandsInWaterIsFoundWhereItIsDrawn()
        {
            WorldObject creature = Add(ObjectType.Npc, Tile, 0, 0, Side, Side);
            creature.ObjectFlags |= WorldObject.Wading;
            Assert.IsNull(At(creature, 10, 2));
            Assert.AreSame(creature, At(creature, 10, Side + 10));
        }

        [Test]
        public void ASmallCreatureIsFoundWhereItIsDrawn()
        {
            WorldObject rat = Add(ObjectType.Npc, Tile, 0, 0, Side, Side);
            rat.BlitScale = 50;
            rat.transform.localScale = Vector3.one * rat.DrawnScale;
            Assert.AreSame(rat, At(rat, 5, 10));
            Assert.AreSame(rat, At(rat, 3, 10)); // two points of the screen aside
            Assert.IsNull(At(rat, 2, 10));
        }

        [Test]
        public void AShadowInThePictureIsNotTheThing()
        {
            WorldObject tree = Add(ObjectType.Scenery, Tile, 0, 0, Side, Side, index: 1);
            Assert.IsNull(At(tree, 10, 10));
        }

        [Test]
        public void ThePlayerIsFoundLikeAnybody()
        {
            WorldObject creature = Add(ObjectType.Npc, Tile, 0, 0, Side, Side), player = AddPlayer(Near, 0, 0, 5, Side);
            Lay(player, creature);
            Assert.AreSame(player, At(creature, 2, 10));
            Assert.AreSame(creature, At(creature, 10, 10));
            creature.DrawnOn = Near + Vector2Int.up;
            Assert.AreSame(creature, At(creature, 2, 10));
        }

        [Test]
        public void WhereThePlayerStandsTheOthersComeFirst()
        {
            WorldObject player = AddPlayer(Tile, 0, 0, 1, 1), chest = Add(ObjectType.Container, Tile, 0, 0, 1, 1);
            Vector3 ground = IsoProjection.TileToWorld(Tile.x, Tile.y, PixelsPerUnit);
            Assert.AreSame(chest, _world.ObjectUnder(ground));
            Assert.AreSame(player, _world.ObjectUnder(ground, body => body == chest));
            Assert.IsNull(_world.ObjectUnder(ground, body => body == chest || body == player));
        }

        [Test]
        public void AFingerBesideThePlayerMeansTheGround()
        {
            WorldObject player = AddPlayer(Tile, 0, 0, 5, Side);
            Assert.IsNull(At(player, 10, 10, isFinger: true));
            Assert.AreSame(player, At(player, 6, 10, isFinger: true));
        }

        [TestCase(0x200u, 0u, ExpectedResult = true)]
        [TestCase(0u, 1u, ExpectedResult = true)]
        [TestCase(0x300u, 0u, ExpectedResult = false)] // OF_DONTDRAW
        [TestCase(0u, 0u, ExpectedResult = false)]
        public bool TheInvisibleIsFoundThoughItIsNotDrawn(uint objectFlags, uint spellFlags)
        {
            WorldObject creature = Add(ObjectType.Npc, Tile, 0, 0, Side, Side);
            creature.ObjectFlags = objectFlags;
            creature.SpellFlags = spellFlags;
            creature.View.enabled = false;
            return At(creature, 10, 10) == creature;
        }

        [Test]
        public void WhatLiesOnANearerTileIsFoundUnderWhatIsDrawnOverIt()
        {
            WorldObject bush = Add(ObjectType.Scenery, Tile, 0, 0, Side, Side), corpse = Add(ObjectType.Npc, Near, 0, 0, Side, Side);
            corpse.ObjectFlags |= WorldObject.Flat;
            _world.Relist(corpse);
            Lay(corpse, bush);
            Assert.Less(corpse.View.sortingOrder, bush.View.sortingOrder);
            Assert.AreSame(corpse, At(bush, 10, 10));
            Assert.AreSame(bush, _world.ObjectUnder(bush.transform.position, body => body == corpse));
        }

        [Test]
        public void WhatLiesOnTheSameTileOrFartherIsNotFoundUnderWhatStands([Values(6, 7)] int row)
        {
            WorldObject bush = Add(ObjectType.Scenery, Tile, 0, 0, Side, Side), coin = Add(ObjectType.Gold, new Vector2Int(Tile.x, row), 0, 0, Side, Side);
            coin.ObjectFlags |= WorldObject.Flat;
            _world.Relist(coin);
            Lay(coin, bush);
            Assert.AreSame(bush, At(bush, 10, 10));
        }

        private static bool IsNoWall(WorldObject body) => body.Type != ObjectType.Wall;

        // At a pixel of the picture of a thing, counted from its upper left corner.
        private WorldObject At(WorldObject thing, int x, int y, bool isFinger = false)
        {
            var aside = new Vector3(x + 0.5f - Side / 2f, Side / 2f - y - 0.5f) / PixelsPerUnit;
            return _world.ObjectUnder(thing.transform.position + aside, isTarget: IsNoWall, isFinger: isFinger);
        }

        // The picture hangs far above the ground, where nothing stands on the tiles.
        private static void Lay(WorldObject over, WorldObject under) => over.transform.position = under.transform.position;

        // The player has no place among the things of the map.
        private WorldObject AddPlayer(Vector2Int tile, int left, int top, int width, int height)
        {
            WorldObject player = Add(ObjectType.Pc, tile, left, top, width, height);
            _world.Deregister(player);
            _world.TrackPlayerSector(player, tile);
            return player;
        }

        // A picture of which only the given part is drawn.
        private WorldObject Add(ObjectType type, Vector2Int tile, int left, int top, int width, int height, bool isMirrored = false, byte index = 5)
        {
            var indices = new byte[Side * Side];
            for (int y = top; y < top + height; y++)
                for (int x = left; x < left + width; x++) indices[y * Side + x] = index;
            var body = new GameObject().AddComponent<WorldObject>();
            body.transform.SetParent(_root.transform);
            body.View = body.gameObject.AddComponent<SpriteRenderer>();
            body.View.sprite = Sprite.Create(_texture, new Rect(0, 0, Side, Side), Vector2.one * 0.5f, PixelsPerUnit);
            _world.Shapes.Note(body.View.sprite, new ArtFrame(Side, Side, 0, 0, 0, 0, indices), isMirrored, isKept: type == ObjectType.Npc);
            body.Type = type;
            body.Tile = tile;
            _world.Register(body);
            body.transform.position = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit) + Vector3.up;
            return body;
        }
    }
}
