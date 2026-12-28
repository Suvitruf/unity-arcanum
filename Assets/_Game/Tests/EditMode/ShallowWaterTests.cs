using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>What stands in a bog or a sewer (<c>sub_444270</c>, 0x444270).</summary>
    public sealed class ShallowWaterTests
    {
        private const uint WaterWalking = 0x40000, NeverWades = 0x4000000;
        private static readonly Vector2Int Shore = new Vector2Int(4, 4), Bog = new Vector2Int(5, 4), Player = new Vector2Int(9, 9);

        private GameObject _root;
        private Sprite _sprite;
        private WorldState _world;
        private ShallowWater _water;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("water");
            _sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), Vector2.one * 0.5f, 100f);
            _world = new WorldState();
            _water = new ShallowWater(_world, new HashSet<Vector2Int> { Bog }.Contains);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_sprite);
        }

        [Test]
        public void ACreatureSinksOnTheTileAndRisesBehindIt()
        {
            WorldObject npc = Make(ObjectType.Npc, Shore);
            _world.Register(npc);
            Assert.IsFalse(npc.IsSunk);
            npc.Tile = Bog;
            Assert.IsTrue(npc.IsSunk);
            npc.Tile = Shore;
            Assert.IsFalse(npc.IsWading);
        }

        [Test]
        public void ThePlayerWhomNobodyPlacesSinksToo()
        {
            WorldObject player = Make(ObjectType.Pc, Bog);
            _water.Step(player, Player);
            Assert.IsFalse(player.IsSunk);
            _water.Step(player, Bog);
            Assert.IsTrue(player.IsSunk);
        }

        // A reed or a boat floats, whoever drew the map decided it. A creature would sink with its first step.
        [Test]
        public void ThingsOfTheMapStayAsTheyWereDrawnAndWhatIsLaidDownSinks()
        {
            WorldObject reed = Make(ObjectType.Scenery, Bog), sword = Make(ObjectType.Weapon, Bog), npc = Make(ObjectType.Npc, Bog);
            _world.Register(reed, isAsStored: true);
            _world.Register(npc, isAsStored: true);
            _world.Register(sword);
            Assert.IsFalse(reed.IsSunk);
            Assert.IsTrue(npc.IsSunk);
            Assert.IsTrue(sword.IsSunk);

            WorldObject sunken = Make(ObjectType.Scenery, Shore);
            sunken.ObjectFlags = WorldObject.Wading;
            _world.Register(sunken, isAsStored: true);
            Assert.IsTrue(sunken.IsSunk);
        }

        [Test]
        public void WhoWalksOnWaterStaysOnTopAndSomeAreNeverAsked()
        {
            WorldObject npc = Make(ObjectType.Npc, Bog), other = Make(ObjectType.Npc, Bog);
            other.ObjectFlags = NeverWades;
            _world.Register(npc);
            _world.Register(other);
            Assert.IsFalse(other.IsWading);
            npc.ObjectFlags |= WaterWalking;
            Assert.IsTrue(npc.IsWading);
            Assert.IsFalse(npc.IsSunk);
        }

        [Test]
        public void ThePictureIsFoundWhereItIsDrawn()
        {
            WorldObject npc = Make(ObjectType.Npc, Shore);
            _world.Register(npc);
            float before = npc.PictureBounds.center.y;
            npc.Tile = Bog;
            Assert.AreEqual(before - 0.15f, npc.PictureBounds.center.y, 1e-4f);
        }

        [Test]
        public void StandingInWaterIsNoChangeOfACreatureForTheSave()
        {
            const string Map = "maps/bog";
            var deltas = new WorldDeltas();
            WorldObject npc = Make(ObjectType.Npc, Bog);
            npc.Oid = "npc";
            deltas.OnMaterialized(npc, Map);
            _world.Register(npc, isAsStored: true);
            Assert.IsTrue(npc.IsWading);
            deltas.Flush(npc);
            var saved = new WorldSaveData();
            deltas.WriteTo(saved);
            Assert.IsFalse(saved.Maps.TryGetValue(Map, out Dictionary<string, ObjectDelta> changes) && changes.Count > 0);
        }

        private WorldObject Make(ObjectType type, Vector2Int tile)
        {
            var go = new GameObject(type.ToString());
            go.transform.SetParent(_root.transform, false);
            go.transform.localPosition = IsoProjection.TileToWorld(tile.x, tile.y, 100f);
            var body = go.AddComponent<WorldObject>();
            body.View = go.AddComponent<SpriteRenderer>();
            body.View.sprite = _sprite;
            body.Type = type;
            body.Tile = tile;
            return body;
        }
    }
}
