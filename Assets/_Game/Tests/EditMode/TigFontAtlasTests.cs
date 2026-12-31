using System;
using System.Linq;
using Arcanum.Formats.Art;
using Arcanum.Runtime.UI;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class TigFontAtlasTests
    {
        private const int LineHeight = 15, BaseLine = 12, Advance = 9;

        // Every character is a block of full ink, 4 wide and 8 tall, that stands on the base line two pixels from the pen;
        // the space is empty, and '|' has a half-covered column to the right of its block.
        private static TigFont Blocks(int hotY = BaseLine)
        {
            var frames = new ArtFrame[225];
            for (int i = 0; i < frames.Length; i++)
            {
                var ink = new byte[Advance * LineHeight];
                char ch = (char)(i + 31);
                for (int y = BaseLine - 8; y < BaseLine && ch != ' '; y++)
                {
                    for (int x = 2; x < 6; x++) ink[y * Advance + x] = 1;
                    if (ch == '|') ink[y * Advance + 6] = 2;
                }
                frames[i] = new ArtFrame(Advance, LineHeight, Advance, hotY, 0, 0, ink);
            }
            var colours = new ArtColor[ArtPalette.ColorCount];
            colours[1] = new ArtColor(255, 255, 255);
            colours[2] = new ArtColor(128, 128, 128);
            return new TigFont(new ArtFile(0, 10, 0, frames.Length, new[] { new ArtPalette(colours) }, new[] { new ArtRotation(frames) }));
        }

        private static TigFontAtlas.Letter Letter(TigFontAtlas atlas, char ch) => atlas.Letters.Single(l => l.Character == ch);

        // Where the outline crosses the middle row of a letter, from the pen, in pixels of the font.
        private static float RightEdge(TigFontAtlas atlas, char ch)
        {
            TigFontAtlas.Letter letter = Letter(atlas, ch);
            int row = (letter.Y + letter.Height / 2) * atlas.Width;
            for (int x = letter.X + letter.Width - 1; x > letter.X; x--)
            {
                int inside = atlas.Picture[row + x - 1], outside = atlas.Picture[row + x];
                if (inside < 128 || outside >= 128) continue;
                float at = x - 0.5f + (inside - 127.5f) / (inside - outside);
                return (at - letter.X + letter.Left) / atlas.Texels;
            }
            throw new InvalidOperationException("No edge in '" + ch + "'.");
        }

        [Test]
        public void TheOutline_RunsWhereTheInkEnds()
        {
            var atlas = new TigFontAtlas(Blocks());
            Assert.AreEqual(6f, RightEdge(atlas, 'A'), 0.05f);
            Assert.AreEqual(6.5f, RightEdge(atlas, '|'), 0.1f, "half a pixel of ink moves it by half a pixel");
        }

        [Test]
        public void TheField_FallsEvenlyWithTheDistance()
        {
            var atlas = new TigFontAtlas(Blocks());
            TigFontAtlas.Letter letter = Letter(atlas, 'A');
            int row = (letter.Y + letter.Height / 2) * atlas.Width;
            int edge = letter.X - letter.Left + 6 * atlas.Texels; // the first texel past the ink
            for (int away = 0; away < 7; away++)
                Assert.AreEqual(127.5 - 255 * (away + 0.5) / (2 * TigFontAtlas.Spread), atlas.Picture[row + edge + away], 3, "texel " + away);
        }

        [Test]
        public void Letters_KeepTheirPlaceOnTheLine()
        {
            var atlas = new TigFontAtlas(Blocks());
            Assert.AreEqual((LineHeight, BaseLine, 8), (atlas.LineHeight, atlas.Ascent, atlas.CapHeight));

            TigFontAtlas.Letter letter = Letter(atlas, 'A');
            Assert.AreEqual(Advance * atlas.Texels, letter.Advance);
            Assert.AreEqual((1 * atlas.Texels, 9 * atlas.Texels), (letter.Left, letter.Top), "a pixel of room around the ink");
            Assert.AreEqual((6 * atlas.Texels, 10 * atlas.Texels), (letter.Width, letter.Height));
        }

        [Test]
        public void AFontWithoutABaseLine_StandsOnTheFootOfItsCapitals()
        {
            Assert.AreEqual(BaseLine, new TigFontAtlas(Blocks(hotY: 0)).Ascent);
        }

        [Test]
        public void Spaces_AreOnlyAnAdvance()
        {
            var atlas = new TigFontAtlas(Blocks());
            foreach (char ch in " \u00A0")
                Assert.AreEqual((0, 0, Advance * atlas.Texels), (Letter(atlas, ch).Width, Letter(atlas, ch).Height, Letter(atlas, ch).Advance));
        }

        [Test]
        public void Letters_DoNotTouchInThePicture()
        {
            var atlas = new TigFontAtlas(Blocks());
            var taken = new bool[atlas.Picture.Length];
            foreach (TigFontAtlas.Letter letter in atlas.Letters.Where(l => l.Width > 0))
            {
                for (int y = letter.Y - TigFontAtlas.Spread; y < letter.Y + letter.Height + TigFontAtlas.Spread; y++)
                {
                    for (int x = letter.X - TigFontAtlas.Spread; x < letter.X + letter.Width + TigFontAtlas.Spread; x++)
                    {
                        Assert.IsFalse(taken[y * atlas.Width + x], "'" + letter.Character + "' lies on another letter");
                        taken[y * atlas.Width + x] = true;
                    }
                }
            }
        }

        [Test]
        public void ATextInTheFont_IsAsWideAndTallAsInTheEngine()
        {
            var font = new UiFont(new TigFontAtlas(Blocks()), "Blocks");
            var holder = new GameObject("text", typeof(RectTransform));
            try
            {
                var text = holder.AddComponent<TextMeshProUGUI>();
                text.fontStyle = FontStyles.Bold | FontStyles.Italic;
                font.Apply(text, isShadowed: true);

                Vector2 size = text.GetPreferredValues("Ab c\nd", 1000f, 1000f);
                Assert.AreEqual(4 * Advance, size.x, 0.1f);
                Assert.AreEqual(2 * LineHeight, size.y, 0.1f);
                Assert.AreEqual(FontStyles.Italic, text.fontStyle);
                Assert.AreEqual((BaseLine / 2 - 0.5f) * 4, font.Asset.faceInfo.strikethroughOffset - font.Asset.faceInfo.strikethroughThickness / 2, 0.01f,
                    "the line strikes the row halfway down to the base line");
                Assert.AreSame(font.Shadowed, text.fontSharedMaterial);
                Assert.IsTrue(font.Asset.HasCharacter('\u2026') && font.Asset.HasCharacter('\u2019'), "the code page's punctuation");
            }
            finally
            {
                Object.DestroyImmediate(holder);
                font.Dispose();
            }
        }
    }
}
