using Arcanum.Formats.Quest;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>
    /// Quest state in the save profile: the raw records with their times, the global quest states and the
    /// logbook highlight survive a write and a read; a profile from before the global states is migrated.
    /// </summary>
    public sealed class QuestSaveTests
    {
        private const int Mentioned = (int)QuestState.Mentioned;
        private const int Accepted = (int)QuestState.Accepted;
        private const int Achieved = (int)QuestState.Achieved;
        private const int Completed = (int)QuestState.Completed;
        private const int Botched = (int)QuestState.Botched;

        private static PlayerCharacter Pc() => new PlayerCharacter(null, CritterStats.Default());
        private static T Json<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));

        [Test]
        public void KillRecordsUseSignedExtremesAndReplaceTies()
        {
            var book = new Logbook();
            book.AddKill("Neutral", 5, 0, 0);
            Assert.IsNull(book.MostMagical.Name);
            Assert.IsNull(book.MostTechnical.Name);
            Assert.IsNull(book.MostGood.Name);
            Assert.IsNull(book.MostEvil.Name);
            book.AddKill("Mage", 6, -80, 65);
            book.AddKill("Smith", 2, 75, -55);
            book.AddKill("Other", 6, 75, -20);
            Assert.AreEqual("Other", book.Strongest.Name);
            Assert.AreEqual("Smith", book.Weakest.Name);
            Assert.AreEqual("Other", book.MostGood.Name);
            Assert.AreEqual("Mage", book.MostEvil.Name);
            Assert.AreEqual("Smith", book.MostTechnical.Name);
            Assert.AreEqual("Mage", book.MostMagical.Name);
        }

        [Test]
        public void CombatHistoryIsIsolatedFromLiveChangesAndLegacyProfiles()
        {
            PlayerCharacter pc = Pc();
            pc.Story.Logbook.AddKill("Mage", 5, -12, 30);
            pc.Story.Logbook.AddInjury(new LogbookInjury(InjuryKind.Leg, "Mage"));
            var save = new PlayerSaveData();
            PlayerSaveMapper.Capture(pc, save);
            var copy = save.Clone();
            save.Logbook.AddInjury(new LogbookInjury(InjuryKind.Arm, "Smith"));
            pc.Story.Logbook.AddKill("Other", 6, 75, -20);
            PlayerSaveMapper.Apply(Json(copy), pc);
            Logbook loaded = pc.Story.Logbook;
            Assert.AreEqual(1, loaded.TotalKills);
            Assert.AreEqual("Mage", loaded.MostEvil.Name);
            Assert.AreEqual(30, loaded.MostMagical.Value);
            Assert.AreEqual(1, loaded.Injuries.Count);
            Assert.AreEqual(InjuryKind.Leg, loaded.Injuries[0].Kind);
            Assert.AreEqual("Mage", loaded.Injuries[0].Attacker);
            PlayerSaveMapper.Apply(new PlayerSaveData(), pc);
            Assert.AreEqual(0, pc.Story.Logbook.TotalKills);
            Assert.IsEmpty(pc.Story.Logbook.Injuries);
        }

        // intgame_save (0x54A1A0) writes the art of the primary buttons: a light that is on comes back on.
        [Test]
        public void ButtonLightsSurviveCloningAndJson()
        {
            PlayerCharacter pc = Pc();
            pc.Story.MarkAreaKnown(12);
            pc.Story.CharacterButtonLit = true;
            pc.Story.InventoryButtonLit = true;
            var saved = new PlayerSaveData();
            PlayerSaveMapper.Capture(pc, saved);
            PlayerCharacter loaded = Pc();
            PlayerSaveMapper.Apply(Json(saved.Clone()), loaded);
            Assert.IsTrue(loaded.Story.MapButtonLit);
            Assert.IsTrue(loaded.Story.CharacterButtonLit);
            Assert.IsTrue(loaded.Story.InventoryButtonLit);

            pc.Story.MapButtonLit = pc.Story.CharacterButtonLit = pc.Story.InventoryButtonLit = false;
            PlayerSaveMapper.Capture(pc, saved);
            PlayerSaveMapper.Apply(Json(saved), loaded);
            Assert.IsFalse(loaded.Story.MapButtonLit, "a known area does not light the map button again on load");
            Assert.IsFalse(loaded.Story.CharacterButtonLit);
            Assert.IsFalse(loaded.Story.InventoryButtonLit);
        }

        // rumor_get_logbook_data (0x4C5A40): the ids upwards, then the runtime's unstable sort by time alone.
        [Test]
        public void RumorsOfOneTimeComeOutAsTheRetailSortLeavesThem()
        {
            CharacterStory story = Pc().Story;
            long time = 50;
            story.BindQuestWorld(null, () => time);
            story.SetRumorKnown(1040);
            story.SetRumorKnown(1010);
            Assert.AreEqual(new[] { 1040, 1010 }, story.JournalRumors(), "two of one time: the higher id first");
            story.SetRumorKnown(1025);
            Assert.AreEqual(new[] { 1025, 1040, 1010 }, story.JournalRumors());
            time = 20;
            story.SetRumorKnown(1099);
            Assert.AreEqual(new[] { 1099, 1040, 1025, 1010 }, story.JournalRumors());
        }

        [Test]
        public void FirstReceiptAndReacquisitionOrderSurviveCloningAndJson()
        {
            PlayerCharacter pc = Pc();
            CharacterStory story = pc.Story;
            long time = 30;
            story.BindQuestWorld(null, () => time);
            story.SetRumorKnown(1001);
            Assert.IsFalse(story.LogbookUnread);
            story.AddReputation(7);
            story.AddReputation(9);
            time = 10;
            story.SetRumorKnown(1003);
            story.SetRumorKnown(1002);
            story.SetRumorKnown(1001);
            story.AddReputation(9);
            story.RemoveReputation(7);
            story.AddReputation(7);
            var saved = new PlayerSaveData();
            PlayerSaveMapper.Capture(pc, saved);
            var copy = saved.Clone();
            saved.RumorTimes[0] = saved.ReputationTimes[0] = 100;
            PlayerCharacter loaded = Pc();
            PlayerSaveMapper.Apply(Json(copy), loaded);
            Assert.AreEqual(new[] { 9, 7 }, loaded.Story.Reputations);
            Assert.AreEqual(30, loaded.Story.ReputationTime(9));
            Assert.AreEqual(10, loaded.Story.ReputationTime(7));
            Assert.AreEqual(new[] { 1002, 1003, 1001 }, loaded.Story.JournalRumors());
            Assert.AreEqual(30, loaded.Story.RumorTime(1001));
        }

        [Test]
        public void LegacyJournalEntriesNeverAcquireTheLoadTime()
        {
            PlayerCharacter pc = Pc();
            pc.Story.BindQuestWorld(null, () => 777);
            PlayerSaveMapper.Apply(new PlayerSaveData
            {
                Reputations = new[] { 5 },
                Rumors = new[] { 1001, 1003 },
                RumorTimes = new long[] { 5 },
            }, pc);
            Assert.IsTrue(pc.Story.HasReputation(5));
            Assert.IsTrue(pc.Story.RumorKnown(1003));
            Assert.Zero(pc.Story.ReputationTime(5));
            Assert.Zero(pc.Story.RumorTime(1003));
            Assert.AreEqual(5, pc.Story.RumorTime(1001));
            Assert.IsFalse(pc.Story.LogbookUnread);
        }

        [Test]
        public void RecordsTimesAndGlobalStatesSurviveTheSave()
        {
            long now = 0;
            PlayerCharacter source = Pc();
            source.Story.BindQuestWorld(null, () => now);
            now = 100;
            source.Story.SetQuest(1001, Accepted);
            now = 200;
            source.Story.SetQuest(1002, Achieved);
            now = 300;
            source.Story.SetQuest(1002, Botched);
            source.Story.GlobalQuests.Set(1003, Completed); // settled by a script; the PC never heard of it
            source.Story.LogbookUnread = true;

            var saved = new PlayerSaveData();
            PlayerSaveMapper.Capture(source, saved);
            PlayerCharacter target = Pc();
            PlayerSaveMapper.Apply(Json(saved), target);

            CharacterStory story = target.Story;
            Assert.That(story.Quest(1001), Is.EqualTo(Accepted));
            Assert.That(story.QuestJournal.Time(1001), Is.EqualTo(100));
            Assert.That(story.QuestJournal.Raw(1002), Is.EqualTo(Achieved | QuestLog.BotchedModifier));
            Assert.That(story.QuestJournal.Time(1002), Is.EqualTo(300));
            Assert.That(story.GlobalQuests.Get(1001), Is.EqualTo(Accepted));
            Assert.That(story.GlobalQuests.Get(1002), Is.EqualTo(Botched));
            Assert.That(story.GlobalQuests.Get(1003), Is.EqualTo(Completed));
            Assert.That(story.Quest(1003), Is.EqualTo((int)QuestState.Unknown));
            Assert.That(story.LogbookUnread, Is.True);
        }

        [Test]
        public void RestoringASaveFiresNoQuestChange()
        {
            var saved = new PlayerSaveData();
            saved.Quests[1001] = Completed;
            saved.QuestGlobal[1001] = Completed;

            PlayerCharacter target = Pc();
            int changes = 0;
            target.Story.QuestChanged += (num, change, npc) => changes++;
            PlayerSaveMapper.Apply(Json(saved), target);

            Assert.That(target.Story.Quest(1001), Is.EqualTo(Completed));
            Assert.That(changes, Is.EqualTo(0), "a loaded quest must not pay its XP again");
        }

        [Test]
        public void ProfileFromBeforeTheGlobalStatesIsMigrated()
        {
            // The old shape: one number per quest, a botched quest as the plain state 6, nothing else.
            PlayerSaveData legacy = JsonConvert.DeserializeObject<PlayerSaveData>(
                "{\"quests\":{\"1001\":2,\"1002\":6,\"1003\":4,\"1004\":1}}");
            Assert.That(legacy.HasQuestGlobal, Is.False);

            PlayerCharacter target = Pc();
            PlayerSaveMapper.Apply(legacy, target);
            CharacterStory story = target.Story;

            Assert.That(story.Quest(1001), Is.EqualTo(Accepted));
            Assert.That(story.GlobalQuests.Get(1001), Is.EqualTo(Accepted));

            // The state the quest was botched in is lost: it comes back botched while unknown.
            Assert.That(story.Quest(1002), Is.EqualTo(Botched));
            Assert.That(story.QuestJournal.Raw(1002), Is.EqualTo(QuestLog.BotchedModifier));
            Assert.That(story.GlobalQuests.Get(1002), Is.EqualTo(Botched));

            Assert.That(story.Quest(1003), Is.EqualTo(Completed));
            Assert.That(story.GlobalQuests.Get(1003), Is.EqualTo(Completed));

            Assert.That(story.QuestJournal.LogbookEntries().ConvertAll(e => e.Num), Is.EqualTo(new[] { 1003, 1004, 1001 }),
                "no times: the order the engine's sort leaves three equal entries in, the hidden botch left out");
            Assert.That(story.QuestJournal.Time(1004), Is.EqualTo(0));
            Assert.That(story.Quest(1004), Is.EqualTo(Mentioned));

            // Saved again, the profile has the new shape and reads back the same.
            var saved = new PlayerSaveData();
            PlayerSaveMapper.Capture(target, saved);
            PlayerSaveData reread = Json(saved);
            Assert.That(reread.HasQuestGlobal, Is.True);
            Assert.That(reread.Quests[1002], Is.EqualTo(QuestLog.BotchedModifier));
            Assert.That(reread.QuestGlobal[1002], Is.EqualTo(Botched));
        }
    }
}
