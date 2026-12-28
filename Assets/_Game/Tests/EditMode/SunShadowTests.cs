using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SunShadowTests
    {
        private static readonly Rect Shape = new Rect(0.25f, 0.5f, 0.1f, 0.2f);

        private static StandingPicture Picture(int width, int height, int hotX, int below)
            => new StandingPicture(new Vector2(width, height), new Vector2(hotX, below));

        [TestCase(0f)]
        [TestCase(5.9f)]
        [TestCase(6f)]
        [TestCase(18f)]
        [TestCase(23f)]
        public void ThereIsNoSunAtNight(float hour) => Assert.That(SunShadow.At(hour).Strength, Is.Zero);

        [Test]
        public void TheShadowsGoRoundWithTheSun()
        {
            SunShadow morning = SunShadow.At(8f), noon = SunShadow.At(12f), evening = SunShadow.At(16f);
            Assert.That(noon.Shift.x, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(morning.Shift.x, Is.LessThan(-0.3f));
            Assert.That(evening.Shift.x, Is.EqualTo(-morning.Shift.x).Within(1e-4f));
            Assert.That(evening.Shift.y, Is.EqualTo(morning.Shift.y).Within(1e-4f));
            Assert.That(morning.Shift.magnitude, Is.GreaterThan(noon.Shift.magnitude));
            Assert.That(noon.Strength, Is.EqualTo(1f));
            Assert.That(SunShadow.At(6.2f).Strength, Is.InRange(0.001f, 0.2f));
            for (float hour = 6.1f; hour < 18f; hour += 0.1f)
                Assert.That(SunShadow.At(hour).Shift.y, Is.GreaterThan(0.2f), "it always falls towards the viewer");
        }

        // The ends of the foot of a wall, from the middle of its tile (Shaders/WorldLight.hlsl, ArcWallLight).
        [TestCase(0, 0, -20, 40, 0)]
        [TestCase(2, 0, 20, 40, 0)]
        [TestCase(4, -40, 0, 0, 20)]
        [TestCase(6, -40, 0, 0, -20)]
        public void AWallStandsOnTheEdgeOfItsTile(int rotation, int x0, int y0, int x1, int y1)
        {
            var tile = new Vector2Int(-3, 11);
            int cx = 40 * (tile.y - tile.x), cy = 20 * (tile.y + tile.x);
            StandingPicture.WallFoot(tile, rotation, out float atZero, out float slope);
            Assert.That(atZero + slope * (cx + x0), Is.EqualTo(cy + y0));
            Assert.That(atZero + slope * (cx + x1), Is.EqualTo(cy + y1));
        }

        [Test]
        public void APixelIsAsHighAsItLiesAboveTheFoot()
        {
            var corners = new List<StandingPicture.Corner>();
            Picture(100, 200, 30, 10).Stand(new Vector2(500f, 300f), false, 300f, 0f, Shape, corners);
            Assert.That(corners, Has.Count.EqualTo(4));
            Assert.That(corners[0].Ground, Is.EqualTo(new Vector3(470f, 300f, 190f)));
            Assert.That(corners[1].Ground, Is.EqualTo(new Vector3(570f, 300f, 190f)));
            Assert.That(corners[2].Ground, Is.EqualTo(new Vector3(570f, 300f, -10f)));
            Assert.That(corners[3].Ground, Is.EqualTo(new Vector3(470f, 300f, -10f)));
            Assert.That(corners[0].Uv, Is.EqualTo(new Vector2(Shape.xMin, Shape.yMax)));
            Assert.That(corners[2].Uv, Is.EqualTo(new Vector2(Shape.xMax, Shape.yMin)));

            // Drawn from right to left, over a wall that goes down to the right.
            corners.Clear();
            Picture(100, 200, 30, 10).Stand(new Vector2(500f, 300f), true, 50f, 0.5f, Shape, corners);
            Assert.That(corners[0].Ground, Is.EqualTo(new Vector3(530f, 315f, 205f)));
            Assert.That(corners[1].Ground, Is.EqualTo(new Vector3(430f, 265f, 155f)));
        }

        [Test]
        public void ARoofLiesOnTheWalls()
        {
            var corners = new List<StandingPicture.Corner>();
            Picture(320, 160, 0, 160).Lie(new Vector2(-100f, 40f), Roof.Height, Shape, corners);
            Assert.That(corners[0].Ground, Is.EqualTo(new Vector3(-100f, 160f, 120f)));
            Assert.That(corners[2].Ground, Is.EqualTo(new Vector3(220f, 320f, 120f)));
        }

        // Height of the picture and how much of it is below the foot, of arts of the game.
        [TestCase(267, 5, true, false, TestName = "a young pine")]
        [TestCase(148, 9, true, false, TestName = "a street lamp")]
        [TestCase(165, 45, true, false, TestName = "rocks")]
        [TestCase(195, 92, false, false, TestName = "a pool of lava")]
        [TestCase(94, 40, false, false, TestName = "a patch of grass")]
        [TestCase(40, 5, false, false, TestName = "a box")]
        [TestCase(28, -80, false, true, TestName = "a sign on a wall")]
        public void OnlyWhatStandsThrowsAShadow(int height, int below, bool isTall, bool isHanging)
        {
            StandingPicture picture = Picture(100, height, 50, below);
            Assert.That(picture.IsTall, Is.EqualTo(isTall));
            Assert.That(picture.IsHanging, Is.EqualTo(isHanging));
        }

        [Test]
        public void TheShapesLieApartInOneTexture()
        {
            var shapes = new ShadowShapes();
            try
            {
                var taken = new List<RectInt>();
                for (int i = 0; shapes.TryTake(20 + i * 37 % 180, 30 + i * 53 % 200, out Vector2Int corner); i++)
                    taken.Add(new RectInt(corner, new Vector2Int(20 + i * 37 % 180, 30 + i * 53 % 200)));
                Assert.That(shapes.IsFull);
                Assert.That(taken, Has.Count.GreaterThan(150));
                for (int i = 0; i < taken.Count; i++)
                {
                    Assert.That(taken[i].xMax <= ShadowShapes.Side && taken[i].yMax <= ShadowShapes.Side);
                    for (int j = 0; j < i; j++) Assert.That(taken[i].Overlaps(taken[j]), Is.False, $"{taken[i]} {taken[j]}");
                }

                shapes.Clear();
                Assert.That(shapes.IsFull, Is.False);
                Assert.That(shapes.TryTake(10, 10, out Vector2Int first) && first == Vector2Int.zero);
            }
            finally
            {
                Object.DestroyImmediate(shapes.Texture);
            }
        }

        // Two transforms, one inside the other, have to do what the slant does.
        [TestCase(1f, 0f, 0.57f, -0.59f)]
        [TestCase(1f, 0f, -0.99f, -0.67f)]
        [TestCase(1f, 0f, 0f, -0.28f)]
        [TestCase(0.6f, 0.8f, 0.48f, -0.36f)]
        [TestCase(-1f, 0f, 0f, 1f)]
        public void AFigureIsLaidOnTheGround(float acrossX, float acrossY, float upX, float upY)
        {
            Vector2 across = new Vector2(acrossX, acrossY), up = new Vector2(upX, upY);
            CritterShadow.Slant(across, up, out float inner, out Vector2 stretch, out float outer);
            Matrix4x4 laid = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0f, 0f, outer), new Vector3(stretch.x, stretch.y, 1f))
                * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, inner));
            Assert.That(Vector2.Distance(laid.MultiplyVector(Vector3.right), across), Is.LessThan(1e-3f));
            Assert.That(Vector2.Distance(laid.MultiplyVector(Vector3.up), up), Is.LessThan(1e-3f));
        }

        // rules/Lighting *.mes: the sky of the main map, of the mines, of the Void and of the maps in the dark.
        [TestCase("74, 80, 98, 74, 80, 98", "255, 255, 255, 74, 80, 98", true)]
        [TestCase("0, 0, 0, 74, 80, 98", "", false)]
        [TestCase("105, 160, 228, 105, 160, 228", "230, 133, 133, 230, 133, 133", false)]
        [TestCase("219, 137, 125, 219, 137, 125", "", false)]
        [TestCase("255, 255, 255, 255, 255, 255", "", false)]
        public void TheSunShinesOnlyWhereTheDayIsBrighterThanTheNight(string midnight, string noon, bool expected)
        {
            var rows = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(0, midnight), new KeyValuePair<int, string>(12, noon), new KeyValuePair<int, string>(23, midnight) };
            Color32[,] scheme = WorldLight.ParseScheme(new MesFile(rows));
            Assert.That(SunShadows.HasSun(scheme), Is.EqualTo(expected));
        }

        [Test]
        public void ASectorKnowsOfEveryChangeOfItsFixtures()
        {
            var state = new WorldState();
            Vector2Int here = Vector2Int.zero, there = new Vector2Int(-1, 0);
            var found = new List<WorldObject>();
            var made = new List<GameObject>();
            WorldObject Make(ObjectType type, int x, int y)
            {
                var body = new GameObject(type.ToString()).AddComponent<WorldObject>();
                made.Add(body.gameObject);
                body.Type = type;
                body.Tile = new Vector2Int(x, y);
                state.Register(body);
                return body;
            }

            try
            {
                Make(ObjectType.Npc, 5, 5).Tile = new Vector2Int(6, 5);
                Assert.That(state.FixtureRevision(here), Is.Zero, "a creature is none of them");

                WorldObject tree = Make(ObjectType.Scenery, 63, 0), wall = Make(ObjectType.Wall, 0, 63);
                int before = state.FixtureRevision(here);
                state.CollectFixtures(here, found);
                Assert.That(found, Is.EquivalentTo(new[] { tree, wall }));

                wall.SetArt(7);
                Assert.That(state.FixtureRevision(here), Is.EqualTo(before), "nothing to see yet");
                wall.View = wall.gameObject.AddComponent<SpriteRenderer>();
                wall.Pictures = new System.WeakReference<IObjectPictures>(null);
                wall.SetArt(8);
                Assert.That(state.FixtureRevision(here), Is.EqualTo(before + 1));

                tree.Tile = new Vector2Int(-1, 0);
                Assert.That(state.FixtureRevision(here), Is.EqualTo(before + 2));
                Assert.That(state.FixtureRevision(there), Is.EqualTo(1));
                state.Deregister(tree);
                Assert.That(state.FixtureRevision(there), Is.EqualTo(2));
                found.Clear();
                state.CollectFixtures(there, found);
                Assert.That(found, Is.Empty);
            }
            finally
            {
                foreach (GameObject body in made) Object.DestroyImmediate(body);
            }
        }
    }
}
