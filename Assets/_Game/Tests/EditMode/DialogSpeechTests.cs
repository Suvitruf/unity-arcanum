using System.Collections.Generic;
using Arcanum.Formats.Dialog;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Which recording goes with what an NPC says (dialog.c <c>sub_4189C0</c>, dialog_ui.c
    /// <c>dialog_ui_speech_start</c>): <see cref="SpeechId"/> and <see cref="DialogConversation.Speech"/>.</summary>
    public class DialogSpeechTests
    {
        private static DialogScript Script(int number, string text)
        {
            DialogScript script = DlgReader.Read(DialogFormatTests.Latin1(text));
            script.Number = number;
            return script;
        }

        private static DialogLine Npc(string test) => new DialogLine(1, "Hello.", "", 0, test, 0, "");

        [Test]
        public void NpcLine_NamesItsRecordingInTheTestField()
        {
            Assert.AreEqual(new SpeechId(1105, 41), SpeechId.Of(1105, Npc("41")));
            Assert.AreEqual(new SpeechId(1105, 7), SpeechId.Of(1105, Npc(" 7 ")));
            // atoi: a field that is not a number asks for recording 0, which no script has.
            Assert.AreEqual(new SpeechId(1730, 0), SpeechId.Of(1730, Npc("re -80")));
            Assert.IsFalse(SpeechId.Of(1730, Npc("re -80")).IsNone);
        }

        [TestCase("")]
        [TestCase("  ")]
        [TestCase(null)]
        public void NpcLineWithABlankTestField_HasNoRecording(string test)
            => Assert.IsTrue(SpeechId.Of(1105, Npc(test)).IsNone);

        [Test]
        public void LineOfAPlayerOrOfADialogWithoutANumber_HasNoRecording()
        {
            Assert.IsTrue(SpeechId.Of(1105, new DialogLine(2, "Yes.", "", 1, "41", 0, "")).IsNone);
            Assert.IsTrue(SpeechId.Of(0, Npc("41")).IsNone);
        }

        [Test]
        public void File_IsTheOneForTheListener()
        {
            var speech = new SpeechId(47, 9);
            Assert.AreEqual("sound/speech/00047/v9_m.mp3", speech.PathFor(true));
            Assert.AreEqual("sound/speech/00047/v9_f.mp3", speech.PathFor(false));
        }

        [Test]
        public void File_ForAWoman_FallsBackToTheOneForAMan_AndNotTheOtherWayRound()
        {
            var files = new HashSet<string> { "sound/speech/01047/v1_m.mp3", "sound/speech/01047/v1_f.mp3", "sound/speech/01047/v2_m.mp3", "sound/speech/01047/v3_f.mp3" };
            Assert.AreEqual("sound/speech/01047/v1_f.mp3", new SpeechId(1047, 1).FindFile(false, files.Contains));
            Assert.AreEqual("sound/speech/01047/v2_m.mp3", new SpeechId(1047, 2).FindFile(false, files.Contains));
            Assert.AreEqual("sound/speech/01047/v2_m.mp3", new SpeechId(1047, 2).FindFile(true, files.Contains));
            Assert.IsNull(new SpeechId(1047, 3).FindFile(true, files.Contains));
            Assert.IsNull(new SpeechId(1047, 4).FindFile(false, files.Contains));
            Assert.IsNull(default(SpeechId).FindFile(true, _ => true));
        }

        [Test]
        public void Conversation_GivesTheRecordingOfEachLine()
        {
            var convo = new DialogConversation(Script(1105,
                "{1}{Welcome.}{}{}{12}{0}{}\n{2}{Go on.}{}{1}{}{10}{}\n{10}{Unrecorded.}{}{}{}{0}{}\n{11}{And?}{}{1}{}{20}{}\n{20}{The end.}{}{}{13}{0}{}\n"),
                1, 20, new DialogFormatTests.Ctx());
            Assert.AreEqual(new SpeechId(1105, 12), convo.Speech);
            convo.Pick(convo.Options()[0]);
            Assert.AreEqual("Unrecorded.", convo.NpcText);
            Assert.IsTrue(convo.Speech.IsNone);
            convo.Pick(convo.Options()[0]);
            Assert.AreEqual(new SpeechId(1105, 13), convo.Speech);
        }

        [Test]
        public void PartingLine_HasItsRecording()
        {
            var convo = new DialogConversation(Script(1105,
                "{1}{Welcome.}{}{}{12}{0}{}\n{2}{Bah.}{}{1}{}{0}{fl 30}\n{30}{Out!}{}{}{14}{0}{}\n"), 1, 20, new DialogFormatTests.Ctx());
            Assert.IsFalse(convo.Pick(convo.Options()[0]));
            Assert.IsTrue(convo.FinalSay);
            Assert.AreEqual("Out!", convo.NpcText);
            Assert.AreEqual(new SpeechId(1105, 14), convo.Speech);
        }

        [Test]
        public void LineOfAScript_HasItsRecording_AndAMissingOneNone()
        {
            DialogScript script = Script(1696, "{5}{Halt!}{}{}{3}{0}{}\n");
            Assert.AreEqual(new SpeechId(1696, 3), DialogConversation.SayLine(script, 5, null).Speech);
            Assert.IsTrue(DialogConversation.SayLine(script, 77, null).Speech.IsNone);
        }

        [Test]
        public void ListenerOfTheConversation_IsThePlayer()
        {
            DialogScript script = Script(1105, "{1}{Welcome.}{}{}{12}{0}{}\n");
            Assert.IsTrue(new DialogConversation(script, 1, 20, new DialogFormatTests.Ctx { Male = true }).PcIsMale);
            Assert.IsFalse(new DialogConversation(script, 1, 20, new DialogFormatTests.Ctx { Male = false }).PcIsMale);
        }
    }
}
