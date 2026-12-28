using System.Collections.Generic;
using System.IO;
using Arcanum.Formats.Database;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Text;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>
    /// Pins the <c>.dlg</c> parsing + conversation logic: the engine's IQ-decides-role rule (blank/0 = NPC
    /// line, non-zero = player option), gender variants/gates, IQ gates, <c>@name@</c> expansion, and the
    /// regression where a gender-gated option (text2 = a number) was mis-read as NPC speech and truncated the
    /// option list. Pure-format tests over a synthetic dialog; see the DialogLine / DialogScript docs.
    /// </summary>
    public sealed class DialogFormatTests
    {
        // {num}{text1}{text2}{iq}{test}{goto}{effect}. Line 1 = NPC greeting (gender variants); 2–4 = options
        // (any / female-only / IQ≥15); 5 = NPC reply (no female variant → falls back to text1); 6 = end option.
        private const string Dlg =
            "{1}{Hello, sir.}{Hello, madam.}{}{}{0}{}\n" +
            "{2}{Tell me about @npcname@.}{}{1}{}{5}{}\n" +
            "{3}{A woman's question.}{0}{1}{}{5}{}\n" + // gender 0 = female-only (STAT_GENDER: female=0, male=1)
            "{4}{A clever question.}{}{15}{}{5}{}\n" +
            "{5}{I am @pcname@'s merchant.}{}{}{}{0}{}\n" +
            "{6}{Goodbye.}{}{1}{}{0}{}\n";

        private static DialogScript Parse() => DlgReader.Read(Latin1(Dlg));

        [Test]
        public void NewNodesUseCurrentIntelligenceAndGender()
        {
            var ctx = new Ctx { Male = true };
            DialogScript script = DlgReader.Read(Latin1("{1}{Hi}{}{}{}{0}{}{2}{Next}{}{5}{}{3}{}"
                + "{3}{Sir}{Madam}{}{}{0}{}{4}{Smart}{}{5}{}{0}{}{5}{Dull}{0}{-4}{}{0}{}"));
            var conversation = new DialogConversation(script, ctx: ctx);
            ctx.Intelligence = 3;
            ctx.Male = false;
            conversation.Pick(conversation.Options()[0]);
            Assert.AreEqual("Madam", conversation.NpcText);
            Assert.AreEqual(5, conversation.Options()[0].Num);
        }

        [Test]
        public void WindowsPunctuationOnlyChangesAtDisplayTime()
        {
            var script = DlgReader.Read(Latin1("{1}{Don\u0092t\u0085}{}{}{}{0}{}{2}{\u0093Yes\u0094}{}{1}{}{0}{}"));
            var conversation = new DialogConversation(script);
            Assert.AreEqual("Don\u2019t\u2026", conversation.NpcText);
            Assert.AreEqual("\u201cYes\u201d", conversation.OptionText(conversation.Options()[0]));
            Assert.AreEqual("\u0093Yes\u0094", conversation.Options()[0].Text);
        }

        [Test]
        public void DialogCacheEvictsLeastRecentAndResetsOnMount()
        {
            string root = Path.Combine(Path.GetTempPath(), System.Guid.NewGuid().ToString("N"));
            try
            {
                string folder = Directory.CreateDirectory(Path.Combine(root, "dlg")).FullName;
                for (int i = 1; i <= 12; ++i)
                    File.WriteAllBytes(Path.Combine(folder, $"{i:D5}sample.dlg"), Latin1(i == 12 ? "// empty" : Dlg));
                using var vfs = new DatVirtualFileSystem();
                vfs.MountDirectory(root);
                var first = DialogLocator.Load(vfs, 1);
                var second = DialogLocator.Load(vfs, 2);
                for (int i = 3; i <= 10; ++i) Assert.NotNull(DialogLocator.Load(vfs, i));
                Assert.AreSame(first, DialogLocator.Load(vfs, 1));
                Assert.NotNull(DialogLocator.Load(vfs, 11));
                Assert.AreSame(first, DialogLocator.Load(vfs, 1));
                Assert.AreNotSame(second, DialogLocator.Load(vfs, 2));
                Assert.IsNull(DialogLocator.Load(vfs, 12));
                vfs.MountDirectory(root);
                Assert.AreNotSame(first, DialogLocator.Load(vfs, 1));
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void IqDecidesNpcVsOption()
        {
            DialogScript s = Parse();
            Assert.That(s.TryGet(1, out DialogLine npc) && npc.IsNpcSpeech, Is.True, "iq blank → NPC line");
            Assert.That(s.TryGet(2, out DialogLine opt) && !opt.IsNpcSpeech, Is.True, "iq non-zero → player option");
        }

        [Test]
        public void GenderGatedOptionDoesNotTruncateList() // the bug: a numeric text2 was read as NPC speech → break
        {
            var male = new Ctx { Male = true };
            List<DialogLine> options = new DialogConversation(Parse(), 1, 20, male).Options();
            CollectionAssert.Contains(Texts(options), "A clever question.",
                "the IQ≥15 option after the female-gated one must still appear");
            CollectionAssert.DoesNotContain(Texts(options), "A woman's question.", "female-only option hidden for a male PC");
        }

        [Test]
        public void OptionsRespectGenderAndIqGates()
        {
            // Female, smart: any + female-only + IQ option all show.
            var femaleSmart = new DialogConversation(Parse(), 1, 20, new Ctx { Male = false }).Options();
            CollectionAssert.AreEquivalent(
                new[] { "Tell me about Merchant.", "A woman's question.", "A clever question." }, Texts(femaleSmart));

            // Male, dull: female-only gated out by gender, clever gated out by IQ.
            var maleDull = new DialogConversation(Parse(), 1, 10, new Ctx { Male = true }).Options();
            CollectionAssert.AreEquivalent(new[] { "Tell me about Merchant." }, Texts(maleDull));
        }

        [Test]
        public void NpcTextPicksGenderVariantWithFallback()
        {
            Assert.That(new DialogConversation(Parse(), 1, 20, new Ctx { Male = true }).NpcText, Is.EqualTo("Hello, sir."));
            Assert.That(new DialogConversation(Parse(), 1, 20, new Ctx { Male = false }).NpcText, Is.EqualTo("Hello, madam."));
            // Line 5 has no female variant → a female PC falls back to text1 (and @pcname@ expands).
            Assert.That(new DialogConversation(Parse(), 5, 20, new Ctx { Male = false, Pc = "Hero" }).NpcText,
                Is.EqualTo("I am Hero's merchant."));
        }

        [Test]
        public void PickAdvancesToTarget()
        {
            var convo = new DialogConversation(Parse(), 1, 20, new Ctx { Male = true });
            DialogLine tell = convo.Options().Find(o => o.Num == 2);
            Assert.That(convo.Pick(tell), Is.True);
            Assert.That(convo.CurrentLine, Is.EqualTo(5));
            Assert.That(convo.NpcText, Does.Contain("merchant"));
        }

        [Test]
        public void GeneratedDialogText_PicksFromTokenRange()
        {
            var mes = new MesFile(new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(400, "Goodbye."),
                new KeyValuePair<int, string>(407, "Good day."),
                new KeyValuePair<int, string>(100, "No."),
            });
            var gd = new GeneratedDialogText(mes, new System.Random(1));
            string e = gd.For('e');
            Assert.That(e == "Goodbye." || e == "Good day.", $"'{e}' should come from the e: range (400–499)");
            Assert.That(gd.For('n'), Is.EqualTo("No.")); // 100–199
            Assert.That(gd.For('b'), Is.Null);           // barter has no generic text range
        }

        [Test]
        public void ExpandNameCodes()
        {
            var ctx = new Ctx { Pc = "Hero", Npc = "Merchant" };
            Assert.That(DialogText.Expand("@pcname@ meets @npcname@.", ctx), Is.EqualTo("Hero meets Merchant."));
            Assert.That(DialogText.Expand("Hi @unknown@!", ctx), Is.EqualTo("Hi !"));            // unknown code stripped
            Assert.That(DialogText.Expand("price: 5@ each", ctx), Is.EqualTo("price: 5@ each")); // unterminated → literal
            Assert.That(DialogText.Expand("plain", ctx), Is.EqualTo("plain"));
            Assert.That(DialogText.Expand(null, ctx), Is.Null);
        }

        private static List<string> Texts(List<DialogLine> lines)
        {
            // Mirror the UI: option label is the expanded text1.
            var ctx = new Ctx { Pc = "Hero", Npc = "Merchant" };
            var outp = new List<string>();
            foreach (DialogLine l in lines) outp.Add(DialogText.Expand(l.Text, ctx));
            return outp;
        }

        internal static byte[] Latin1(string s)
        {
            var b = new byte[s.Length];
            for (int i = 0; i < s.Length; i++) b[i] = (byte)s[i];
            return b;
        }

        [Test]
        public void Reader_IsAStreamOfBraceFields_NotLines()
        {
            // A field spanning lines (CRLF folds to LF), two records on one line, stray text and a // comment.
            string dlg = "{1}{Hello\r\nthere.}{}{}{}{0}{}  stray text {2}{Option.}{}\n{1}{}{3}{}\n" +
                         "// {9}{commented out}{}{}{}{0}{}\n" +
                         "{3}{Reply.}{}{}{}{0}{}";
            DialogScript s = DlgReader.Read(Latin1(dlg));
            Assert.That(s.TryGet(1, out DialogLine npc), Is.True);
            Assert.AreEqual("Hello\nthere.", npc.Text);
            Assert.That(s.TryGet(2, out DialogLine opt) && opt.Iq == 1 && opt.Target == 3, Is.True);
            Assert.That(s.TryGet(3, out _), Is.True);
            Assert.That(s.TryGet(9, out _), Is.False, "a // comment runs to the end of its line");
        }

        [Test]
        public void Reader_StopsAtTheFirstMalformedRecord()
        {
            // A non-blank IQ that is not a non-zero number, and a response starting with '#', each end the
            // load (dialog_parse_entry returns false), keeping what was read before.
            DialogScript badIq = DlgReader.Read(Latin1("{1}{A.}{}{}{}{0}{}\n{2}{B.}{}{x}{}{0}{}\n{3}{C.}{}{}{}{0}{}\n"));
            Assert.That(badIq.TryGet(1, out _), Is.True);
            Assert.That(badIq.TryGet(2, out _) || badIq.TryGet(3, out _), Is.False);

            DialogScript hash = DlgReader.Read(Latin1("{1}{A.}{}{}{}{0}{}\n{2}{B.}{}{1}{}{#3}{}\n{3}{C.}{}{}{}{0}{}\n"));
            Assert.That(hash.TryGet(1, out _), Is.True);
            Assert.That(hash.TryGet(2, out _) || hash.TryGet(3, out _), Is.False);

            DialogScript truncated = DlgReader.Read(Latin1("{1}{A.}{}{}{}{0}{}\n{2}{B.}{}{1}"));
            Assert.That(truncated.TryGet(1, out _) && !truncated.TryGet(2, out _), Is.True);
        }

        [Test]
        public void Reader_NumbersAreAtoi()
        {
            DialogScript s = DlgReader.Read(Latin1("{ 7 }{Opt.}{}{ 5x}{}{-12 }{}\n"));
            Assert.That(s.TryGet(7, out DialogLine l), Is.True);
            Assert.AreEqual(5, l.Iq);
            Assert.AreEqual(-12, l.Target);
        }

        [Test]
        public void NonNumericOptionGenderIsFemaleOnly()
        {
            // The engine atoi's any non-empty gender field (dialog.c:2703): text reads as 0 = female.
            DialogScript s = DlgReader.Read(Latin1("{1}{Hi.}{}{}{}{0}{}\n{2}{Opt.}{lf1 1}{1}{}{0}{}\n"));
            Assert.That(s.TryGet(2, out DialogLine l), Is.True);
            Assert.AreEqual(0, l.OptionGender);
        }

        [Test]
        public void GenderZeroOptionIsFemaleOnly()
        {
            // STAT_GENDER: GENDER_FEMALE = 0, GENDER_MALE = 1 (stat.h). Verified against the shipped data —
            // e.g. 01618master_prowler.dlg option "How about buying a lady a drink?" carries gender 0.
            string dlg = "{1}{Greeting.}{}{}{}{0}{}\n" +
                         "{2}{Woman talk.}{0}{1}{}{5}{}\n" + // gender 0 → female-only
                         "{3}{Man talk.}{1}{1}{}{5}{}\n" +   // gender 1 → male-only
                         "{5}{Bye.}{}{}{}{0}{}\n";
            DialogScript s = DlgReader.Read(Latin1(dlg));
            List<string> male = Texts(new DialogConversation(s, 1, 20, new Ctx { Male = true }).Options());
            List<string> female = Texts(new DialogConversation(s, 1, 20, new Ctx { Male = false }).Options());
            CollectionAssert.Contains(male, "Man talk.");
            CollectionAssert.DoesNotContain(male, "Woman talk.");
            CollectionAssert.Contains(female, "Woman talk.");
            CollectionAssert.DoesNotContain(female, "Man talk.");
        }

        [Test]
        public void EmptyOptions_SynthesizeGeneratedGoodbye()
        {
            // Every option gated out → the engine injects a generated goodbye (sub_414E60); ending through it
            // hands control back to the SAP_DIALOG script (EndScriptLine 0 = resume after SAT_DIALOG).
            string dlg = "{1}{You bore me.}{}{}{}{0}{}\n" +
                         "{2}{Elite reply.}{}{19}{}{5}{}\n" + // IQ ≥ 19 — gated out at IQ 10
                         "{5}{Bye.}{}{}{}{0}{}\n";
            var convo = new DialogConversation(DlgReader.Read(Latin1(dlg)), 1, 10, new Ctx { Male = true });
            List<DialogLine> options = convo.Options();
            Assert.That(options.Count, Is.EqualTo(1));
            Assert.That(options[0].Num, Is.EqualTo(-1));       // synthetic
            Assert.That(options[0].Text, Is.EqualTo("Bye now.")); // the generated goodbye (PC generic 400–499)
            Assert.That(convo.Pick(options[0]), Is.False);
            Assert.That(convo.EndScriptLine, Is.EqualTo(0));
        }

        [Test]
        public void TokenOption_ResolvesGeneratedText_AndUnsupportedServicesAreSkipped()
        {
            string dlg = "{1}{Hello.}{}{}{}{0}{}\n" +
                         "{2}{e:}{}{1}{}{0}{}\n" +   // goodbye token → generated text
                         "{3}{b:}{}{1}{}{5}{}\n" +   // barter token → the merchant line (300–399)
                         "{4}{Ask away.}{}{1}{}{5}{}\n" +
                         "{5}{t:3,10}{}{1}{}{1}{}\n" + // training: no runtime service behind it → dropped
                         "{6}{Sure.}{}{}{}{0}{}\n";
            var convo = new DialogConversation(DlgReader.Read(Latin1(dlg)), 1, 20, new Ctx { Male = true });
            List<DialogLine> options = convo.Options();
            CollectionAssert.AreEquivalent(new[] { "Bye now.", "pc 300-399", "Ask away." }, Texts(options));
            Assert.AreEqual('b', options[1].SourceToken, "the option keeps its token");
        }

        [Test]
        public void BarterOption_EndsTheConversation_AndOrdersTheTradeScreen()
        {
            // dialog_ui_process_option case 3 → inven_ui_open → intgame_mode_set(MAIN): the dialog is
            // ended with no script hand-off, and line 5 — the option's target — is never shown.
            string dlg = "{1}{Hello.}{}{}{}{0}{}\n" +
                         "{2}{b:}{}{1}{}{5}{}\n" +
                         "{5}{What else can I help you with?}{}{}{}{0}{}\n" +
                         "{6}{Nothing.}{}{1}{}{0}{}\n";
            var convo = new DialogConversation(DlgReader.Read(Latin1(dlg)), 1, 20, new Ctx { Male = true });
            DialogLine barter = convo.Options().Find(o => o.SourceToken == 'b');
            Assert.That(barter, Is.Not.Null);
            Assert.That(convo.Pick(barter), Is.False, "the conversation is over");
            Assert.That(convo.PostAction, Is.EqualTo(DialogPostAction.Barter));
            Assert.That(convo.EndScriptLine, Is.EqualTo(-1), "no script hand-off");
        }

        [Test]
        public void OptionsCapAtFive()
        {
            var sb = new System.Text.StringBuilder("{1}{Pick.}{}{}{}{0}{}\n");
            for (int i = 0; i < 7; i++) sb.Append("{" + (2 + i) + "}{Option " + i + ".}{}{1}{}{0}{}\n");
            var convo = new DialogConversation(DlgReader.Read(Latin1(sb.ToString())), 1, 20, new Ctx { Male = true });
            Assert.That(convo.Options().Count, Is.EqualTo(5)); // engine DialogState.options[5]
        }

        [Test]
        public void FlEffect_IsFinalSay_ThenEndsWithoutScriptHandoff()
        {
            string dlg = "{1}{Hello.}{}{}{}{0}{}\n" +
                         "{2}{Anger the NPC.}{}{1}{}{5}{fl 9}\n" +
                         "{5}{Unreached.}{}{}{}{0}{}\n" +
                         "{9}{Get out of my sight!}{}{}{}{0}{}\n";
            var convo = new DialogConversation(DlgReader.Read(Latin1(dlg)), 1, 20, new Ctx { Male = true });
            DialogLine opt = convo.Options()[0];
            // End reason 4 (retail 0x415EA7, 0x567F57): the line is the NPC's last word and the
            // conversation is over at once — nothing to pick, no script hand-off.
            Assert.That(convo.Pick(opt), Is.False);
            Assert.That(convo.CurrentLine, Is.EqualTo(9));
            Assert.That(convo.NpcText, Is.EqualTo("Get out of my sight!"));
            Assert.That(convo.FinalSay, Is.True);
            Assert.That(convo.Ended, Is.True);
            Assert.That(convo.Options(), Is.Empty);
            Assert.That(convo.EndScriptLine, Is.EqualTo(-1));
        }

        [Test]
        public void FlWithCo_SaysTheLineAndAttacksOnce_WhicheverCodeComesFirst()
        {
            foreach (string effect in new[] { "fl 9, co", "co, fl 9" })
            {
                string dlg = "{1}{Hello.}{}{}{}{0}{}\n" +
                             "{2}{Die!}{}{1}{}{5}{" + effect + "}\n" +
                             "{9}{Then die!}{}{}{}{0}{}\n";
                var ctx = new Ctx { Male = true };
                var convo = new DialogConversation(DlgReader.Read(Latin1(dlg)), 1, 20, ctx);
                Assert.That(convo.Pick(convo.Options()[0]), Is.False, effect);
                Assert.That(convo.NpcText, Is.EqualTo("Then die!"), effect);
                Assert.That(convo.FinalSay, Is.True, effect);
                Assert.That(ctx.Fights, Is.EqualTo(1), effect);
            }
        }

        [Test]
        public void Co_IsDroppedWhenAnUnknownCodeStopsTheString()
        {
            // sub_415BA0 only notes `co`; an unknown code returns before the attack (retail 0x415CB9).
            var ctx = new Ctx();
            DialogEffectResult result = DialogScriptEvaluator.RunEffect("co, zz 1", ctx);
            Assert.That(result.Attack, Is.False);
            Assert.That(ctx.Fights, Is.EqualTo(0));

            result = DialogScriptEvaluator.RunEffect("co, $$ 5", ctx);
            Assert.That(result.Attack, Is.True);
            Assert.That(ctx.Fights, Is.EqualTo(1));
            Assert.That(ctx.Gold, Is.EqualTo(5));
        }

        [Test]
        public void CodesAreMatchedWithoutRegardToCase()
        {
            // _stricmp (retail 0x415179, 0x415C89). Shipped: `QU1125 2`, `Ch 15`, `MM 42, qu1119 2`, `Re -5`.
            var ctx = new Ctx();
            Assert.That(DialogScriptEvaluator.TestPasses("QU1125 0", ctx), Is.True);
            Assert.That(DialogScriptEvaluator.TestPasses("Qa1125 0, GF2658 0", ctx), Is.True);
            Assert.That(DialogScriptEvaluator.TestPasses("Ch 5", ctx), Is.True);
            Assert.That(DialogScriptEvaluator.TestPasses("Ch 15", ctx), Is.False);  // Charisma 10

            DialogScriptEvaluator.RunEffect("MM 42, $$ 7", ctx); // the capital code no longer stops the string
            Assert.That(ctx.Gold, Is.EqualTo(7));
        }

        [Test]
        public void TestThatEndsInTheMiddleOfACode_Fails()
        {
            Assert.That(DialogScriptEvaluator.TestPasses("ch 5, q", new Ctx()), Is.False); // retail 0x415156
        }

        [Test]
        public void SayLine_RunsTheEffect_PicksTheGenderText_AndExpandsNames()
        {
            // What SAT_FLOAT_LINE / SAT_PRINT_LINE show: sub_413A30 → sub_416840 (retail 0x4168B8).
            DialogScript script = DlgReader.Read(Latin1(
                "{5}{Well met, sir @pcname@.}{Well met, madam @pcname@.}{}{}{}{$$ 3}\n"));
            var ctx = new Ctx { Male = false };
            Assert.That(DialogConversation.SayLine(script, 5, ctx).Text, Is.EqualTo("Well met, madam Hero."));
            Assert.That(ctx.Gold, Is.EqualTo(3));
            Assert.That(DialogConversation.SayLine(script, 77, ctx).Text, Is.EqualTo(" ")); // a missing line
        }

        [Test]
        public void NegativeTarget_EndsAndJumpsScriptToThatLine()
        {
            string dlg = "{1}{Deal?}{}{}{}{0}{}\n" +
                         "{2}{Yes.}{}{1}{}{-7}{}\n"; // engine sub_417590: negative → end + script line 7
            var convo = new DialogConversation(DlgReader.Read(Latin1(dlg)), 1, 20, new Ctx { Male = true });
            Assert.That(convo.Pick(convo.Options()[0]), Is.False);
            Assert.That(convo.EndScriptLine, Is.EqualTo(7));
        }

        [Test]
        public void EvaluatesSkillFollowAlignmentAreaConditions()
        {
            var ctx = new Ctx { Alignment = -50, Following = true };
            ctx.Basic[2] = 4; // basic skill index 2
            ctx.Tech[1] = 3;  // tech skill index 1 → .dlg value 12+1 = 13
            ctx.Areas.Add(7);

            Assert.That(DialogScriptEvaluator.TestPasses("sk2 3", ctx), Is.True);  // skill 4 ≥ 3
            Assert.That(DialogScriptEvaluator.TestPasses("sk2 5", ctx), Is.False); // skill 4 < 5
            Assert.That(DialogScriptEvaluator.TestPasses("sk13 3", ctx), Is.True); // tech skill 3 ≥ 3
            // Retail 0x4156BD: 0 = must NOT be the PC's follower, 1 = must be (arcanum-ce has them swapped).
            Assert.That(DialogScriptEvaluator.TestPasses("fo0", ctx), Is.False);
            Assert.That(DialogScriptEvaluator.TestPasses("fo1", ctx), Is.True);
            Assert.That(DialogScriptEvaluator.TestPasses("fo1", new Ctx { Following = false }), Is.False);
            // `ps` / `ha` compare the skill LEVEL, as `sk` does (basic skills 11 and 9).
            ctx.Basic[11] = 12;
            ctx.Basic[9] = 7;
            Assert.That(DialogScriptEvaluator.TestPasses("ps 12", ctx), Is.True);
            Assert.That(DialogScriptEvaluator.TestPasses("ps 13", ctx), Is.False);
            Assert.That(DialogScriptEvaluator.TestPasses("ha -7", ctx), Is.True);
            Assert.That(DialogScriptEvaluator.TestPasses("ha -6", ctx), Is.False);
            Assert.That(DialogScriptEvaluator.TestPasses("na-40", ctx), Is.True);  // align -50 ≤ -40
            Assert.That(DialogScriptEvaluator.TestPasses("na40", ctx), Is.False);  // align -50 < -40 (need ≥)
            Assert.That(DialogScriptEvaluator.TestPasses("ar7", ctx), Is.True);    // area 7 known
            Assert.That(DialogScriptEvaluator.TestPasses("ar9", ctx), Is.False);   // area 9 not known
        }

        [Test]
        public void EvaluatesAptitudeCollegePartyAndStateFlagConditions()
        {
            var ctx = new Ctx { Aptitude = 40, CollegeLevel = 3, PartyMemberName = 6411, Jilted = false, Waiting = false, Quelled = true };

            // ma reads magick aptitude; ta reads its negation (Cmp sign convention).
            Assert.That(DialogScriptEvaluator.TestPasses("ma20", ctx), Is.True);   // 40 ≥ 20
            Assert.That(DialogScriptEvaluator.TestPasses("ma60", ctx), Is.False);  // 40 < 60
            Assert.That(DialogScriptEvaluator.TestPasses("ta-20", ctx), Is.True);  // −40 ≤ −20
            Assert.That(DialogScriptEvaluator.TestPasses("ta20", ctx), Is.False);  // −40 < 20 (need ≥)

            // sc: A = college, B = required level.
            Assert.That(DialogScriptEvaluator.TestPasses("sc4 3", ctx), Is.True);  // college level 3 ≥ 3
            Assert.That(DialogScriptEvaluator.TestPasses("sc4 4", ctx), Is.False); // 3 < 4
            // B <= 0 is "at most −B": `sc A 0` asks for no spell of the college (retail 0x415AC7).
            Assert.That(DialogScriptEvaluator.TestPasses("sc4 0", ctx), Is.False);
            Assert.That(DialogScriptEvaluator.TestPasses("sc4 -3", ctx), Is.True);
            Assert.That(DialogScriptEvaluator.TestPasses("sc4 0", new Ctx()), Is.True);

            // pa: party holds / lacks the named follower.
            Assert.That(DialogScriptEvaluator.TestPasses("pa6411", ctx), Is.True);   // present
            Assert.That(DialogScriptEvaluator.TestPasses("pa-6411", ctx), Is.False); // "must lack" but present
            Assert.That(DialogScriptEvaluator.TestPasses("pa9999", ctx), Is.False);  // absent

            // wt/wa: 1 = must be jilted/waiting, 0 = must not. Not jilted/waiting here.
            Assert.That(DialogScriptEvaluator.TestPasses("wt0", ctx), Is.True);   // not jilted, want-not ✓
            Assert.That(DialogScriptEvaluator.TestPasses("wt1", ctx), Is.False);  // want jilted, isn't
            Assert.That(DialogScriptEvaluator.TestPasses("wa0", ctx), Is.True);

            // rq: rumor quelled (this one is quelled).
            Assert.That(DialogScriptEvaluator.TestPasses("rq5", ctx), Is.True);    // must be quelled ✓
            Assert.That(DialogScriptEvaluator.TestPasses("rq-5", ctx), Is.False);  // must not be, but is
        }

        [Test]
        public void RunsLeavePartyEffect()
        {
            var ctx = new Ctx();
            DialogScriptEvaluator.RunEffect("lv", ctx, out _);
            Assert.That(ctx.Disbanded, Is.True);
        }

        [Test]
        public void EvaluatesCurrentAreaCondition()
        {
            var ctx = new Ctx { CurrentArea = 7 };
            Assert.That(DialogScriptEvaluator.TestPasses("ia7", ctx), Is.True);   // in area 7
            Assert.That(DialogScriptEvaluator.TestPasses("ia9", ctx), Is.False);  // not in area 9
            Assert.That(DialogScriptEvaluator.TestPasses("ia-7", ctx), Is.False); // must NOT be in 7, but is
            Assert.That(DialogScriptEvaluator.TestPasses("ia-9", ctx), Is.True);  // must not be in 9 ✓
            ctx.CurrentArea = 0; // AREA_UNKNOWN (wilderness / unlisted map)
            Assert.That(DialogScriptEvaluator.TestPasses("ia7", ctx), Is.False);
            Assert.That(DialogScriptEvaluator.TestPasses("ia-7", ctx), Is.True);
        }

        [Test]
        public void RunsFollowerOrderAndStateEffects()
        {
            var ctx = new Ctx();
            DialogScriptEvaluator.RunEffect("wa", ctx, out _);
            Assert.That(ctx.WaitOrdered, Is.True);

            var uw = DialogScriptEvaluator.RunEffect("uw 1 42", ctx);
            Assert.That(ctx.UnwaitForce, Is.True);        // first number = force
            Assert.That(uw.ContinueAtLine, Is.EqualTo(42)); // second = the redirect line

            DialogScriptEvaluator.RunEffect("so", ctx, out _);
            Assert.That(ctx.SpreadOut, Is.True);
            DialogScriptEvaluator.RunEffect("sc", ctx, out _);
            Assert.That(ctx.SpreadOut, Is.False);
        }

        [Test]
        public void RunsQuellOriginAndNewspaperEffects()
        {
            var ctx = new Ctx();
            DialogScriptEvaluator.RunEffect("rq1005", ctx, out _);
            Assert.That(ctx.QuelledSet, Does.Contain(1005));

            DialogScriptEvaluator.RunEffect("or3", ctx, out _);
            Assert.That(ctx.Origin, Is.EqualTo(3));

            DialogScriptEvaluator.RunEffect("np 120 1", ctx, out _);
            Assert.That(ctx.Papers, Does.Contain((120, true)));   // priority = tomorrow's issue
            DialogScriptEvaluator.RunEffect("np 130", ctx, out _);
            Assert.That(ctx.Papers, Does.Contain((130, false)));
        }

        [Test]
        public void ExpertTrainingGateRedirectsOrRefuses()
        {
            var ctx = new Ctx();
            ctx.Basic[2] = 12;
            ctx.Training = 1; // Apprentice held

            // Qualified: redirect to the success line (the grant happens there via `tr`).
            var ok = DialogScriptEvaluator.RunEffect("et 2 30", ctx);
            Assert.That(ok.ContinueAtLine, Is.EqualTo(30));
            Assert.That(ok.NpcReply, Is.Null);

            // Skill level below 9 → the 6200s refusal, one generated return option.
            ctx.Basic[2] = 4;
            var low = DialogScriptEvaluator.RunEffect("et 2 30", ctx);
            Assert.That(low.ContinueAtLine, Is.EqualTo(-1));
            Assert.That(low.NpcReply, Is.Not.Null);
            Assert.That(low.ReturnOptionText, Is.Not.Null);

            // Skilled but never apprenticed → the 6300s refusal.
            ctx.Basic[2] = 12;
            ctx.Training = 0;
            var untrained = DialogScriptEvaluator.RunEffect("et 2 30", ctx);
            Assert.That(untrained.NpcReply, Is.Not.Null);
        }

        [Test]
        public void ServiceOrderEndsDialogWithPostAction()
        {
            string dlg = "{1}{What do you need?}{}{}{}{0}{}\n" +
                         "{2}{Fix my gear.}{}{1}{}{1}{ri}\n" +
                         "{3}{Show me your schematics.}{}{1}{}{1}{su}\n";
            var convo = new DialogConversation(DlgReader.Read(Latin1(dlg)), 1, 20, new Ctx { Male = true });
            Assert.That(convo.Pick(convo.Options()[0]), Is.False); // dialog ends...
            Assert.That(convo.PostAction, Is.EqualTo(DialogPostAction.RepairItems));
            Assert.That(convo.EndScriptLine, Is.EqualTo(-1));      // ...with no script hand-off
            Assert.That(convo.ClosingReply, Is.Not.Null);          // "as you wish"
        }

        [TestCase(1, 1600)]
        [TestCase(2, 1700)]
        [TestCase(3, 1800)]
        [TestCase(4, 2600)]
        [TestCase(5, 2700)]
        [TestCase(6, 2800)]
        [TestCase(7, 2900)]
        public void FollowerAdmissionRefusalSelectsNativeReasonRangeWithoutRecruiting(int reason, int range)
        {
            var ctx = new Ctx { FollowReason = reason };
            foreach (string code in new[] { "jo", "uw" })
            {
                DialogEffectResult result = DialogScriptEvaluator.RunEffect($"{code} 1 30", ctx);
                Assert.AreEqual($"npc {range}-{range + 99}", result.NpcReply.Text);
                Assert.AreEqual("pc 600-699", result.ReturnOptionText);
                Assert.AreEqual(-1, result.ContinueAtLine);
            }
            Assert.AreEqual(0, ctx.RecruitCalls); Assert.AreEqual(0, ctx.UnwaitCalls);
            Assert.IsTrue(ctx.FollowCheckForce);
        }

        [TestCase("jo", 0)]
        [TestCase("jo", 1)]
        [TestCase("uw", 0)]
        [TestCase("uw", 1)]
        public void FollowerAdmissionSuccessPassesForceAndRedirects(string code, int force)
        {
            var ctx = new Ctx();
            DialogEffectResult result = DialogScriptEvaluator.RunEffect($"{code} {force} 30", ctx);
            Assert.AreEqual(30, result.ContinueAtLine);
            Assert.IsNull(result.NpcReply);
            Assert.AreEqual(force != 0, ctx.FollowCheckForce);
            Assert.AreEqual(code == "jo" ? 1 : 0, ctx.RecruitCalls);
            Assert.AreEqual(code == "uw" ? 1 : 0, ctx.UnwaitCalls);
            Assert.AreEqual(force != 0, code == "jo" ? ctx.RecruitForce : ctx.UnwaitForce);
        }

        [TestCase("jo")]
        [TestCase("uw")]
        public void FollowerRefusalReturnsToAuthoredTargetInsteadOfSuccessBranch(string code)
        {
            string dlg = "{1}{Join me?}{}{}{}{0}{}\n" +
                $"{{2}}{{Come along.}}{{}}{{1}}{{}}{{5}}{{{code} 0 30}}\n" +
                "{5}{Anything else?}{}{}{}{0}{}\n{6}{Goodbye.}{}{1}{}{0}{}\n" +
                "{30}{Welcome aboard.}{}{}{}{0}{}\n{31}{Let's go.}{}{1}{}{0}{}\n";
            var ctx = new Ctx { FollowReason = 5 };
            var convo = new DialogConversation(DlgReader.Read(Latin1(dlg)), 1, 20, ctx);
            Assert.IsTrue(convo.Pick(convo.Options()[0]));
            Assert.AreEqual("npc 2700-2799", convo.NpcText);
            Assert.AreEqual(1, convo.Options().Count);
            Assert.IsTrue(convo.Pick(convo.Options()[0]));
            Assert.AreEqual("Anything else?", convo.NpcText);
            Assert.AreEqual(0, ctx.RecruitCalls); Assert.AreEqual(0, ctx.UnwaitCalls);
        }

        [Test]
        public void ExpertTrainingRefusalFlowsBackToAuthoredTarget()
        {
            string dlg = "{1}{Want expert training?}{}{}{}{0}{}\n" +
                         "{2}{Train me.}{}{1}{}{5}{et 2 30}\n" +
                         "{5}{Anything else?}{}{}{}{0}{}\n" +
                         "{6}{No.}{}{1}{}{0}{}\n";
            var ctx = new Ctx(); // skill 0 → refused
            var convo = new DialogConversation(DlgReader.Read(Latin1(dlg)), 1, 20, ctx);
            Assert.That(convo.Pick(convo.Options()[0]), Is.True);  // refusal keeps the dialog alive
            Assert.That(convo.NpcText, Is.Not.Empty);              // the generated refusal line
            List<DialogLine> options = convo.Options();
            Assert.That(options.Count, Is.EqualTo(1));             // single generated return option
            Assert.That(convo.Pick(options[0]), Is.True);          // → the refused option's authored target
            Assert.That(convo.NpcText, Is.EqualTo("Anything else?"));
        }

        [Test]
        public void NewspaperQueuePortsEngineEnqueue()
        {
            var q = new Arcanum.Runtime.Character.NewspaperQueue();
            Assert.That(q.Current, Is.EqualTo(Arcanum.Runtime.Character.NewspaperQueue.GenericNum)); // reset: generic today

            q.Enqueue(120, priority: false); // appended after today's issue
            q.Enqueue(120, priority: false); // story paper (<5000) de-duplicates
            Assert.That(q.Count, Is.EqualTo(6));

            q.Enqueue(200, priority: true);  // becomes tomorrow's issue
            int[] snap = q.Snapshot();
            Assert.That(snap[Arcanum.Runtime.Character.NewspaperQueue.CurrentIndex + 1], Is.EqualTo(200));
            Assert.That(snap[Arcanum.Runtime.Character.NewspaperQueue.CurrentIndex + 2], Is.EqualTo(120)); // shifted down
        }

        [Test]
        public void UnknownCodesFollowEngineDefaults()
        {
            var ctx = new Ctx();

            // Unknown TEST code → the whole test fails (dialog.c sub_4150D0 default) — the shipped author
            // typos (`mm`/`st`/`be`) hide their options in retail, even when sibling conditions pass.
            Assert.That(DialogScriptEvaluator.TestPasses("mm10", ctx), Is.False);         // 01823citizen.dlg 635
            Assert.That(DialogScriptEvaluator.TestPasses("st -14", ctx), Is.False);       // 01066thorvalddialogue.dlg 676
            Assert.That(DialogScriptEvaluator.TestPasses("be 14, ch 10", ctx), Is.False); // 01076myrthdialogue.dlg 270
            Assert.That(DialogScriptEvaluator.TestPasses("zz1", ctx), Is.False);          // any unknown code

            // Unknown EFFECT code → the effect string stops there (dialog.c sub_415BA0 default): tokens
            // before it apply, tokens after it don't. `ma`/`ta` (01511trainer.dlg 151–160) no-op in retail.
            DialogScriptEvaluator.RunEffect("$$ 100, ma + 200, $$ 50", ctx);
            Assert.That(ctx.Gold, Is.EqualTo(100)); // the second $$ sits behind the typo and never runs
        }

        // Minimal IDialogContext for the pure tests — only gender/names matter here; the rest is permissive.
        [Test]
        public void GoldTest_CountsTheFollowersGold_BothWays()
        {
            var ctx = new Ctx { Gold = 30, FollowerGold = 100 };
            Assert.IsTrue(DialogScriptEvaluator.TestPasses("$$ 100", ctx));   // the party has at least 100
            Assert.IsFalse(DialogScriptEvaluator.TestPasses("$$ 200", ctx));
            Assert.IsFalse(DialogScriptEvaluator.TestPasses("$$ -100", ctx)); // "at most 100" — retail negates the operand
            Assert.IsTrue(DialogScriptEvaluator.TestPasses("$$ -130", ctx));
        }

        [Test]
        public void GoldEffect_NegativePaysTheNpcFromTheParty_PositiveCreatesGold()
        {
            var ctx = new Ctx { Gold = 30, FollowerGold = 100 };
            DialogScriptEvaluator.RunEffect("$$ -50", ctx);
            Assert.AreEqual(0, ctx.Gold);
            Assert.AreEqual(80, ctx.FollowerGold);
            Assert.AreEqual(50, ctx.PaidToNpc);

            DialogScriptEvaluator.RunEffect("$$ 25", ctx);
            Assert.AreEqual(25, ctx.Gold);
            Assert.AreEqual(50, ctx.PaidToNpc);
        }

        [Test]
        public void Pick_EndsSilentlyWhenTheNpcCanNoLongerSpeak()
        {
            var script = DlgReader.Read(Latin1(
                "{1}{Hello.}{Hello.}{}{}{}{}\n{2}{Take this.}{}{1}{}{3}{$$ 10}\n{3}{More.}{More.}{}{}{}{}\n"));
            var ctx = new Ctx { Gold = 0 };
            var convo = new DialogConversation(script, 1, 10, ctx);
            ctx.NpcSilenced = true;
            Assert.IsFalse(convo.Pick(convo.Options()[0]));
            Assert.AreEqual(0, ctx.Gold);              // the option's effect never ran
            Assert.AreEqual(0, convo.EndScriptLine);   // end reason 1: the script goes on after its SAT_DIALOG (0x413192)
        }

        internal class Ctx : IDialogContext
        {
            public bool Male;
            public string Pc = "Hero";
            public string Npc = "Merchant";

            public bool PcIsMale => Male;
            public string PcName => Pc;
            public string NpcName => Npc;
            public int PcRace => 0;

            // Drivers for the ma/ta/sc/pa/wt/wa/rq gates.
            public int Aptitude;
            public int CollegeLevel;
            public int PartyMemberName = -1;
            public bool Jilted, Waiting, Quelled;
            public int MagickAptitude => Aptitude;
            public int SpellCollegeLevel(int college) => CollegeLevel;
            public bool PartyHasMemberNamed(int nameId) => nameId == PartyMemberName;
            public bool IsNpcJilted => Jilted;
            public bool IsNpcWaiting => Waiting;
            public bool RumorQuelled(int id) => Quelled;

            public int Intelligence { get; set; } = 20;
            public int Charisma => 10;
            public int Perception => 10;
            public int Level => 1;
            public int Gold { get; set; }
            public int FollowerGold;                 // gold on the PC's followers
            public int PaidToNpc;
            public bool NpcSilenced;
            public int PartyGold => Gold + FollowerGold;
            public bool NpcCanSpeak => !NpcSilenced;

            public void TakePartyGold(int amount)
            {
                int fromPc = System.Math.Min(Gold, amount);
                Gold -= fromPc;
                FollowerGold -= amount - fromPc;
                PaidToNpc += amount;
            }

            public int PcFlag(int index) => 0;
            public void SetPcFlag(int index, int value) { }
            public int PcVar(int index) => 0;
            public void SetPcVar(int index, int value) { }
            public int Quest(int num) => 0;
            public void SetQuest(int num, int state) { }

            public int GlobalFlag(int index) => 0;
            public void SetGlobalFlag(int index, int value) { }
            public int GlobalVar(int index) => 0;
            public void SetGlobalVar(int index, int value) { }

            public int Alignment { get; set; }
            public void AdjustAlignment(int delta) { }
            public void SetAlignment(int value) { }
            public int StoryState => 0;
            public void SetStoryState(int value) { }
            public bool RumorKnown(int id) => false;
            public void SetRumorKnown(int id) { }
            public bool HasReputation(int id) => false;
            public void AddReputation(int id) { }
            public void RemoveReputation(int id) { }
            public void MarkAreaKnown(int id) { }
            public bool HasMetNpc => false;
            public void KillNpc() { }

            public int NpcReaction => 50;
            public void AdjustReaction(int delta) { }
            public void SetReaction(int value) { }
            public int LocalFlag(int index) => 0;
            public void SetLocalFlag(int index, int value) { }
            public int LocalCounter(int index) => 0;
            public void SetLocalCounter(int index, int value) { }

            public bool HasItem(int protoNumber, bool pcSide) => false;
            public void TransferItem(int protoNumber, bool pcToNpc) { }

            public void GiveXp(int questId) { }
            public void GiveFatePoint() { }
            public int Fights;
            public void StartCombat() => Fights++;
            public int FollowReason, RecruitCalls, UnwaitCalls;
            public bool RecruitForce, FollowCheckForce;
            public void RecruitNpc() => RecruitCalls++;
            public void RecruitNpc(bool force) { RecruitForce = force; RecruitCalls++; }
            public int CheckNpcFollow(bool force) { FollowCheckForce = force; return FollowReason; }

            // --- newly-implemented gates (testable) ---
            public int[] Basic = new int[12];
            public int[] Tech = new int[4];
            public bool Following;
            public bool Disbanded;
            public readonly System.Collections.Generic.HashSet<int> Areas = new System.Collections.Generic.HashSet<int>();

            public int BasicSkillLevel(int skill) => Basic[skill];
            public int TechSkillLevel(int skill) => Tech[skill];
            public bool IsNpcFollowingPc => Following;
            public bool AreaKnown(int id) => Areas.Contains(id);
            public void DisbandNpc() => Disbanded = true;

            // --- ia / follower orders / rq / or / np / et drivers ---
            public int CurrentArea;
            public bool WaitOrdered, UnwaitForce, SpreadOut;
            public int Origin;
            public int Training;
            public readonly System.Collections.Generic.HashSet<int> QuelledSet = new System.Collections.Generic.HashSet<int>();
            public readonly System.Collections.Generic.List<(int num, bool priority)> Papers = new System.Collections.Generic.List<(int, bool)>();

            public int PcArea => CurrentArea;
            public void NpcWaitHere() => WaitOrdered = true;
            public void NpcUnwait(bool force) { UnwaitForce = force; UnwaitCalls++; }
            public void NpcStayClose() => SpreadOut = false;
            public void NpcSpreadOut() => SpreadOut = true;
            public void SetRumorQuelled(int id) => QuelledSet.Add(id);
            public void SetNpcOrigin(int origin) => Origin = origin;
            public void EnqueueNewspaper(int num, bool priority) => Papers.Add((num, priority));
            public int SkillTraining(int skill) => Training;
            public SpokenLine GeneratedNpcLine(int lo, int hi) => $"npc {lo}-{hi}";
            public string GeneratedPcLine(int lo, int hi) => lo == 400 ? "Bye now." : $"pc {lo}-{hi}";
        }
    }
}
