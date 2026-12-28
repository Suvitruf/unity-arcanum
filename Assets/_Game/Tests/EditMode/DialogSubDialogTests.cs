using System.Collections.Generic;
using Arcanum.Formats.Dialog;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The engine-generated sub-dialogs of <see cref="DialogConversation"/> (dialog.c
    /// <c>sub_414810</c> and its handlers): money prompts, training, rumors, the insult, the greeting,
    /// directions, story, healing, newspapers and the option tokens that lead into them.</summary>
    public class DialogSubDialogTests
    {
        // Generated lines come back as "<kind> <key>" so a test can read which table and range was used.
        private sealed class Host : DialogFormatTests.Ctx, IDialogContext
        {
            public readonly HashSet<DialogService> Services = new HashSet<DialogService>();
            public readonly HashSet<int> KnownRumors = new HashSet<int>();
            public readonly HashSet<int> QuelledRumors = new HashSet<int>();
            public readonly HashSet<int> KnownAreas = new HashSet<int>();
            public readonly List<int> Trained = new List<int>();
            public readonly List<int> Cast = new List<int>();
            public readonly List<int> SkillsUsed = new List<int>();
            public readonly List<int> NewspapersGiven = new List<int>();
            public readonly Dictionary<int, int> Slots = new Dictionary<int, int>();
            public int Reaction = 50, Story, TrainingTier, Paid, WhiteNecromancy, Leagues = 1, Rotation;
            public int Class, Armor = -1, QuestLine = -1;
            public uint SpellFlags;
            public bool Met, CanTrain = true, Hostile, Dead, Surrendered, BadAssociates, CanUseSkill;
            public string Reputation;

            public bool HostileOnceAttacked;

            public new void StartCombat()
            {
                Fights++;
                if (HostileOnceAttacked) Hostile = true;
            }

            public new int NpcReaction => Reaction;
            public new void AdjustReaction(int delta) => Reaction += delta;
            public new int StoryState => Story;
            public new bool HasMetNpc => Met;
            public new bool RumorKnown(int id) => KnownRumors.Contains(id);
            public new void SetRumorKnown(int id) => KnownRumors.Add(id);
            public new bool RumorQuelled(int id) => QuelledRumors.Contains(id);
            public new bool AreaKnown(int id) => KnownAreas.Contains(id);
            public new void MarkAreaKnown(int id) => KnownAreas.Add(id);
            public new int SkillTraining(int skill) => TrainingTier;
            public void SetSkillTraining(int skill, int tier) => Trained.Add(skill);
            public new string GeneratedPcLine(int lo, int hi) => lo == 900 ? "[%s Skill]" : lo == 1000 ? "[%s Spell]" : $"pc {lo}";
            public new SpokenLine GeneratedNpcLine(int lo, int hi) => lo >= 700 && lo < 800 ? $"npc {lo} %d leagues" : $"npc {lo}";

            public string GeneratedPcClassLine(int num) => $"pcls {num}";
            public SpeechId OwnRecording; // of the class lines, as if the NPC's override dialog had them
            public SpokenLine GeneratedNpcClassLine(int num) => new SpokenLine(num == 1000 ? "Cost %d." : $"ncls {num}", OwnRecording);
            public SpokenLine GeneratedNpcRaceLine(int num) => $"nrce {num}";
            public SpokenLine GeneratedNpcStoryLine() => $"story {Story}";
            public bool Supports(DialogService service) => Services.Contains(service);
            public int NpcSocialClass => Class;
            public bool NpcIsDead => Dead;
            public bool NpcHasSurrendered => Surrendered;
            public bool NpcIsHostile => Hostile;
            public bool PcHasBadAssociates => BadAssociates;
            public uint PcSpellFlags => SpellFlags;
            public int PcArmorType => Armor;
            public string ReputationGreeting() => Reputation;
            public int AdjustPrice(int amount) => amount;
            public void PayNpc(int amount)
            {
                Gold -= amount;
                Paid += amount;
            }

            public string SkillName(int skill) => $"skill{skill}";
            public bool CanTrainApprentice(int skill) => CanTrain;
            public string RumorInteractionText(int rumor) => $"rumor {rumor}";
            public int QuestDialogLine(int quest) => QuestLine;
            public string AreaName(int area) => $"area{area}";
            public bool TryAreaBearing(int area, out int rotation, out long leagues)
            {
                rotation = Rotation;
                leagues = Leagues;
                return true;
            }

            public int NpcSpellCollegeLevel(int college) => WhiteNecromancy;
            public string SpellName(int spell) => $"spell{spell}";
            public void NpcCastSpellOnPc(int spell) => Cast.Add(spell);
            public bool NpcCanUseSkillOnPc(int skill) => CanUseSkill;
            public int SkillPrice(int skill) => 30;
            public void NpcUseSkillOnPc(int skill) => SkillsUsed.Add(skill);
            public int Newspaper(int slot) => Slots.TryGetValue(slot, out int n) ? n : -1;
            public string NewspaperHeadline(int newspaper) => $"Headline {newspaper}";
            public void GiveNewspaper(int newspaper) => NewspapersGiven.Add(newspaper);
        }

        // Line 1 greets and offers one option built from `option`; line 10 is where its response leads.
        private static DialogConversation Open(Host host, string option, string npc = "Hello.", string effect = "")
        {
            string dlg = "{1}{" + npc + "}{}{}{}{0}{}\n" +
                         "{2}{" + option + "}{}{1}{}{10}{" + effect + "}\n" +
                         "{10}{Back at ten.}{}{}{}{0}{}\n" +
                         "{11}{Leave.}{}{1}{}{0}{}\n" +
                         "{160}{Line one-sixty.}{}{}{}{0}{}\n" +
                         "{161}{Fine.}{}{1}{}{0}{}\n";
            return new DialogConversation(DlgReader.Read(DialogFormatTests.Latin1(dlg)), 1, 20, host);
        }

        private static List<string> Texts(DialogConversation convo)
        {
            var texts = new List<string>();
            foreach (DialogLine l in convo.Options()) texts.Add(convo.OptionText(l));
            return texts;
        }

        private static bool PickText(DialogConversation convo, string text)
        {
            foreach (DialogLine l in convo.Options())
                if (convo.OptionText(l) == text)
                    return convo.Pick(l);
            Assert.Fail($"no option '{text}' among: {string.Join(" | ", Texts(convo))}");
            return false;
        }

        // The gd tables were never recorded, so a line has a voice only where the NPC's override dialog has
        // put its own in the table's place. The price goes into the text and leaves the recording as it is.
        [Test]
        public void GeneratedLine_IsHeard_OnlyWhenItIsTheNpcsOwn()
        {
            var host = new Host { Gold = 150 };
            host.Services.Add(DialogService.Training);
            DialogConversation convo = Open(host, "T: 3, 10");
            PickText(convo, "pc 500");
            Assert.AreEqual("ncls 3000", convo.NpcText);
            Assert.IsTrue(convo.Speech.IsNone);

            host.OwnRecording = new SpeechId(1857, 6);
            PickText(convo, "skill3");
            Assert.AreEqual("Cost 100.", convo.NpcText);
            Assert.AreEqual(host.OwnRecording, convo.Speech);
        }

        [Test]
        public void Rumor_IsNotHeard()
        {
            var host = new Host { Gold = 50, OwnRecording = new SpeechId(1857, 6) };
            host.Services.Add(DialogService.Rumors);
            DialogConversation convo = Open(host, "r:$0,1002");
            Assert.IsTrue(convo.Pick(convo.Options()[0]));
            Assert.AreEqual("rumor 1002", convo.NpcText);
            Assert.IsTrue(convo.Speech.IsNone);
        }

        [Test]
        public void Training_OffersSkills_Charges100_AndGrantsApprentice()
        {
            var host = new Host { Gold = 150 };
            host.Services.Add(DialogService.Training);
            DialogConversation convo = Open(host, "T: 3, 10");
            CollectionAssert.AreEqual(new[] { "pc 500" }, Texts(convo));

            PickText(convo, "pc 500");
            Assert.AreEqual("ncls 3000", convo.NpcText);
            CollectionAssert.AreEqual(new[] { "skill3", "skill10", "pc 800" }, Texts(convo));

            PickText(convo, "skill10");
            Assert.AreEqual("Cost 100.", convo.NpcText);
            CollectionAssert.AreEqual(new[] { "pc 1", "pc 100" }, Texts(convo));

            PickText(convo, "pc 1");
            Assert.AreEqual(50, host.Gold);
            CollectionAssert.AreEqual(new[] { 10 }, host.Trained);
            Assert.AreEqual("ncls 6000", convo.NpcText);
            CollectionAssert.AreEqual(new[] { "pcls 1000" }, Texts(convo));

            Assert.That(PickText(convo, "pcls 1000"), Is.True);
            Assert.AreEqual("Back at ten.", convo.NpcText, "the thanks leads on to the option's own response");
        }

        [Test]
        public void Training_RefusesWhenTrainedOrUnskilledOrPoor()
        {
            var trained = new Host { TrainingTier = 1 };
            trained.Services.Add(DialogService.Training);
            DialogConversation convo = Open(trained, "t:3");
            PickText(convo, "pc 500");
            PickText(convo, "skill3");
            Assert.AreEqual("ncls 4000", convo.NpcText);
            CollectionAssert.AreEqual(new[] { "pc 600" }, Texts(convo));
            PickText(convo, "pc 600");
            Assert.AreEqual("Back at ten.", convo.NpcText);

            var unskilled = new Host { CanTrain = false };
            unskilled.Services.Add(DialogService.Training);
            convo = Open(unskilled, "t:3");
            PickText(convo, "pc 500");
            PickText(convo, "skill3");
            Assert.AreEqual("ncls 5000", convo.NpcText);

            var poor = new Host { Gold = 99 };
            poor.Services.Add(DialogService.Training);
            convo = Open(poor, "t:3");
            PickText(convo, "pc 500");
            PickText(convo, "skill3");
            PickText(convo, "pc 1");
            Assert.AreEqual("ncls 2000", convo.NpcText, "not enough money");
            Assert.AreEqual(99, poor.Gold);
            Assert.IsEmpty(poor.Trained);
            PickText(convo, "pc 600");
            Assert.AreEqual("Back at ten.", convo.NpcText);
        }

        [Test]
        public void Rumor_SkipsKnownAndQuelled_ChargesAndTells()
        {
            var host = new Host { Gold = 25 };
            host.Services.Add(DialogService.Rumors);
            host.KnownRumors.Add(1000);
            host.QuelledRumors.Add(1001);
            DialogConversation convo = Open(host, "R:($10, 1000-1002)");
            CollectionAssert.AreEqual(new[] { "pcls 2000" }, Texts(convo));

            PickText(convo, "pcls 2000");
            Assert.AreEqual("Cost 10.", convo.NpcText);
            PickText(convo, "pc 1");
            Assert.AreEqual("rumor 1002", convo.NpcText);
            Assert.AreEqual(15, host.Gold);
            Assert.That(host.KnownRumors.Contains(1002), Is.True);
            PickText(convo, "pcls 1000");
            Assert.AreEqual("Back at ten.", convo.NpcText);
        }

        [Test]
        public void Rumor_FreeIsToldAtOnce_AndNoneLeftSaysSo()
        {
            var host = new Host();
            host.Services.Add(DialogService.Rumors);
            DialogConversation convo = Open(host, "r:$0,7");
            PickText(convo, "pcls 2000");
            Assert.AreEqual("rumor 7", convo.NpcText);

            convo = Open(host, "r:$0,7"); // now known
            PickText(convo, "pcls 2000");
            Assert.AreEqual("ncls 7000", convo.NpcText);
            CollectionAssert.AreEqual(new[] { "pc 600" }, Texts(convo));
        }

        [Test]
        public void Insult_CostsTenReaction_AndEndsTheDialogWhenTakenBadly()
        {
            var calm = new Host { Reaction = 50 };
            DialogConversation convo = Open(calm, "I:");
            PickText(convo, "pcls 3000");
            Assert.AreEqual(40, calm.Reaction);
            Assert.AreEqual("Back at ten.", convo.NpcText);

            var touchy = new Host { Reaction = 30 };
            convo = Open(touchy, "i:");
            Assert.That(PickText(convo, "pcls 3000"), Is.False, "the insult is the end of it");
            Assert.AreEqual("nrce 1000", convo.NpcText, "the NPC still gets its last word");
            Assert.That(convo.FinalSay, Is.True);
            Assert.That(convo.Options(), Is.Empty);
            Assert.AreEqual(-1, convo.EndScriptLine);
        }

        [Test]
        public void Greeting_FollowsReactionAndAcquaintance()
        {
            Assert.AreEqual("ncls 10000", Open(new Host { Reaction = 50 }, "x", "G:").NpcText);
            Assert.AreEqual("ncls 13000", Open(new Host { Reaction = 50, Met = true }, "x", "G:").NpcText);
            Assert.AreEqual("ncls 8000", Open(new Host { Reaction = 101 }, "x", "g:").NpcText);
            Assert.AreEqual("ncls 12000", Open(new Host { Reaction = 70, Met = true }, "x", "g:").NpcText);
            Assert.AreEqual("nrce 2000", Open(new Host { Reaction = 30 }, "x", "g:").NpcText);
            Assert.AreEqual("nrce 5000", Open(new Host { Reaction = 0, Met = true }, "x", "g:").NpcText);
            CollectionAssert.AreEqual(new[] { "x" }, Texts(Open(new Host(), "x", "G:")), "options still follow a greeting");
        }

        [Test]
        public void Greeting_ReactsToThePcsState()
        {
            Assert.AreEqual("ncls 16000", Open(new Host { Armor = 0 }, "x", "g:").NpcText, "underwear");
            Assert.AreEqual("ncls 17000", Open(new Host { Armor = 7 }, "x", "g:").NpcText, "barbarian armour");
            Assert.AreEqual("npc 3000", Open(new Host { Surrendered = true }, "x", "g:").NpcText);
            Assert.AreEqual("nrce 6000", Open(new Host { SpellFlags = 0x80000 }, "x", "g:").NpcText, "shrunk");

            DialogConversation invisible = Open(new Host { SpellFlags = 0x1 }, "x", "g:");
            Assert.AreEqual("ncls 22000", invisible.NpcText);
            Assert.That(invisible.FinalSay, Is.True, "a non-wizard will not talk to an invisible PC");

            DialogConversation wizard = Open(new Host { SpellFlags = 0x1, Class = 2 }, "x", "g:");
            Assert.AreEqual("ncls 22000", wizard.NpcText);
            Assert.That(wizard.FinalSay, Is.False);
            CollectionAssert.AreEqual(new[] { "x" }, Texts(wizard));
        }

        [Test]
        public void Greeting_ChecksCanBeRedirectedSkippedOrMadeFinal()
        {
            DialogConversation redirected = Open(new Host(), "x", "G: 9 160");
            Assert.AreEqual("Line one-sixty.", redirected.NpcText);
            CollectionAssert.AreEqual(new[] { "Fine." }, Texts(redirected));

            // "7 0" skips the underwear check, so the ordinary greeting is used.
            Assert.AreEqual("ncls 10000", Open(new Host { Armor = 0 }, "x", "g:7 0").NpcText);

            DialogConversation final = Open(new Host { SpellFlags = 0x20000 }, "x", "g:1 20, 4 fl 160");
            Assert.AreEqual("Line one-sixty.", final.NpcText);
            Assert.That(final.FinalSay, Is.True);
        }

        // sub_4132A0: the line of an NPC spoken to with no conversation coming of it.
        [Test]
        public void GenericGreeting_IsTheGreetingWithNoDialogBehindIt()
        {
            Assert.AreEqual("ncls 10000", DialogConversation.GenericGreeting(new Host { Reaction = 50 }, false));
            Assert.AreEqual("nrce 5000", DialogConversation.GenericGreeting(new Host { Reaction = 0, Met = true }, false));
            Assert.AreEqual("ncls 16000", DialogConversation.GenericGreeting(new Host { Armor = 0 }, false), "underwear");
            Assert.AreEqual("ncls 22000", DialogConversation.GenericGreeting(new Host { SpellFlags = 0x1 }, false), "invisible");
            Assert.AreEqual("ncls 18000", DialogConversation.GenericGreeting(new Host { BadAssociates = true }, false));
            Assert.AreEqual("", DialogConversation.GenericGreeting(null, false));
        }

        [Test]
        public void GenericGreeting_OfTheSpeakersFollower_LeavesOutCompanySpellsAndDress()
        {
            var host = new Host { Armor = 0, SpellFlags = 0x1 | 0x20000 | 0x80000, BadAssociates = true, Met = true };
            Assert.AreEqual("ncls 13000", DialogConversation.GenericGreeting(host, true));
            // Death and surrender are asked all the same.
            Assert.AreEqual("npc 1500", DialogConversation.GenericGreeting(new Host { Dead = true }, true));
            Assert.AreEqual("npc 3000", DialogConversation.GenericGreeting(new Host { Surrendered = true }, true));
        }

        [Test]
        public void BareCo_EndsOnTheNpcsLastWord_WhenTheAttackMadeItHostile()
        {
            // After ai_attack the hostility test of sub_413130 is asked for real: an NPC the attack has
            // turned on the PC answers with race line 1000 (end reason 4); one it has not — a follower, a
            // WILL_KOS veto — goes on to the reply's own response.
            const string dlg = "{1}{Hello.}{}{}{}{0}{}\n{2}{Have at you!}{}{1}{}{5}{co}\n{5}{Still friends.}{}{}{}{0}{}\n";
            var angry = new Host { HostileOnceAttacked = true };
            var convo = new DialogConversation(DlgReader.Read(DialogFormatTests.Latin1(dlg)), 1, 20, angry);
            Assert.That(convo.Pick(convo.Options()[0]), Is.False);
            Assert.That(convo.FinalSay, Is.True);
            Assert.AreEqual("nrce 1000", convo.NpcText);
            Assert.AreEqual(1, angry.Fights);

            var loyal = new Host();
            convo = new DialogConversation(DlgReader.Read(DialogFormatTests.Latin1(dlg)), 1, 20, loyal);
            Assert.That(convo.Pick(convo.Options()[0]), Is.True);
            Assert.AreEqual(5, convo.CurrentLine);
            Assert.AreEqual(1, loyal.Fights);
        }

        [Test]
        public void HostileNpc_OnlyInsultsAndEnds()
        {
            DialogConversation convo = Open(new Host { Hostile = true }, "x");
            Assert.AreEqual("nrce 1000", convo.NpcText);
            Assert.That(convo.FinalSay, Is.True);
        }

        [Test]
        public void Directions_ListsUnknownAreas_AndDescribesTheWay()
        {
            var host = new Host { Gold = 10, Leagues = 50, Rotation = 3 };
            host.Services.Add(DialogService.Directions);
            host.KnownAreas.Add(6);
            DialogConversation convo = Open(host, "D:$5, 6, 7");
            PickText(convo, "pc 1300");
            Assert.AreEqual("npc 100", convo.NpcText);
            CollectionAssert.AreEqual(new[] { "area7", "pc 800" }, Texts(convo));

            PickText(convo, "area7");
            Assert.AreEqual("Cost 5.", convo.NpcText);
            PickText(convo, "pc 1");
            Assert.AreEqual("npc 330", convo.NpcText, "medium distance (300) + 10 × rotation");
            Assert.AreEqual(5, host.Gold);
            Assert.That(host.KnownAreas.Contains(7), Is.False, "directions do not mark the map");

            var allKnown = new Host();
            allKnown.Services.Add(DialogService.Directions);
            allKnown.KnownAreas.Add(6);
            CollectionAssert.AreEqual(new[] { "pc 400" }, Texts(Open(allKnown, "d:$0,6")), "nothing to ask about → option dropped");
        }

        [Test]
        public void MarkArea_IsFreeForAFollower_AndRevealsTheArea()
        {
            var host = new Host { Leagues = 12, Rotation = 2, Following = true };
            host.Services.Add(DialogService.MarkArea);
            DialogConversation convo = Open(host, "x:$50,7");
            PickText(convo, "pc 1400");
            Assert.AreEqual("npc 500", convo.NpcText);
            PickText(convo, "area7");
            Assert.AreEqual("npc 720 12 leagues", convo.NpcText);
            Assert.That(host.KnownAreas.Contains(7), Is.True);
            Assert.AreEqual(0, host.Paid);
        }

        [Test]
        public void Directions_PageThroughMoreThanFourAreas()
        {
            var host = new Host();
            host.Services.Add(DialogService.Directions);
            DialogConversation convo = Open(host, "d:$0,1-6");
            PickText(convo, "pc 1300");
            CollectionAssert.AreEqual(new[] { "area1", "area2", "area3", "area4", "pc 600" }, Texts(convo));
            PickText(convo, "pc 600");
            CollectionAssert.AreEqual(new[] { "area5", "area6", "pc 800" }, Texts(convo));
        }

        [Test]
        public void Story_AsksByStoryState_AndTheNpcAnswers()
        {
            var host = new Host { Story = 4 };
            DialogConversation convo = Open(host, "C:");
            PickText(convo, "pc 1704");
            Assert.AreEqual("story 4", convo.NpcText);
            PickText(convo, "pcls 1000");
            Assert.AreEqual("Back at ten.", convo.NpcText);
        }

        [Test]
        public void ClassLine_QuestRedirect_AndWorldMap()
        {
            CollectionAssert.AreEqual(new[] { "pcls 1000" }, Texts(Open(new Host(), "A:")));

            var quest = new Host { QuestLine = 11 };
            CollectionAssert.AreEqual(new[] { "Leave." }, Texts(Open(quest, "Q:1000")));
            CollectionAssert.AreEqual(new[] { "pc 400" }, Texts(Open(new Host(), "q:1000")), "no line for this state → dropped");

            var traveller = new Host();
            traveller.Services.Add(DialogService.WorldMap);
            DialogConversation convo = Open(traveller, "L:");
            Assert.That(PickText(convo, "pc 2300"), Is.False);
            Assert.AreEqual(DialogPostAction.WorldMap, convo.PostAction);
            Assert.AreEqual(-1, convo.EndScriptLine);
        }

        [Test]
        public void NpcMoneyLine_AsksOutright()
        {
            var host = new Host { Gold = 40 };
            string dlg = "{1}{m:$30,10}{}{}{}{20}{}\n{10}{Paid.}{}{}{}{0}{}\n{20}{Declined.}{}{}{}{0}{}\n";
            var convo = new DialogConversation(DlgReader.Read(DialogFormatTests.Latin1(dlg)), 1, 20, host);
            Assert.AreEqual("Cost 30.", convo.NpcText);
            PickText(convo, "pc 100");
            Assert.AreEqual("Declined.", convo.NpcText);

            convo = new DialogConversation(DlgReader.Read(DialogFormatTests.Latin1(dlg)), 1, 20, host);
            PickText(convo, "pc 1");
            Assert.AreEqual("Paid.", convo.NpcText);
            Assert.AreEqual(10, host.Gold);
        }

        [Test]
        public void Healing_MenuFollowsTheNpcsWhiteNecromancy()
        {
            var host = new Host { WhiteNecromancy = 3, Gold = 500 };
            host.Services.Add(DialogService.Healing);
            DialogConversation convo = Open(host, "H:");
            PickText(convo, "pc 700");
            Assert.AreEqual("ncls 14000", convo.NpcText);
            CollectionAssert.AreEqual(new[] { "pc 1100", "pc 1200", "pc 800" }, Texts(convo));

            PickText(convo, "pc 1100");
            CollectionAssert.AreEqual(new[] { "[spell60 Spell]", "[spell62 Spell]", "pc 800" }, Texts(convo));
            PickText(convo, "[spell62 Spell]");
            Assert.AreEqual("Cost 100.", convo.NpcText);
            PickText(convo, "pc 1");
            CollectionAssert.AreEqual(new[] { 62 }, host.Cast);
            Assert.AreEqual("ncls 15000", convo.NpcText);
            PickText(convo, "pcls 1000");
            Assert.AreEqual("Back at ten.", convo.NpcText);
        }

        [Test]
        public void Healing_SkillOptionNeedsTheSkillService_AndAFollowerWorksForFree()
        {
            var host = new Host { CanUseSkill = true, Following = true };
            host.Services.Add(DialogService.Healing);
            host.Services.Add(DialogService.SkillUse);
            DialogConversation convo = Open(host, "h:");
            PickText(convo, "pc 1600".Replace("1600", "700"));
            CollectionAssert.AreEqual(new[] { "[skill10 Skill]", "pc 800" }, Texts(convo));
            PickText(convo, "[skill10 Skill]");
            CollectionAssert.AreEqual(new[] { 10 }, host.SkillsUsed);
            Assert.AreEqual("ncls 15000", convo.NpcText);
            Assert.AreEqual(0, host.Paid);
        }

        [Test]
        public void UseSkillOption_IsDroppedWhenTheNpcCannot()
        {
            var host = new Host();
            host.Services.Add(DialogService.SkillUse);
            CollectionAssert.AreEqual(new[] { "pc 400" }, Texts(Open(host, "U: 12")));
            host.CanUseSkill = true;
            host.Gold = 30;
            DialogConversation convo = Open(host, "U: 12");
            PickText(convo, "[skill12 Skill]");
            Assert.AreEqual("Cost 30.", convo.NpcText);
            PickText(convo, "pc 1");
            CollectionAssert.AreEqual(new[] { 12 }, host.SkillsUsed);
        }

        [Test]
        public void Newspapers_TodayHeadlineOlderIssuesAndPurchase()
        {
            var host = new Host { Gold = 5 };
            host.Services.Add(DialogService.Newspapers);
            host.Slots[4] = 5001;
            host.Slots[1] = 5000;
            DialogConversation convo = Open(host, "P:");
            PickText(convo, "pc 1900");
            Assert.AreEqual("npc 4200", convo.NpcText);
            CollectionAssert.AreEqual(new[] { "pc 2200", "pc 2000", "pc 2100", "pc 800" }, Texts(convo));

            PickText(convo, "pc 2000");
            Assert.AreEqual("Headline 5001. npc 4300", convo.NpcText);
            PickText(convo, "pc 1");
            Assert.AreEqual("Cost 2.", convo.NpcText);
            PickText(convo, "pc 1");
            CollectionAssert.AreEqual(new[] { 5001 }, host.NewspapersGiven);
            Assert.AreEqual(3, host.Gold);

            convo = Open(host, "P:");
            PickText(convo, "pc 1900");
            PickText(convo, "pc 2100");
            Assert.AreEqual("npc 4500", convo.NpcText);
            CollectionAssert.AreEqual(new[] { "Headline 5000", "pc 800" }, Texts(convo));
        }

        [Test]
        public void ParseParams_ReadsListsAndRanges()
        {
            CollectionAssert.AreEqual(new[] { 3, 10 }, DialogConversation.ParseParams(" 3, 10"));
            CollectionAssert.AreEqual(new[] { 1175, 1176, 1177, 9 }, DialogConversation.ParseParams("1175-1177,9"));
            Assert.AreEqual(100, DialogConversation.ParseParams("1-500").Count);
        }
    }
}
