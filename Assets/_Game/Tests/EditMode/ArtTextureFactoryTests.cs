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
            Texture2D texture = ArtTextureFactory.CreateTexture(frame, Palette, mirror);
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

        [Test]
        public void TileGridPreservesRowsAlphaAndEmptyGutters()
        {
            var frame = new ArtFrame(3, 2, 0, 0, 0, 0, new byte[] { 1, 0, 2, 2, 0, 0 });
            Texture2D a = ArtTextureFactory.CreateTexture(frame, Palette);
            Texture2D b = ArtTextureFactory.CreateTexture(frame, Palette, true);
            Texture2D atlas = null;
            try
            {
                var sources = new[] { b, a, a, b, b };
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
                    Color32[] pixels = sources[i].GetPixels32();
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
            var a = new Texture2D(256, 256, TextureFormat.RGBA32, false);
            var b = new Texture2D(128, 128, TextureFormat.RGBA32, false);
            try
            {
                var tooMany = new Texture2D[50];
                System.Array.Fill(tooMany, a);
                Assert.IsNull(TileMapRenderer.CreateTileGrid(tooMany, out _, out _));
                Assert.IsNull(TileMapRenderer.CreateTileGrid(new[] { a, b }, out _, out _));
                a.Apply(false, true);
                Assert.IsNull(TileMapRenderer.CreateTileGrid(new[] { a }, out _, out _));
            }
            finally
            {
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
            }
        }

        [TestCase(0, 0)]
        [TestCase(3, 0)]
        [TestCase(0, 3)]
        public void EmptyFrameKeepsTransparentFallback(int width, int height)
        {
            var frame = new ArtFrame(width, height, 0, 0, 0, 0, System.Array.Empty<byte>());
            Texture2D texture = ArtTextureFactory.CreateTexture(frame, Palette);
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
    }
}
