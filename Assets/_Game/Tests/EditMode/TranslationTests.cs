using System.Collections.Generic;
using System.Linq;
using System.Text;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The words of a translation in place of the original's (<see cref="Translation"/>, <see cref="TextLanguage"/>).</summary>
    public sealed class TranslationTests
    {
        /// <summary>The sums of these original lines, in the form of <c>originals.bytes</c>.</summary>
        internal static byte[] Originals(params (string File, (int Number, string Text)[] Lines)[] files)
        {
            var all = new List<byte>();
            foreach ((string file, (int Number, string Text)[] lines) in files)
            {
                var part = new List<byte>();
                Write(part, lines.Length);
                int before = 0;
                foreach ((int number, string text) in lines)
                {
                    Write(part, number - before);
                    before = number;
                    ushort sum = Translation.Sum(text).Value;
                    part.Add((byte)sum);
                    part.Add((byte)(sum >> 8));
                }
                Write(all, file.Length);
                all.AddRange(Encoding.ASCII.GetBytes(file));
                Write(all, part.Count);
                all.AddRange(part);
            }
            return all.ToArray();
        }

        private static void Write(List<byte> bytes, int value)
        {
            for (; value >= 0x80; value >>= 7) bytes.Add((byte)(value & 0x7F | 0x80));
            bytes.Add((byte)value);
        }

        internal static TextLanguage Language(byte[] originals, params (string Name, string Text)[] files)
            => new TextLanguage(new Translation(originals, name => files.FirstOrDefault(f => f.Name == name).Text));

        [Test]
        public void TheSum_IsHalfOfTheUsualCrc() => Assert.AreEqual(0x3926, Translation.Sum("123456789")); // CRC-32 = CBF43926

        [Test]
        public void ALine_IsReplacedOnlyWhileItReadsAsInTheOriginal()
        {
            TextLanguage language = Language(Originals(("mes/item", new[] { (1, "Sword"), (2, "Bow"), (300, "Axe") })),
                ("mes/item", "{1}{Mech}{2}{Luk}{300}{Topor}{4}{Nobody asks}"));
            MesFile file = language.Apply("mes/item.mes", MesReader.Read("{1}{Sword}{2}{Long Bow}{3}{It\u2019s new}{300}{Axe}"));
            CollectionAssert.AreEqual(new[] { "Mech", "Long Bow", "It\u2019s new", "Topor" }, file.Entries.Select(e => e.Value));
        }

        [Test]
        public void AFileWithoutATranslation_StaysAsItIs()
        {
            TextLanguage language = Language(Originals(("mes/item", new[] { (1, "Sword") })));
            Assert.AreEqual("Sword", language.Apply("mes/item.mes", MesReader.Read("{1}{Sword}")).Get(1));
            Assert.AreEqual("Don\u2019t", language.Apply("mes/other.mes", MesReader.Read("{1}{Don\u2019t}")).Get(1));
        }

        /// <summary>The sums are those of bytes, and the texts come here in letters.</summary>
        [Test]
        public void ALineWithTheMarksOfTheWest_IsKnownByItsBytes()
        {
            Assert.AreEqual(0x5556, Translation.Sum("Don\u2019t")); // of the bytes 44 6F 6E 92 74
            TextLanguage language = Language(Originals(("mes/item", new[] { (1, "Don\u2019t") })), ("mes/item", "{1}{Ne nado}"));
            Assert.AreEqual("Ne nado", language.Apply("mes/item.mes", MesReader.Read(CodePage.Western.Decode("{1}{Don\u0092t}"))).Get(1));
        }

        /// <summary>A mod with texts of its own lies over the game, and the translation is one of the game.</summary>
        [Test]
        public void ALineInOtherLetters_IsNeverTheOriginal()
        {
            Assert.IsNull(Translation.Sum("\u041C\u0435\u0447"));
            TextLanguage language = Language(Originals(("mes/item", new[] { (1, "Sword"), (2, "Bow") })), ("mes/item", "{1}{Mech}{2}{Luk}"));
            MesFile file = language.Apply("mes/item.mes", MesReader.Read(CodePage.Cyrillic.Decode("{1}{\u00CC\u00E5\u00F7}{2}{Bow}")));
            CollectionAssert.AreEqual(new[] { "\u041C\u0435\u0447", "Luk" }, file.Entries.Select(e => e.Value));
        }

        // {number}{text}{for a woman, or the sex of an answer}{iq}{test}{target}{effect}
        private const string Talk = "{1}{Hello.}{}{}{}{0}{}{2}{Sir.}{Madam.}{}{}{0}{}{3}{I am ready.}{}{5}{gf 1}{7}{qu 1}"
                                    + "{4}{Ma'am says.}{0}{1}{}{1}{}{5}{E:}{}{1}{}{0}{}{6}{Welcome, sir.}{Welcome, madam.}{}{}{0}{}";

        private static DialogScript Translated()
        {
            DialogScript script = DlgReader.Read(Encoding.ASCII.GetBytes(Talk));
            TextLanguage language = Language(
                Originals(("dlg/00007", new[] { (1, "Hello."), (2, "Sir."), (3, "I am ready."), (4, "Ma'am says."), (5, "E:"), (6, "Welcome, sir.") })),
                ("dlg/00007", "{1}{Privet.}{}{2}{Ser.}{Madam!}{3}{Ya gotov.}{Ya gotova.}{4}{Govorit.}{}{5}{Poka.}{}{6}{Dobro pozhalovat.}{}"));
            language.Apply(7, script);
            return script;
        }

        [Test]
        public void ADialog_GetsItsWordsAndKeepsItsRules()
        {
            DialogScript script = Translated();
            Assert.IsTrue(script.TryGet(3, out DialogLine answer));
            Assert.AreEqual("Ya gotov.", answer.OwnWords(true));
            Assert.AreEqual("Ya gotova.", answer.OwnWords(false));
            Assert.AreEqual((5, "gf 1", 7, "qu 1", -1), (answer.Iq, answer.Test, answer.Target, answer.Effect, answer.OptionGender));

            Assert.IsTrue(script.TryGet(4, out DialogLine womans));
            Assert.AreEqual(0, womans.OptionGender, "the sex an answer is meant for is a rule");
            Assert.AreEqual("Govorit.", womans.OwnWords(false), "one text serves both");
        }

        [Test]
        public void WhatAnNpcSays_HasTheWordsForAWoman()
        {
            DialogScript script = Translated();
            Assert.IsTrue(script.TryGet(1, out DialogLine both));
            Assert.AreEqual("Privet.", both.NpcSpeech(false));
            Assert.IsTrue(script.TryGet(2, out DialogLine two));
            Assert.AreEqual(("Ser.", "Madam!"), (two.NpcSpeech(true), two.NpcSpeech(false)));
            Assert.IsTrue(script.TryGet(6, out DialogLine one));
            Assert.AreEqual("Dobro pozhalovat.", one.NpcSpeech(false), "never the English words of the other sex");
        }

        [Test]
        public void ATokenOfTheEngine_IsNeverReplaced()
        {
            Assert.IsTrue(Translated().TryGet(5, out DialogLine token));
            Assert.AreEqual('e', token.TokenCode);
        }

        [Test]
        public void AnAnswer_IsSaidByThePlayersSex()
        {
            DialogScript script = DlgReader.Read(Encoding.ASCII.GetBytes("{1}{Hello.}{}{}{}{0}{}{3}{I am ready.}{}{5}{}{0}{}"));
            Language(Originals(("dlg/00007", new[] { (3, "I am ready.") })), ("dlg/00007", "{3}{Ya gotov.}{Ya gotova.}")).Apply(7, script);
            var conversation = new DialogConversation(script, ctx: new DialogFormatTests.Ctx { Male = false, Intelligence = 20 });
            Assert.AreEqual("Ya gotova.", conversation.OptionText(conversation.Options().Single()));
        }

        [Test]
        public void OurOwnTexts_AreAskedForInEnglish()
        {
            TextLanguage language = Language(Originals(), ("own", "{Level %1 of %2}{%2: uroven %1}{Back}{Nazad}"));
            Assert.AreEqual("Nazad", language.Own("Back"));
            Assert.AreEqual("Forward", language.Own("Forward"));
            Assert.AreEqual("50: uroven 7", language.Own("Level %1 of %2", 7, 50));
            Assert.AreEqual("Level 7 of 50", new TextLanguage().Own("Level %1 of %2", 7, 50));
        }
    }
}
