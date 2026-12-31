using System.Collections.Generic;
using System.Linq;
using Arcanum.Formats.Art;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The letters a translation brings for the fonts of the original (<see cref="FontLetters"/>), and which picture
    /// a <see cref="TigFont"/> shows for a character.</summary>
    public sealed class FontLettersTests
    {
        private const int FontArt = 229, LineHeight = 3;
        private const char Zhe = '\u0416', Yo = '\u0451', Ye = '\u0435', WesternYo = '\u00EB';

        // One font with one letter, 3 wide: a full pixel, half a one and an empty one in the top row.
        private static FontLetters Letters(char letter = Zhe) => new FontLetters(new byte[]
        {
            FontArt, 0, LineHeight, 1, 0,
            (byte)letter, (byte)(letter >> 8), 3, 4, 0x8F, 0x00, 0x00, 0x00, 0x00,
        });

        // Every picture is one pixel wide and as far from the next letter as its code says; its ink is as many rows as asked for.
        private static TigFont Font(CodePage page, System.Func<int, int> rows = null)
        {
            var frames = new ArtFrame[225];
            for (int i = 0; i < frames.Length; i++)
            {
                var ink = new byte[LineHeight];
                for (int y = 0; y < (rows?.Invoke(i + 31) ?? 1); y++) ink[y] = 1;
                frames[i] = new ArtFrame(1, LineHeight, i + 31, 0, 0, 0, ink);
            }
            var colours = new ArtColor[ArtPalette.ColorCount];
            colours[1] = new ArtColor(255, 255, 255);
            colours[2] = new ArtColor(130, 130, 130);
            return new TigFont(new ArtFile(0, 10, 0, frames.Length, new[] { new ArtPalette(colours) }, new[] { new ArtRotation(frames) }), page);
        }

        [Test]
        public void ALetter_IsReadWithItsInk()
        {
            FontLetters.Letter letter = Letters().Of(FontArt, LineHeight).Single();
            Assert.AreEqual((Zhe, 3, 4), (letter.Character, letter.Width, letter.Advance));
            CollectionAssert.AreEqual(new byte[] { 255, 136, 0, 0, 0, 0, 0, 0, 0 }, letter.Ink);
        }

        [Test]
        public void AnotherFont_GetsNone()
        {
            Assert.IsEmpty(Letters().Of(FontArt + 1, LineHeight));
            Assert.IsEmpty(Letters().Of(FontArt, LineHeight + 1), "a font with other lines is not the one they were made for");
        }

        [Test]
        public void TheFont_ShowsTheLetterItLacked()
        {
            TigFont font = Font(CodePage.Western);
            CollectionAssert.DoesNotContain(font.Characters.ToList(), Zhe);
            font.Add(Letters().Of(FontArt, LineHeight));

            font.Glyph(Zhe, out int width, out int height, out int advance);
            Assert.AreEqual((3, LineHeight, 4), (width, height, advance));
            CollectionAssert.AreEqual(new byte[] { 255, 130, 0 }, font.Frame(Zhe).Indices.Take(3).Select(font.Coverage), "in the nearest colours it has");

            List<char> characters = font.Characters.ToList();
            CollectionAssert.IsSubsetOf(new[] { 'A', Zhe, Yo }, characters);
            CollectionAssert.AllItemsAreUnique(characters);
        }

        [Test]
        public void ALetterTheFontHas_Stays()
        {
            TigFont font = Font(CodePage.Cyrillic);
            font.Add(Letters().Of(FontArt, LineHeight));
            font.Glyph(Zhe, out _, out _, out int advance);
            Assert.AreEqual(0xC6, advance);
        }

        [Test]
        public void ACharacter_IsShownByTheCodeItHasInTheInstall()
        {
            Font(CodePage.Western).Glyph('\u2019', out _, out _, out int western);
            Font(CodePage.Cyrillic).Glyph('\u0416', out _, out _, out int cyrillic);
            Font(CodePage.CentralEuropean).Glyph('\u0142', out _, out _, out int polish);
            Assert.AreEqual((0x92, 0xC6, 0xB3), (western, cyrillic, polish));
        }

        [Test]
        public void AFontKnowsWhatItHasNoPictureFor()
        {
            TigFont font = Font(CodePage.Western);
            Assert.IsTrue(font.Has('A') && font.Has('\u2019') && font.Has(WesternYo));
            Assert.IsFalse(font.Has(Zhe) || font.Has(Yo));
            font.Add(Letters().Of(FontArt, LineHeight));
            Assert.IsTrue(font.Has(Zhe) && font.Has(Yo));
        }

        [Test]
        public void TheRussianEWithTwoDots_IsTheWesternOne()
        {
            TigFont font = Font(CodePage.Western);
            Assert.AreSame(font.Frame(WesternYo), font.Frame(Yo));
        }

        [Test]
        public void ARussianFont_ShowsItsOwnOnlyWhenItHasTheDots()
        {
            TigFont with = Font(CodePage.Cyrillic, code => code == 0xB8 ? 3 : 2);
            with.Glyph(Yo, out _, out _, out int own);
            TigFont without = Font(CodePage.Cyrillic, code => code == 0xB8 ? 1 : 2);
            without.Glyph(Yo, out _, out _, out int plain);
            without.Glyph(Ye, out _, out _, out int e);
            Assert.AreEqual((0xB8, e), (own, plain), "what is there may be a cedilla still");
        }
    }
}
