using Arcanum.Runtime.UI;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The memory of the interface's message window — engine <c>sub_552770</c> (0x552770) and
    /// the two scroll routines (intgame.c:5426-5501).</summary>
    public sealed class HudMessageLogTests
    {
        private static HudMessage Exclamation(string text) => HudMessage.Plain(UiMessageKind.Exclamation, text);

        [Test]
        public void KindsSixToTwelveAreHintsAndTheRestAreKept()
        {
            // if (ui_message->type >= 6 && ui_message->type <= 12) — feedback … stat.
            Assert.That(HudMessageLog.IsHint(UiMessageKind.Level), Is.False);
            Assert.That(HudMessageLog.IsHint(UiMessageKind.Exclamation), Is.False);
            Assert.That(HudMessageLog.IsHint(UiMessageKind.Question), Is.False);
            Assert.That(HudMessageLog.IsHint(UiMessageKind.Feedback), Is.True);
            Assert.That(HudMessageLog.IsHint(UiMessageKind.Tech), Is.True);
            Assert.That(HudMessageLog.IsHint(UiMessageKind.Stat), Is.True);
            Assert.That(HudMessageLog.IsHint(UiMessageKind.Schematic), Is.False);
            Assert.That((int)UiMessageKind.Feedback, Is.EqualTo(6));
            Assert.That((int)UiMessageKind.Schematic, Is.EqualTo(13));
        }

        [Test]
        public void AHintWaitsThreeSecondsAfterAKeptMessage()
        {
            var log = new HudMessageLog();
            Assert.That(log.AllowsHint(0f), Is.True, "nothing was kept yet");
            log.Keep(Exclamation("You are missing required item(s)."), 10f);
            Assert.That(log.AllowsHint(10.5f), Is.False);
            Assert.That(log.AllowsHint(13f), Is.False, "the engine asks for MORE than 3000 ms");
            Assert.That(log.AllowsHint(13.01f), Is.True);
        }

        [Test]
        public void AnExclamationEqualToTheNewestEntryIsNotStoredTwice()
        {
            var log = new HudMessageLog();
            HudMessage first = log.Keep(Exclamation("Locked."), 0f);
            HudMessage again = log.Keep(Exclamation("LOCKED."), 1f); // SDL_strcasecmp
            Assert.That(again, Is.SameAs(first));
            Assert.That(log.Count, Is.EqualTo(1));
            log.Keep(Exclamation("Jammed."), 2f);
            log.Keep(Exclamation("Locked."), 3f);
            Assert.That(log.Count, Is.EqualTo(3), "only the NEWEST entry is compared");
        }

        [Test]
        public void OtherKeptKindsAreStoredEvenWhenTheyRepeat()
        {
            var log = new HudMessageLog();
            log.Keep(HudMessage.Titled(UiMessageKind.Schematic, "Bullets", "You already know this schematic."), 0f);
            log.Keep(HudMessage.Titled(UiMessageKind.Schematic, "Bullets", "You already know this schematic."), 1f);
            Assert.That(log.Count, Is.EqualTo(2));
        }

        [Test]
        public void TheWindowStepsBackToTheOldestAndForwardToTheNewest()
        {
            var log = new HudMessageLog();
            for (int i = 0; i < 3; i++) log.Keep(Exclamation("m" + i), i);
            Assert.That(log.Current.Text, Is.EqualTo("m2"));
            Assert.That(log.ScrollUp().Text, Is.EqualTo("m1"));
            Assert.That(log.ScrollUp().Text, Is.EqualTo("m0"));
            Assert.That(log.ScrollUp().Text, Is.EqualTo("m0"), "no further than the oldest");
            Assert.That(log.ScrollDown().Text, Is.EqualTo("m1"));
            Assert.That(log.ScrollDown().Text, Is.EqualTo("m2"));
            Assert.That(log.ScrollDown().Text, Is.EqualTo("m2"), "no further than the newest");
        }

        [Test]
        public void TenAreKeptAndTheEleventhDropsTheOldest()
        {
            var log = new HudMessageLog();
            for (int i = 0; i < 12; i++) log.Keep(Exclamation("m" + i), i);
            Assert.That(log.Count, Is.EqualTo(HudMessageLog.Capacity));
            Assert.That(log.Current.Text, Is.EqualTo("m11"));
            HudMessage oldest = null;
            for (int i = 0; i < 20; i++) oldest = log.ScrollUp();
            Assert.That(oldest.Text, Is.EqualTo("m2"), "m0 and m1 were written over");
        }

        [Test]
        public void ANewMessageBringsTheWindowBackFromTheHistory()
        {
            var log = new HudMessageLog();
            log.Keep(Exclamation("a"), 0f);
            log.Keep(Exclamation("b"), 1f);
            log.ScrollUp();
            Assert.That(log.Keep(Exclamation("c"), 2f).Text, Is.EqualTo("c"));
            Assert.That(log.Current.Text, Is.EqualTo("c"));
        }

        [Test]
        public void AKeptTextIsCutToAHundredAndNinetyNineCharacters()
        {
            var log = new HudMessageLog();
            HudMessage kept = log.Keep(Exclamation(new string('x', 250)), 0f);
            Assert.That(kept.Text.Length, Is.EqualTo(HudMessageLog.MaxTextLength));
            Assert.That(kept.Body.Length, Is.EqualTo(HudMessageLog.MaxTextLength));
        }

        [Test]
        public void APlainMessageWithALineBreakHasAHeaderAndOneWithoutTakesTheWholeWindow()
        {
            HudMessage split = HudMessage.Plain(UiMessageKind.Feedback, "Action\nTravel to this place");
            Assert.That(split.Header, Is.EqualTo("Action"));
            Assert.That(split.Body, Is.EqualTo("Travel to this place"));
            Assert.That(split.BodyPlace, Is.EqualTo(HudMessageBody.UnderHeader));

            HudMessage whole = HudMessage.Plain(UiMessageKind.Exclamation, "You lack the expertise to combine these items.");
            Assert.That(whole.Header, Is.Null);
            Assert.That(whole.BodyPlace, Is.EqualTo(HudMessageBody.Whole));
        }

        [Test]
        public void OnlyTheRowThatIsTheEnginesStringIsCut()
        {
            // A blessing's str is its header; the description is looked up as the window draws it
            // (bless.c:173-181) and is never cut.
            var log = new HudMessageLog();
            string description = new string('d', 250);
            HudMessage blessing = HudMessage.Titled(UiMessageKind.Bless, "You have received a Blessing!", description);
            blessing.Text = blessing.Header;
            Assert.That(log.Keep(blessing, 0f).Body, Is.EqualTo(description));

            // A schematic's str is the line under the name.
            HudMessage receipt = HudMessage.Titled(UiMessageKind.Schematic, "Bullets", new string('x', 250));
            HudMessage kept = log.Keep(receipt, 1f);
            Assert.That(kept.Body.Length, Is.EqualTo(HudMessageLog.MaxTextLength));
            Assert.That(kept.Header, Is.EqualTo("Bullets"));
        }

        [Test]
        public void EachKindHasTheEnginesPicture()
        {
            // intgame_message_icons (0x5C708C); the kinds from Skill on use the feedback picture.
            Assert.That(HudMessage.IconOf(UiMessageKind.Level), Is.EqualTo(438));
            Assert.That(HudMessage.IconOf(UiMessageKind.Poison), Is.EqualTo(439));
            Assert.That(HudMessage.IconOf(UiMessageKind.Curse), Is.EqualTo(440));
            Assert.That(HudMessage.IconOf(UiMessageKind.Bless), Is.EqualTo(441));
            Assert.That(HudMessage.IconOf(UiMessageKind.Exclamation), Is.EqualTo(442));
            Assert.That(HudMessage.IconOf(UiMessageKind.Question), Is.EqualTo(443));
            Assert.That(HudMessage.IconOf(UiMessageKind.Feedback), Is.EqualTo(444));
            Assert.That(HudMessage.IconOf(UiMessageKind.Tech), Is.EqualTo(444));
            Assert.That(HudMessage.IconOf(UiMessageKind.Schematic), Is.EqualTo(444));
        }

        [Test]
        public void ClearingForgetsEverything()
        {
            var log = new HudMessageLog();
            log.Keep(Exclamation("a"), 5f);
            log.Clear();
            Assert.That(log.Count, Is.Zero);
            Assert.That(log.Current, Is.Null);
            Assert.That(log.AllowsHint(5.1f), Is.True);
        }
    }
}
