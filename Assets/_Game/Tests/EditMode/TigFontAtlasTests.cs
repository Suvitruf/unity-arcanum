using System;
using System.Linq;
using Arcanum.Formats.Art;
using Arcanum.Runtime.UI;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore;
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

        [TestCase(27)]
        [TestCase(229)]
        public void AnOpenFont_HasTheHeightsOfTheOriginal(int fontArt)
        {
            var original = new UiFont(new TigFontAtlas(Blocks()), "Blocks");
            var open = new UiFont(OpenFonts.For(fontArt), Blocks(), "Open");
            var holder = new GameObject("text", typeof(RectTransform));
            try
            {
                Assert.AreEqual(original.Size, open.Size, 0.001f, "a letter borrowed from the project's own font is as large in both");
                var text = holder.AddComponent<TextMeshProUGUI>();
                open.Apply(text, isShadowed: true);
                Assert.AreEqual(2 * LineHeight, text.GetPreferredValues("Ab c\nd", 1000f, 1000f).y, 0.1f);

                Assert.IsFalse(text.enableAutoSizing);
                text.overflowMode = TextOverflowModes.Truncate;
                original.Apply(text, isShadowed: false);
                Assert.IsFalse(text.enableAutoSizing, "the engine cuts what does not fit");
                open.Apply(text, isShadowed: false);
                Assert.IsTrue(text.enableAutoSizing, "with wider letters it gets smaller first");
                Assert.AreEqual(open.Size, text.fontSizeMax, 0.001f);

                FaceInfo face = open.Asset.faceInfo;
                float pixels = open.Size / face.pointSize * face.scale;
                Assert.AreEqual(8f, face.capLine * pixels, 0.01f);
                Assert.AreEqual(BaseLine, face.ascentLine * pixels, 0.01f);
                Blocks().Glyph(' ', out _, out _, out int space);
                Assert.GreaterOrEqual(open.Asset.characterLookupTable[' '].glyph.metrics.horizontalAdvance * pixels, space - 0.01f, "words stand as far apart");
                foreach (char letter in "Ag3\u2026\u2019\u0416\u0449\u0451\u0142\u00FC")
                    Assert.IsTrue(open.Asset.HasCharacter(letter, searchFallbacks: false, tryAddCharacter: true), letter.ToString());
                TMP_Character three = open.Asset.characterLookupTable['3'], seven = open.Asset.characterLookupTable['7'];
                Assert.AreEqual(three.glyph.metrics.height, seven.glyph.metrics.height, 2f, "digits of one height, not old-style ones");
                Assert.GreaterOrEqual(three.glyph.metrics.horizontalBearingY, face.capLine * 0.9f);
            }
            finally
            {
                Object.DestroyImmediate(holder);
                open.Dispose();
                original.Dispose();
            }
        }
    }
}
