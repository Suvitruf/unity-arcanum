using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the written-item text mini-format (<c>written_ui.c</c>): the font/justify prefix,
    /// the 10-entry run cap, the note/telegram assembly and the newspaper filler-key rule.</summary>
    public class WrittenTextTests
    {
        [Test]
        public void ParsePrefix_SplitsFontJustifyAndSkipsOneSeparator()
        {
            // gamebook style: "497l \tMay…" — digits, 'l' = left, ONE space skipped, tab kept.
            string body = WrittenText.ParsePrefix("497l \tMay 11, 1823", out int font, out bool centered);
            Assert.That(font, Is.EqualTo(497));
            Assert.That(centered, Is.False);
            Assert.That(body, Is.EqualTo("\tMay 11, 1823"));

            // gameplaque style: "28c\r\n…" — the single skipped char here is the end of the line.
            body = WrittenText.ParsePrefix(MesReader.Read("{1000}{28c\r\nOffer to him}").Get(1000), out font, out centered);
            Assert.That(font, Is.EqualTo(28));
            Assert.That(centered, Is.True);
            Assert.That(body, Is.EqualTo("Offer to him"));

            // gamebook 1380: nothing between the prefix and the title.
            body = WrittenText.ParsePrefix("37cThe Journal", out font, out centered);
            Assert.That(font, Is.EqualTo(37));
            Assert.That(centered, Is.True);
            Assert.That(body, Is.EqualTo("The Journal"));
            Assert.That(WrittenText.ParsePrefix("37c", out font, out centered), Is.Empty);

            // No leading digits = raw text (notes/telegrams) — untouched.
            body = WrittenText.ParsePrefix("My dearest Raven,", out font, out centered);
            Assert.That(font, Is.EqualTo(0));
            Assert.That(body, Is.EqualTo("My dearest Raven,"));
        }

        [Test]
        public void Gather_StopsAtFirstMissAndCapsAtTen()
        {
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < 15; k++) if (k != 12) sb.Append($"{{{1000 + k}}}{{line{k}}}\n");
            MesFile mes = MesReader.Read(sb.ToString());
            Assert.That(WrittenText.Gather(mes, 1000).Count, Is.EqualTo(10)); // the hard TEN cap
            Assert.That(WrittenText.Gather(mes, 1010).Count, Is.EqualTo(2));  // stops at missing 1012
        }

        [Test]
        public void AssemblesNotesAndTelegrams()
        {
            MesFile mes = MesReader.Read("{1012}{ STOP }{2000}{ARRIVING TUESDAY}{2001}{BRING GOLD}");
            Assert.That(WrittenText.AssembleTelegram(mes, 2000), Is.EqualTo("ARRIVING TUESDAY STOP BRING GOLD"));
            Assert.That(WrittenText.AssembleNote(mes, 2000), Is.EqualTo("ARRIVING TUESDAY\nBRING GOLD"));
        }

        [Test]
        public void NewspaperHelpers()
        {
            // Filler key = start/10 + 10, wrapping to 10 past the last filler (written_ui.c:846).
            Assert.That(WrittenText.FirstFillerKey(1000, 16), Is.EqualTo(10)); // 110 ≥ 26 → wrap
            Assert.That(WrittenText.FirstFillerKey(50, 16), Is.EqualTo(15));   // 15 < 26 → keep

            MesFile mes = MesReader.Read("{1000}{490c BIG\r\nNEWS!}");
            Assert.That(WrittenText.Headline(mes, 1000), Is.EqualTo("BIG NEWS!"));
        }
    }
}
