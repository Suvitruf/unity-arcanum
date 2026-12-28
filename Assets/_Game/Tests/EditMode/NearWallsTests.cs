using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The walls between the player and the viewer (wallcheck_recalc, 0x437E50). The player stands in the
    /// block of tiles from -1 to 1. Its walls are on the tiles 2 and -2.</summary>
    public sealed class NearWallsTests
    {
        private const int AlongY = 4, AlongYBehind = 0, AlongX = 6;

        private GameObject _root;
        private WorldState _world;
        private NearWalls _walls;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("walls");
            _world = new WorldState();
            _walls = new NearWalls(_world);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void TheWallBeforeThePlayerIsSeenThroughAndItsEndsByHalf()
        {
            WorldObject[] wall = Wall(2, AlongY);

            Assert.IsTrue(_walls.LookFrom(Vector2Int.zero));

            CollectionAssert.AreEquivalent(new Dictionary<WorldObject, SeeThrough>
            {
                { wall[0], SeeThrough.Right },
                { wall[1], SeeThrough.Both },
                { wall[2], SeeThrough.Both },
                { wall[3], SeeThrough.Both },
                { wall[4], SeeThrough.Left },
            }, _walls.Found);
        }

        [Test]
        public void TheWallsBehindThePlayerStayWhole()
        {
            Wall(-2, AlongY);
            for (int x = -2; x <= 2; x++) Add(x, -2, AlongX);

            _walls.LookFrom(Vector2Int.zero);

            Assert.IsEmpty(_walls.Found);
        }

        [Test]
        public void AWholeWallSparesTheNextOneButNotOneWithAGap()
        {
            WorldObject[] near = Wall(2, AlongY), far = Wall(6, AlongY);
            _walls.LookFrom(Vector2Int.zero);
            Assert.IsTrue(_walls.Found.ContainsKey(near[2]));
            Assert.IsFalse(_walls.Found.ContainsKey(far[2]));

            _world.Deregister(near[2]);
            _walls.LookAgain();
            Assert.IsTrue(_walls.Found.ContainsKey(near[1]));
            Assert.IsTrue(_walls.Found.ContainsKey(far[2]));
        }

        [Test]
        public void AtTheSameSideOfTheBlockNothingIsLookedAtAgain()
        {
            Wall(2, AlongY);
            _walls.LookFrom(Vector2Int.zero);
            Assert.IsFalse(_walls.LookFrom(Vector2Int.zero));
            Assert.IsFalse(_walls.LookFrom(new Vector2Int(0, 1)));
            Assert.IsTrue(_walls.LookFrom(new Vector2Int(-1, -1)));

            _walls.Forget();
            Assert.IsEmpty(_walls.Found);
            Assert.IsTrue(_walls.LookFrom(new Vector2Int(-1, -1)));
        }

        // The near side of a tile is before the player who stands on it, the far side behind.
        [TestCase(AlongY, 3)]
        [TestCase(AlongYBehind, 0)]
        public void OnTheTileOfAWallTheSideOfTheTileDecides(int rotation, int seenThrough)
        {
            Wall(2, rotation);
            _walls.LookFrom(new Vector2Int(2, 0));

            int count = 0;
            foreach (SeeThrough towards in _walls.Found.Values)
                if (towards == SeeThrough.Both) count++;
            Assert.AreEqual(seenThrough, count);
        }

        [TestCase(true, 0u)]
        [TestCase(false, 1u)]
        [TestCase(false, 2u)]
        public void AWallThatIsGoneIsAGap(bool isOff, uint flags)
        {
            WorldObject[] near = Wall(2, AlongY), far = Wall(6, AlongY);
            near[2].Off = isOff;
            near[2].ObjectFlags = flags;

            _walls.LookFrom(Vector2Int.zero);

            Assert.IsFalse(_walls.Found.ContainsKey(near[2]));
            Assert.IsTrue(_walls.Found.ContainsKey(far[2]));
        }

        [Test]
        public void OnATileWithTwoWallsTheFarOneIsTaken()
        {
            Wall(2, AlongY);
            WorldObject far = Add(2, 0, AlongYBehind);

            _walls.LookFrom(Vector2Int.zero);

            Assert.AreEqual(SeeThrough.Both, _walls.Found[far]);
            Assert.AreEqual(5, _walls.Found.Count);
        }

        private WorldObject[] Wall(int x, int rotation)
        {
            var wall = new WorldObject[5];
            for (int i = 0; i < wall.Length; i++) wall[i] = Add(x, i - 2, rotation);
            return wall;
        }

        private WorldObject Add(int x, int y, int rotation)
        {
            var wall = new GameObject("wall").AddComponent<WorldObject>();
            wall.transform.SetParent(_root.transform);
            wall.Type = ObjectType.Wall;
            wall.ArtId = (uint)rotation << 11;
            wall.Tile = new Vector2Int(x, y);
            wall.TileKey = DrawOrder.KeyOf(ObjectType.Wall, rotation, 0, 0);
            _world.Register(wall);
            return wall;
        }
    }
}
