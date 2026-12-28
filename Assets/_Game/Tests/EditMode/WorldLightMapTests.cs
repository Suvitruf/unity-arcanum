using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class WorldLightMapTests
    {
        private static readonly Color32 Indoor = new Color32(90, 80, 70, 255), Outdoor = new Color32(200, 220, 240, 255);
        private static readonly RectInt Cells = new RectInt(-20, -20, 40, 40);

        // A mask of one colour, hung on its centre.
        private static LightSource Light(byte brightness, int x, int y, uint flags = 0, Vector2Int tile = default, int width = 401, int height = 201)
        {
            var colors = new ArtColor[256];
            colors[1] = new ArtColor(brightness, brightness, brightness);
            var pixels = new byte[width * height];
            System.Array.Fill(pixels, (byte)1);
            var frame = new ArtFrame(width, height, width / 2, height / 2, 0, 0, pixels);
            var art = new ArtFile(1, 0, 0, 1, new[] { new ArtPalette(colors) }, new[] { new ArtRotation(new[] { frame }) });
            Assert.IsTrue(LightSource.TryCreate(art, 0x90000000, x, y, new Color32(255, 255, 255, 255), flags, 0, tile, out LightSource source));
            return source;
        }

        private static WorldLightMap Map(params LightSource[] lights)
        {
            var map = new WorldLightMap();
            map.Build(Cells, new List<LightSource>(lights), Indoor, Outdoor);
            return map;
        }

        [Test]
        public void WithoutLightsEveryLayerIsTheAmbientColour()
        {
            WorldLightMap map = Map();
            for (int layer = 0; layer < WorldLightMap.Pixels; layer++)
                Assert.That(map.At(layer, 3, -7), Is.EqualTo(layer % 2 == 0 ? Indoor : Outdoor), "layer " + layer);
        }

        // sub_4DA360 adds up the bright and the dark lights apart; sub_4D89E0 takes them one after another.
        [Test]
        public void TheGroundSumsBrightAndDarkApartAndAnObjectTakesThemInTurn()
        {
            LightSource bright = Light(100, 0, 0), dark = Light(60, 0, 0, LightSource.Dark);
            WorldLightMap map = Map(dark, bright, bright);
            Assert.That(map.At(WorldLightMap.Ground + 1, 0, 0), Is.EqualTo(new Color32(195, 195, 195, 255)));
            Assert.That(map.At(WorldLightMap.Objects + 1, 0, 0), Is.EqualTo(new Color32(255, 255, 255, 255)));
            Assert.That(map.At(WorldLightMap.Ground, 0, 0), Is.EqualTo(new Color32(195, 195, 195, 255)));
            Assert.That(Map(dark).At(WorldLightMap.Ground, 0, 0), Is.EqualTo(new Color32(30, 20, 10, 255)));
        }

        [Test]
        public void ALightEndsWithItsMask()
        {
            WorldLightMap map = Map(Light(50, 0, 0));
            Assert.That(map.At(WorldLightMap.Objects, 5, 5), Is.EqualTo(new Color32(140, 130, 120, 255)));
            Assert.That(map.At(WorldLightMap.Objects, -5, -5), Is.EqualTo(new Color32(140, 130, 120, 255)));
            Assert.That(map.At(WorldLightMap.Objects, 6, 0), Is.EqualTo(Indoor));
            Assert.That(map.At(WorldLightMap.Objects, 0, -6), Is.EqualTo(Indoor));
        }

        // The shade of a tree has one clear pixel, where the tree itself stands.
        [Test]
        public void ATreeIsNotDarkenedByItsOwnShade()
        {
            LightSource shade = Light(60, 45, 27, LightSource.Dark);
            shade.Frame.Indices[shade.Frame.HotY * shade.Frame.Width + shade.Frame.HotX] = 0;
            WorldLightMap map = Map(shade, Light(20, 0, 0, LightSource.Dark));
            Assert.That(map.At(WorldLightMap.Objects, 1, 1), Is.EqualTo(new Color32(10, 0, 0, 255)));
            // Pixel 5 of 40 across and 7 of 20 down, each counted from 1.
            Assert.That(map.At(WorldLightMap.Pixels, 1, 1), Is.EqualTo(new Color32(70, 60, 50, 6)));
            Assert.That(map.At(WorldLightMap.Pixels + 1, 1, 1), Is.EqualTo(new Color32(180, 200, 220, 8)));
            Assert.That(map.At(WorldLightMap.Pixels, 2, 1).a, Is.Zero);
        }

        // LF_INDOOR and LF_OUTDOOR: a window lets in the colour of the hour, not one of its own.
        [Test]
        public void AWindowGivesTheColourOfTheOtherSide()
        {
            LightSource window = Light(255, 0, 0, LightSource.Outdoor);
            Assert.That(window.TintNow(Indoor, Outdoor), Is.EqualTo(Outdoor));
            Assert.That(Map(window).At(WorldLightMap.Objects, 0, 0), Is.EqualTo(new Color32(255, 255, 255, 255)));
            Assert.That(Light(255, 0, 0, LightSource.Indoor).TintNow(Indoor, Outdoor), Is.EqualTo(Indoor));
        }

        // The point (0, -1) is the top corner of tile (0, 0): the corner of tiles (-1..0, -1..0).
        [TestCase(0, 0, true, true)]
        [TestCase(-1, 0, false, true)]
        [TestCase(0, -1, true, false)]
        [TestCase(-1, -1, false, false)]
        public void AWallTakesLightOnlyFromItsNearSide(int x, int y, bool alongX, bool alongY)
        {
            WorldLightMap map = Map(Light(50, 0, 0, tile: new Vector2Int(x, y)));
            Color32 lit = new Color32(140, 130, 120, 255);
            Assert.That(map.At(WorldLightMap.WallsX, 0, -1), Is.EqualTo(alongX ? lit : Indoor));
            Assert.That(map.At(WorldLightMap.WallsY, 0, -1), Is.EqualTo(alongY ? lit : Indoor));
        }

        // What the player sees and what sneaking and the skills ask for are one light.
        [Test]
        public void AnObjectIsAsBrightAsTheSkillsTakeIt()
        {
            var random = new System.Random(7);
            var lights = new List<LightSource>();
            for (int i = 0; i < 12; i++)
                lights.Add(Light((byte)random.Next(20, 200), random.Next(-500, 500), random.Next(-300, 300), i % 3 == 0 ? LightSource.Dark : 0u));
            WorldLightMap map = Map(lights.ToArray());
            var route = new RouteLighting((Vector2Int tile, out Color32 indoor, out Color32 outdoor, out bool isOutdoors) =>
            {
                indoor = Indoor;
                outdoor = Outdoor;
                isOutdoors = tile.x >= 0;
            });
            foreach (LightSource light in lights) route.Add(light);
            for (int x = -4; x <= 4; x++)
            {
                for (int y = -4; y <= 4; y++)
                {
                    int i = y - x, j = y + x;
                    Assert.That(map.At(WorldLightMap.Objects + (x >= 0 ? 1 : 0), i, j), Is.EqualTo(route.ColorAt(new Vector2Int(x, y), 40 * i, 20 * j)), $"tile {x}, {y}");
                }
            }
        }

        [Test]
        public void TheListOfLightsChangesOnlyWithTheLights()
        {
            LightSource still = Light(50, 0, 0), moved = Light(50, 1, 0);
            var list = new LightSourceList();
            void Gather(params LightSource[] lights)
            {
                list.Begin();
                foreach (LightSource light in lights) list.Add(Vector2Int.zero, light);
                list.End();
            }

            Gather(still);
            int version = list.Version;
            Gather(still);
            Assert.That(list.Version, Is.EqualTo(version));
            Gather(still, moved);
            Assert.That(list.Version, Is.Not.EqualTo(version));
            Assert.That(list.Sources[0].Left, Is.EqualTo(moved.Left)); // the engine goes from the last one placed
            Gather();
            Assert.That(list.Sources, Is.Empty);
        }

        [Test]
        public void ALampSwitchedByTheClockIsNoChangeForTheSave()
        {
            var root = new GameObject("lamp");
            try
            {
                var lamp = root.AddComponent<WorldObject>();
                lamp.Type = ObjectType.Scenery;
                lamp.Oid = "lamp";
                lamp.SceneryFlags = 4;
                var deltas = new WorldDeltas();
                deltas.OnMaterialized(lamp, "map");
                void Switch(bool off)
                {
                    lamp.Off = off;
                    lamp.ObjectFlags = off ? lamp.ObjectFlags | 2u : lamp.ObjectFlags & ~2u;
                }

                Switch(true);
                Assert.IsTrue(deltas.IsUnchanged(lamp));
                lamp.SceneryFlags = 0;
                Assert.IsFalse(deltas.IsUnchanged(lamp));
                lamp.SceneryFlags = 4;
                lamp.ArtId = 5;
                deltas.Flush(lamp);
                var save = new WorldSaveData();
                deltas.WriteTo(save);
                Assert.IsNull(save.Maps["map"]["lamp"].Off);
                Assert.IsNull(save.Maps["map"]["lamp"].ObjectFlags);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
