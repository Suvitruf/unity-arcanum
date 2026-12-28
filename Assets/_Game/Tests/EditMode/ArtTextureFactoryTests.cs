using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Arcanum.Formats.Art;
using Arcanum.Runtime.Art;
using Arcanum.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class ArtTextureFactoryTests
    {
        private static readonly ArtPalette Palette = new ArtPalette(new[]
        {
            new ArtColor(255, 255, 255), new ArtColor(7, 9, 11), new ArtColor(12, 14, 16),
        });

        [TestCase(false)]
        [TestCase(true)]
        public void TextureKeepsPaletteTransparencyAndRowOrder(bool mirror)
        {
            var frame = new ArtFrame(3, 2, 0, 0, 0, 0, new byte[] { 1, 2, 0, 2, 0, 1 });
            var a = new Color32(7, 9, 11, 255);
            var b = new Color32(12, 14, 16, 255);
            var clear = default(Color32);
            Texture2D texture = ArtTextureFactory.CreateTexture(frame, Palette, mirror, keepsPixels: true);
            try
            {
                Assert.AreEqual(TextureFormat.RGBA32, texture.format);
                Assert.AreEqual(1, texture.mipmapCount);
                var expected = mirror ? new[] { a, clear, b, clear, b, a } : new[] { b, clear, a, a, b, clear };
                CollectionAssert.AreEqual(expected, texture.GetPixels32());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        // A picture that is only drawn lives on the graphics card alone.
        [Test]
        public void OnlyWhoAsksForThePixelsGetsASecondCopy()
        {
            var frame = new ArtFrame(3, 2, 0, 0, 0, 0, new byte[] { 1, 0, 2, 2, 0, 0 });
            Sprite drawn = ArtTextureFactory.CreateSprite(frame, Palette);
            Sprite kept = ArtTextureFactory.CreateSprite(frame, Palette, keepsPixels: true);
            try
            {
                Assert.IsFalse(drawn.texture.isReadable);
                Assert.IsTrue(kept.texture.isReadable);
                Assert.AreEqual(kept.rect, drawn.rect);
                Assert.AreEqual(kept.pivot, drawn.pivot);
                CollectionAssert.AreEqual(kept.vertices, drawn.vertices);
            }
            finally
            {
                foreach (Sprite sprite in new[] { drawn, kept })
                {
                    Texture2D texture = sprite.texture;
                    Object.DestroyImmediate(sprite);
                    Object.DestroyImmediate(texture);
                }
            }
        }

        [Test]
        public void TileGridPreservesRowsAlphaAndEmptyGutters()
        {
            var frame = new ArtFrame(3, 2, 0, 0, 0, 0, new byte[] { 1, 0, 2, 2, 0, 0 });
            var other = new ArtFrame(3, 2, 0, 0, 0, 0, new byte[] { 2, 2, 1, 0, 1, 0 });
            Texture2D a = ArtTextureFactory.CreateTexture(frame, Palette, keepsPixels: true);
            Texture2D b = ArtTextureFactory.CreateTexture(other, Palette, keepsPixels: true);
            Texture2D atlas = null;
            try
            {
                var alone = new[] { b, a, a, b, b };
                TileMapRenderer.TilePicture first = Picture(frame), second = Picture(other);
                var sources = new[] { second, first, first, second, second };
                atlas = TileMapRenderer.CreateTileGrid(sources, out Rect[] rects, out int columns);
                int cursor = 0;
                while (cursor < sources.Length)
                {
                    int next = TileMapRenderer.CopyTileGrid(sources, atlas, rects, columns, cursor, 0);
                    Assert.AreEqual(cursor + 1, next);
                    cursor = next;
                }
                Assert.AreEqual(8, atlas.width);
                Assert.AreEqual(10, atlas.height);
                var expected = new Color32[80];
                for (int i = 0; i < sources.Length; i++)
                {
                    int x = i % 2 * 5, y = i / 2 * 4;
                    Assert.AreEqual(new Rect(x / 8f, y / 10f, 3 / 8f, 2 / 10f), rects[i]);
                    Color32[] pixels = alone[i].GetPixels32();
                    for (int j = 0; j < pixels.Length; j++) expected[(y + j / 3) * 8 + x + j % 3] = pixels[j];
                }
                CollectionAssert.AreEqual(expected, atlas.GetPixels32());
            }
            finally
            {
                if (atlas) Object.DestroyImmediate(atlas);
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
            }
        }

        [Test]
        public void TileGridDeclinesSourcesRequiringUnityPacking()
        {
            TileMapRenderer.TilePicture a = Picture(new ArtFrame(256, 256, 0, 0, 0, 0, new byte[256 * 256]));
            TileMapRenderer.TilePicture b = Picture(new ArtFrame(128, 128, 0, 0, 0, 0, new byte[128 * 128]));
            var tooMany = new TileMapRenderer.TilePicture[50];
            System.Array.Fill(tooMany, a);
            Assert.IsNull(TileMapRenderer.CreateTileGrid(tooMany, out _, out _));
            Assert.IsNull(TileMapRenderer.CreateTileGrid(new[] { a, b }, out _, out _));
        }

        // A tile without pixels leaves its place in the atlas clear, and those of its neighbours alone.
        [Test]
        public void TileGridKeepsTheNeighboursOfAnEmptyFrame()
        {
            var full = new ArtFrame(1, 1, 0, 0, 0, 0, new byte[] { 1 });
            var empty = new ArtFrame(0, 0, 0, 0, 0, 0, System.Array.Empty<byte>());
            var sources = new[] { Picture(full), Picture(empty), Picture(full) };
            Texture2D atlas = TileMapRenderer.CreateTileGrid(sources, out Rect[] rects, out int columns);
            try
            {
                TileMapRenderer.CopyTileGrid(sources, atlas, rects, columns, 0, long.MaxValue);
                Color32[] pixels = atlas.GetPixels32();
                Color32 At(int tile) => pixels[(int)(rects[tile].y * atlas.height) * atlas.width + (int)(rects[tile].x * atlas.width)];
                Assert.AreEqual(new Color32(7, 9, 11, 255), At(0));
                Assert.AreEqual(default(Color32), At(1));
                Assert.AreEqual(new Color32(7, 9, 11, 255), At(2));
            }
            finally
            {
                Object.DestroyImmediate(atlas);
            }
        }

        private static TileMapRenderer.TilePicture Picture(ArtFrame frame) => new TileMapRenderer.TilePicture(frame, Palette);

        [TestCase(0, 0)]
        [TestCase(3, 0)]
        [TestCase(0, 3)]
        public void EmptyFrameKeepsTransparentFallback(int width, int height)
        {
            var frame = new ArtFrame(width, height, 0, 0, 0, 0, System.Array.Empty<byte>());
            Texture2D texture = ArtTextureFactory.CreateTexture(frame, Palette, keepsPixels: true);
            try
            {
                Assert.AreEqual(Mathf.Max(1, width), texture.width);
                Assert.AreEqual(Mathf.Max(1, height), texture.height);
                CollectionAssert.AreEqual(new Color32[texture.width * texture.height], texture.GetPixels32());
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        // Rotations 0, 1, 6 and 7 move the anchor by (-40, +20), and a door is named without its rotation: the same picture
        // hangs in walls of either kind, and neither may be given the anchor of the other.
        [TestCase(1, 5, false)]
        [TestCase(7, 3, true)]
        public void DoorsOfOnePictureKeepTheAnchorOfTheirWall(int shifted, int plain, bool flip)
        {
            const string path = "art/portal/door.art";
            var frame = new ArtFrame(100, 80, 50, 40, 0, 0, Enumerable.Repeat((byte)1, 100 * 80).ToArray());
            var file = new ArtFile(1, 8, 0, 1, new[] { Palette }, new[] { new ArtRotation(new[] { frame }) });
            var made = new List<Sprite> { ArtTextureFactory.CreateSprite(frame, Palette) }; // outside of Unity the test ends here
            Vector2 Of(int rotation, int first)
            {
                var cache = new ArtCache(null, 100f, false);
                ((Dictionary<string, ArtFile>)typeof(ArtCache).GetField("_files", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(cache))[path] = file;
                made.Add(cache.Portal(path, first, 0, flip));
                made.Add(cache.Portal(path, rotation, 0, flip));
                return made[made.Count - 1].pivot;
            }

            try
            {
                Assert.AreEqual(Of(shifted, shifted), Of(shifted, plain));
                Assert.AreEqual(Of(plain, plain), Of(plain, shifted));
                Assert.AreEqual(new Vector2(flip ? 40f : -40f, -20f), Of(shifted, plain) - Of(plain, shifted));
            }
            finally
            {
                foreach (Sprite sprite in made.Distinct())
                {
                    Texture2D texture = sprite.texture;
                    Object.DestroyImmediate(sprite);
                    Object.DestroyImmediate(texture);
                }
            }
        }

        // Nearly every wall of the game has its hot point at 39 of 40 pixels. Two that stand on one tile, or side by side
        // round a corner, have to cover the same columns, or a stripe of the one looks out from behind the other.
        [TestCase(1, false, 1f)]
        [TestCase(3, true, 1f)]
        [TestCase(5, false, -39f)]
        [TestCase(7, true, -39f)]
        public void WallsOfAllDirectionsCoverTheSameColumns(int rotation, bool isMirrored, float left)
        {
            const string path = "art/wall/wall.art";
            var frame = new ArtFrame(40, 80, 39, 60, 0, 0, Enumerable.Repeat((byte)1, 40 * 80).ToArray());
            var file = new ArtFile(1, 8, 0, 1, new[] { Palette }, new[] { new ArtRotation(new[] { frame }) });
            var made = new List<Sprite> { ArtTextureFactory.CreateSprite(frame, Palette) }; // outside of Unity the test ends here
            try
            {
                var cache = new ArtCache(null, 100f, false);
                ((Dictionary<string, ArtFile>)typeof(ArtCache).GetField("_files", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(cache))[path] = file;
                Sprite wall = cache.Wall(path, rotation);
                made.Add(wall);
                Assert.AreEqual(left, isMirrored ? wall.pivot.x - 40f : -wall.pivot.x, 1e-3f);
            }
            finally
            {
                foreach (Sprite sprite in made.Distinct())
                {
                    Texture2D texture = sprite.texture;
                    Object.DestroyImmediate(sprite);
                    Object.DestroyImmediate(texture);
                }
            }
        }
    }
}
