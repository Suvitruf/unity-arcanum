using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>What is drawn of the houses around the player. A house here is three blocks of 4x4 tiles wide and
    /// deep. Of its outer blocks only the inner part is covered.</summary>
    public sealed class HouseViewTests
    {
        private const float Frame = 1f / 60f, PixelsPerUnit = 100f;
        private static readonly Vector2Int Inside = new Vector2Int(6, 6), UnderTheEaves = new Vector2Int(1, 6), Threshold = new Vector2Int(2, 6);

        private static readonly RoofPiece[] House =
        {
            RoofPiece.NorthEastOutside, RoofPiece.North, RoofPiece.NorthWestOutside,
            RoofPiece.East, RoofPiece.Center, RoofPiece.West,
            RoofPiece.SouthEastOutside, RoofPiece.South, RoofPiece.SouthWestOutside,
        };

        private GameObject _root;
        private Sprite _sprite;
        private WorldState _world;
        private HouseView _houses;
        private HashSet<Vector2Int> _street;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("houses");
            _sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), Vector2.one * 0.5f, PixelsPerUnit);
            _world = new WorldState { PixelsPerUnit = PixelsPerUnit };
            _street = new HashSet<Vector2Int>();
            _houses = new HouseView(_world, _street.Contains, null);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_sprite);
        }

        [Test]
        public void TheRoofOverThePlayerIsGoneAtOnceAndTheNextHouseKeepsItsOwn()
        {
            List<Roof> own = AddHouse(0), next = AddHouse(3);
            Go(UnderTheEaves);
            Assert.IsTrue(own.TrueForAll(IsDrawn), "the wall has two sides, and this is the outer one");

            Go(Threshold);
            Assert.IsFalse(own.Exists(IsDrawn));
            Assert.IsTrue(next.TrueForAll(IsDrawn));

            Go(UnderTheEaves);
            Assert.IsTrue(own.TrueForAll(IsDrawn));
        }

        [Test]
        public void WhereNoRoofIsNothingChanges()
        {
            List<Roof> house = AddHouse(0);
            Go(Inside);
            _houses.Remove(house.GetRange(3, 1));
            _houses.Follow(new Vector2Int(4, 6), false, Frame);
            _houses.Follow(new Vector2Int(3, 6), false, Frame); // out through the side that has no roof left
            Assert.IsFalse(IsDrawn(house[4]));
        }

        [Test]
        public void TheHalfOfAHouseThatArrivesLaterIsOpenTooAndClosesWithTheOther()
        {
            List<Roof> house = Roofs(0);
            _houses.Add(house.GetRange(0, 6));
            Go(Inside);
            _houses.Add(house.GetRange(6, 3)); // from the other side of the border of the sectors
            Assert.IsFalse(house.Exists(IsDrawn));

            _houses.Remove(house.GetRange(6, 3));
            Go(UnderTheEaves);
            Assert.IsTrue(house.GetRange(0, 6).TrueForAll(IsDrawn));
        }

        [Test]
        public void ThePlayerWhoStandsWhereASectorArrivesIsUnderItsRoof()
        {
            Go(Inside);
            List<Roof> house = AddHouse(0);
            Assert.IsFalse(house.Exists(IsDrawn));
        }

        [Test]
        public void TheHouseIsClosedWhenThePlayerIsTakenAway()
        {
            List<Roof> house = AddHouse(0), other = AddHouse(5);
            Go(Inside);
            Go(Inside + new Vector2Int(20, 0));
            Assert.IsTrue(house.TrueForAll(IsDrawn));
            Assert.IsFalse(other.Exists(IsDrawn));
        }

        [Test]
        public void WhatStandsIndoorsUnderARoofIsNotDrawn()
        {
            WorldObject chest = Add(ObjectType.Container, new Vector2Int(5, 5));
            WorldObject guard = Add(ObjectType.Npc, new Vector2Int(-9, 5));
            _street.Add(new Vector2Int(3, 5));
            WorldObject lamp = Add(ObjectType.Scenery, new Vector2Int(3, 5));
            AddHouse(0);
            Assert.IsFalse(IsDrawn(chest));
            Assert.IsTrue(IsDrawn(lamp), "not indoors");
            Assert.IsTrue(IsDrawn(guard));

            guard.Tile = new Vector2Int(6, 5);
            Assert.IsFalse(IsDrawn(guard));
            Assert.IsFalse(IsDrawn(Add(ObjectType.Npc, new Vector2Int(6, 6))));

            Go(Inside);
            Assert.IsTrue(IsDrawn(chest) && IsDrawn(guard));
            Go(UnderTheEaves);
            Assert.IsFalse(IsDrawn(chest) || IsDrawn(guard));
            guard.Tile = new Vector2Int(-9, 5);
            Assert.IsTrue(IsDrawn(guard));
        }

        [Test]
        public void WithTheOptionARoofGoesSlowlyAndHidesNothingBeforeItIsBack()
        {
            List<Roof> house = AddHouse(0);
            WorldObject chest = Add(ObjectType.Container, new Vector2Int(5, 5));
            _houses.Follow(UnderTheEaves, true, Frame);
            _houses.Follow(Threshold, true, Frame);
            Assert.That(Corners(house[4].View).x, Is.InRange(0.5f, 0.95f));
            Assert.IsTrue(IsDrawn(chest));
            Wait(Threshold, 2f);
            Assert.IsFalse(house.Exists(IsDrawn));

            _houses.Follow(UnderTheEaves, true, Frame);
            Assert.That(Corners(house[4].View).x, Is.InRange(0.05f, 0.5f));
            Assert.IsTrue(IsDrawn(chest));
            Wait(UnderTheEaves, 2f);
            Assert.IsFalse(house[4].View.HasPropertyBlock());
            Assert.IsFalse(IsDrawn(chest));
        }

        [Test]
        public void TheWallBeforeThePlayerAndTheRoofOnItAreSeenThrough()
        {
            // The player is behind the house, whose wall runs along the tiles 2 of x.
            var walls = new List<WorldObject>();
            for (int y = 10; y <= 14; y++) walls.Add(AddWall(new Vector2Int(2, y), 4));
            WorldObject far = AddWall(new Vector2Int(6, 12), 0);
            List<Roof> house = Roofs(0, 2);
            _houses.Add(house);
            Go(new Vector2Int(0, 12));

            Assert.AreEqual(Vector4.one * (64f / 255f), Corners(walls[2].View));
            Assert.AreEqual(new Vector4(1f, 128f / 255f, 128f / 255f, 1f), Corners(walls[0].View));
            Assert.AreEqual(new Vector4(128f / 255f, 1f, 1f, 128f / 255f), Corners(walls[4].View));
            Assert.IsTrue(walls.TrueForAll(wall => wall.IsSeenThrough));
            Assert.IsFalse(far.IsSeenThrough, "a whole wall is before it");
            Assert.AreEqual(new Vector4(200f / 255f, 80f / 255f, 200f / 255f, 1f), Corners(house[3].View));
            Assert.IsFalse(house[4].View.HasPropertyBlock());

            Go(new Vector2Int(-3, 12)); // not behind it any more, step by step
            Go(new Vector2Int(-20, 12));
            Assert.IsFalse(walls.Exists(wall => wall.IsSeenThrough || wall.View.HasPropertyBlock()));
            Assert.IsFalse(house[3].View.HasPropertyBlock());
        }

        [Test]
        public void AWallAtTheFarSideOfItsTileIsLeftOutUnderASeeThroughRoof()
        {
            for (int y = 11; y <= 13; y++) _street.Add(new Vector2Int(2, y));
            WorldObject near = AddWall(new Vector2Int(2, 12), 4), far = AddWall(new Vector2Int(2, 13), 0), fixedWall = AddWall(new Vector2Int(2, 11), 4);
            fixedWall.WallFlags = 1;
            Go(new Vector2Int(0, 12));
            Assert.IsTrue(IsDrawn(far));

            _houses.Add(Roofs(0, 2));
            Assert.IsFalse(IsDrawn(far));
            Assert.IsTrue(IsDrawn(near) && IsDrawn(fixedWall));
            Assert.IsFalse(fixedWall.IsSeenThrough || fixedWall.View.HasPropertyBlock());
        }

        [Test]
        public void AWallThatWasDestroyedMeanwhileDoesNoHarm()
        {
            WorldObject wall = AddWall(new Vector2Int(2, 12), 4);
            Go(new Vector2Int(0, 12));
            Assert.IsTrue(wall.IsSeenThrough);
            _world.Deregister(wall);
            Object.DestroyImmediate(wall.gameObject);
            Go(new Vector2Int(-20, 12));
            Assert.DoesNotThrow(() => _houses.Add(Roofs(0)));
        }

        [TestCase(5, false, false)]
        [TestCase(1, false, true)] // a shadow in the picture is not the roof
        [TestCase(0, false, true)]
        [TestCase(5, true, false)]
        public void ThePointerFindsNothingUnderTheRoofThatIsDrawnThere(int index, bool isMirrored, bool isFound)
        {
            var tile = new Vector2Int(6, 6);
            Vector3 point = Above(tile);
            var indices = new byte[16];
            indices[2 * 4 + (isMirrored ? 1 : 2)] = (byte)index;
            RoofPiece piece = isMirrored ? RoofPiece.SouthEastInside : RoofPiece.Center;
            _houses.Add(new List<Roof> { new Roof(new Vector2Int(1, 1), ArtOf(piece), View(point), new ArtFrame(4, 4, 0, 0, 0, 0, indices)) });
            _street.Add(new Vector2Int(5, 3));
            WorldObject sign = Add(ObjectType.Scenery, new Vector2Int(5, 3));
            sign.transform.position = point; // hangs before the wall

            Assert.AreSame(isFound ? sign : null, _world.ObjectUnder(point + new Vector3(0.001f, -0.001f)));
            Go(Inside); // the roof is gone
            Assert.AreSame(sign, _world.ObjectUnder(point + new Vector3(0.001f, -0.001f)));
        }

        [Test]
        public void ARoofHangsOverItsOwnTiles()
        {
            const int width = 318, height = 160; // the middle piece of the game's roofs, its hotspot at (-1, 0)
            var texture = new Texture2D(width, height);
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(-1f / width, 1f), PixelsPerUnit);
            try
            {
                var indices = new byte[width * height];
                for (int i = 0; i < indices.Length; i++)
                    if (Mathf.Abs(i % width - 158.5f) + 2f * Mathf.Abs(i / width - 79.5f) < 160f) indices[i] = 5;
                var block = new Vector2Int(1, 1);
                SpriteRenderer view = View(Roof.PlaceOf(block, PixelsPerUnit));
                view.sprite = sprite;
                _houses.Add(new List<Roof> { new Roof(block, ArtOf(RoofPiece.Center), view, new ArtFrame(width, height, -1, 0, 0, 0, indices)) });
                for (int y = 3; y < 9; y++)
                    for (int x = 3; x < 9; x++)
                    {
                        var tile = new Vector2Int(x, y);
                        Assert.AreEqual(Roof.BlockOf(tile) == block, _world.IsRoofAt(Above(tile)), tile.ToString());
                    }
            }
            finally
            {
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void WhereThePointerMeetsNoPictureWhatStandsOnTheTileIsPicked()
        {
            var tile = new Vector2Int(6, 6);
            WorldObject first = Add(ObjectType.Npc, tile), second = Add(ObjectType.Npc, tile);
            AddWall(tile, 4);
            Vector3 corner = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit) + new Vector3(0.1f, 0.05f);
            Assert.AreSame(first, _world.ObjectUnder(corner));
            Assert.AreSame(second, _world.ObjectUnder(corner, body => body == first));

            AddHouse(0); // they are under a roof now
            Assert.IsNull(_world.ObjectUnder(corner));
        }

        private static bool IsDrawn(Roof roof) => !roof.View.forceRenderingOff;

        private static bool IsDrawn(WorldObject body) => !body.View.forceRenderingOff;

        private static Vector4 Corners(SpriteRenderer view)
        {
            var block = new MaterialPropertyBlock();
            view.GetPropertyBlock(block);
            return block.GetVector("_Corners");
        }

        // The point of the picture of a roof that hangs over the tile.
        private static Vector3 Above(Vector2Int tile)
            => IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit) + IsoProjection.ScreenOffset(0f, -120f, PixelsPerUnit);

        // The last four pieces are mirrored ones.
        private static uint ArtOf(RoofPiece piece) => piece > RoofPiece.Center ? (uint)(piece - 9) << 14 | 1u : (uint)piece << 14;

        private void Go(Vector2Int tile) => _houses.Follow(tile, false, Frame);

        private void Wait(Vector2Int tile, float seconds)
        {
            for (float passed = 0f; passed < seconds; passed += Frame) _houses.Follow(tile, true, Frame);
        }

        private List<Roof> AddHouse(int firstBlock)
        {
            List<Roof> house = Roofs(firstBlock);
            _houses.Add(house);
            return house;
        }

        private List<Roof> Roofs(int firstBlock, int firstRow = 0)
        {
            var house = new List<Roof>();
            for (int i = 0; i < House.Length; i++)
            {
                var block = new Vector2Int(firstBlock + i % 3, firstRow + i / 3);
                house.Add(new Roof(block, ArtOf(House[i]), View(Above(block * 4)), new ArtFrame(4, 4, 0, 0, 0, 0, new byte[16])));
            }

            return house;
        }

        private WorldObject AddWall(Vector2Int tile, int rotation)
        {
            WorldObject wall = Add(ObjectType.Wall, tile);
            wall.ArtId = (uint)rotation << 11;
            return wall;
        }

        private WorldObject Add(ObjectType type, Vector2Int tile)
        {
            SpriteRenderer view = View(IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit));
            var body = view.gameObject.AddComponent<WorldObject>();
            body.Type = type;
            body.View = view;
            body.Tile = tile;
            _world.Register(body);
            return body;
        }

        private SpriteRenderer View(Vector3 position)
        {
            var view = new GameObject("view").AddComponent<SpriteRenderer>();
            view.transform.SetParent(_root.transform);
            view.transform.position = position;
            view.sprite = _sprite;
            return view;
        }
    }
}
