using System.Collections.Generic;
using System.Text;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the engine's bitmap-font layout (tig/font.c) and the newspaper page built on it
    /// (written_ui.c), with a font whose every glyph is 10 wide and 12 tall.</summary>
    public class TigFontLayoutTests
    {
        private sealed class FixedFont : ITigFontMetrics
        {
            public void Glyph(char ch, out int width, out int height, out int advance)
            {
                width = 10;
                height = 12;
                advance = ch == '\t' ? 30 : 10;
            }
        }

        private static readonly FixedFont Font = new FixedFont();

        private static int Break(string s, int max, out int width) => TigFontLayout.LineBreak(Font, s, 0, s.Length, max, out width);

        [Test]
        public void LineBreaksAtTheLastSpaceThatFits()
        {
            Assert.AreEqual(7, Break("aaa bbb ccc", 70, out int width));
            Assert.AreEqual(70, width, "the space the line breaks at is not part of its width");
        }

        [Test]
        public void LineMayFillTheWidthExactly()
        {
            Assert.AreEqual(7, Break("aaaaaaa", 70, out int width));
            Assert.AreEqual(70, width);
        }

        [Test]
        public void WordWiderThanTheLineCannotBeBroken()
        {
            Assert.AreEqual(-1, Break("aaaaaaaaa", 70, out _));
            Assert.AreEqual(0, TigFontLayout.MeasureHeight(Font, "aaaaaaaaa", 0, 9, 70));
        }

        [Test]
        public void HyphenStaysOnItsLine()
        {
            Assert.AreEqual(4, Break("aaaa-bbbbbb", 70, out int width));
            Assert.AreEqual(50, width);
        }

        [Test]
        public void LineFeedEndsTheLine()
        {
            Assert.AreEqual(2, Break("aa\nbb", 70, out int width));
            Assert.AreEqual(20, width);
        }

        [Test]
        public void HeightCountsLinesAndATrailingLineFeedAddsOne()
        {
            Assert.AreEqual(24, TigFontLayout.MeasureHeight(Font, "aaa bbb ccc", 0, 11, 70));
            Assert.AreEqual(24, TigFontLayout.MeasureHeight(Font, "aaa\n", 0, 4, 70));
            Assert.AreEqual(12, TigFontLayout.MeasureHeight(Font, "", 0, 0, 70), "an empty text is one line");
        }

        [Test]
        public void LineWidthUsesThePictureOfTheLastCharacter()
        {
            TigFontLayout.MeasureLine(Font, "a\tb", out int width, out int height);
            Assert.AreEqual(10 + 30 + 10, width);
            Assert.AreEqual(12, height);
        }

        private static string Written(string s, int x, int y, int w, int h, bool centered)
        {
            var sb = new StringBuilder();
            TigFontLayout.Write(Font, s, 0, s.Length, x, y, w, h, centered, (ch, gx, gy) => sb.Append($"{ch}@{gx},{gy} "));
            return sb.ToString().TrimEnd();
        }

        [Test]
        public void WriteCentresEachLineAndSkipsTheTabPicture()
        {
            // "aa" (20 px) is centred in 39: 9 px in; the space it breaks at is written after it.
            Assert.AreEqual("a@9,0 a@19,0  @29,0 b@14,12", Written("aa b", 0, 0, 39, 24, true));
            Assert.AreEqual("a@30,5", Written("\ta", 0, 5, 100, 12, false));
        }

        [Test]
        public void WriteStopsWhenTheNextLineDoesNotFit()
        {
            Assert.AreEqual("a@0,0  @10,0", Written("a b c", 0, 0, 15, 23, false));
            Assert.AreEqual("", Written("a", 0, 0, 100, 11, false), "the rectangle is lower than a line");
        }

        [Test]
        public void ParagraphThatFitsReportsItsHeight()
        {
            int glyphs = 0;
            Assert.IsTrue(TigFontLayout.Paragraph(Font, "aaa bbb ccc", 0, 11, 0, 0, 70, 24, false, (c, x, y) => glyphs++, out int offset));
            Assert.AreEqual(24, offset);
            Assert.AreEqual(11, glyphs);
        }

        [Test]
        public void ParagraphThatDoesNotFitIsCutBeforeASpaceAndTheRestStartsWithIt()
        {
            const string text = "aaa bbb ccc ddd";
            int glyphs = 0;
            Assert.IsFalse(TigFontLayout.Paragraph(Font, text, 0, text.Length, 0, 0, 70, 12, false, (c, x, y) => glyphs++, out int offset));
            Assert.AreEqual(7, offset, "'aaa bbb' is the longest beginning that fits one line");
            Assert.AreEqual(7, glyphs);
            Assert.AreEqual(' ', text[offset]);
            // The continuation keeps its leading space: " ccc" is the next rectangle's first line.
            Assert.AreEqual(4, TigFontLayout.LineBreak(Font, text, offset, text.Length, 70, out int width));
            Assert.AreEqual(40, width);
        }

        [Test]
        public void ParagraphWithNoRoomTakesNothing()
        {
            Assert.IsFalse(TigFontLayout.Paragraph(Font, "aaa bbb", 0, 7, 0, 0, 70, 5, false, null, out int offset));
            Assert.AreEqual(0, offset);
        }

        // ── the newspaper page ─────────────────────────────────────────────────────────────────────────

        private static List<string> Page(string mesText, int start, bool vendigroth = false)
        {
            var glyphs = new List<string>();
            NewspaperLayout.Draw(MesReader.Read(mesText), start, vendigroth, _ => Font,
                (font, ch, x, y) => glyphs.Add($"{font}:{ch}@{x},{y}"));
            return glyphs;
        }

        private const string Masthead = "{0}{E}\n{1}{TT}\n{2}{P}\n{3}{M}\n{4}{VV}\n{5}{W}\n";

        [Test]
        public void MastheadIsPlacedByMeasuredWidth()
        {
            List<string> page = Page(Masthead, 1000);
            CollectionAssert.AreEqual(new[]
            {
                "485:E@211,44", "484:T@443,41", "484:T@453,41", "485:E@684,44",
                "482:P@194,76", "482:M@444,76", "482:P@702,76",
            }, page);
            Assert.AreEqual("815:V@443,41", Page(Masthead, 1000, vendigroth: true)[1]);
        }

        [Test]
        public void HeadlineUsesItsOwnFontAndAlignment()
        {
            List<string> page = Page("{1000}{490c AB}\n", 1000);
            // Rectangle {186,97,255,90}: a 20 px line centred in 255 starts at 186 + 117.
            CollectionAssert.AreEqual(new[] { "490:A@303,97", "490:B@313,97" }, page);
        }

        [Test]
        public void PaperWithoutAnArticleGetsNoFillers()
        {
            Assert.AreEqual(1, Page("{10}{483l filler}\n{1000}{490l H}\n", 1000).Count);
        }

        [Test]
        public void ArticleParagraphsStackWithoutSpacingAndFillersFollow()
        {
            // 12 px lines in the first column {188,196,120,175}.
            List<string> page = Page("{10}{492c F}\n{1000}{490l H}\n{1001}{483l A}\n{1002}{483l B}\n", 1000);
            Assert.AreEqual("483:A@188,196", page[1]);
            Assert.AreEqual("483:B@188,208", page[2]);
            Assert.AreEqual("492:F@243,220", page[3], "the first filler comes right under the article, centred");
            Assert.AreEqual("492:F@243,232", page[4], "with one filler in the file it repeats");
            // 175 px hold 14 lines: two article lines and 12 fillers, then the second column begins.
            Assert.AreEqual("492:F@243,352", page[14]);
            Assert.AreEqual("492:F@383,196", page[15]);
            // The page ends when the fourth column {592,103,120,270} is full: 22 lines.
            Assert.AreEqual("492:F@647,355", page[page.Count - 1]);
            Assert.AreEqual(1 + 14 + 14 + 22 + 22, page.Count);
        }

        [Test]
        public void ParagraphTooTallForTheColumnContinuesInTheNext()
        {
            var body = new StringBuilder("483l ");
            for (int i = 0; i < 16; i++) body.Append(i == 0 ? "" : " ").Append("aaaaaaaaaaaa"); // 16 full lines
            List<string> page = Page("{1000}{490l H}\n{1001}{" + body + "}\n", 1000);
            // 14 lines of 12 glyphs fit the first column, plus the 13 spaces they break at.
            Assert.AreEqual("483:a@188,196", page[1]);
            Assert.AreEqual("483: @328,196", page[1 + 14 * 12 + 13], "the rest starts with the space it was cut at");
        }
    }
}
