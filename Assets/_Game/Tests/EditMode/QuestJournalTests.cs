using System.Collections.Generic;
using Arcanum.Formats.Quest;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>
    /// The engine's quest state rules (quest.c <c>quest_state_set</c>, <c>quest_state_set_internal</c>,
    /// <c>quest_unbotch</c>, <c>quest_global_state_set</c>, <c>quest_get_logbook_data</c>) as ported by
    /// <see cref="QuestJournal"/> and <see cref="QuestGlobalStates"/>.
    /// </summary>
    public sealed class QuestJournalTests
    {
        private const int Unknown = (int)QuestState.Unknown;
        private const int Mentioned = (int)QuestState.Mentioned;
        private const int Accepted = (int)QuestState.Accepted;
        private const int Achieved = (int)QuestState.Achieved;
        private const int Completed = (int)QuestState.Completed;
        private const int OtherCompleted = (int)QuestState.OtherCompleted;
        private const int Botched = (int)QuestState.Botched;
        private const int Quest = 1113;

        [Test]
        public void QuestAdvancesAndNeverMovesBack()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();

            Assert.That(journal.Set(Quest, Accepted, global, 10).Changed, Is.True);
            Assert.That(journal.State(Quest), Is.EqualTo(Accepted));

            QuestSetResult lower = journal.Set(Quest, Mentioned, global, 20);
            Assert.That(lower.Changed, Is.False);
            Assert.That(lower.State, Is.EqualTo(Accepted));
            Assert.That(journal.Set(Quest, Accepted, global, 20).Changed, Is.False, "the same state is no change");
            Assert.That(journal.Time(Quest), Is.EqualTo(10), "a refused change leaves the stamp alone");
        }

        [Test]
        public void AcceptingAsksForTheReactionFloorAndTheHighlight()
        {
            QuestSetResult result = new QuestJournal().Set(Quest, Accepted, new QuestGlobalStates(), 0);
            Assert.That(result.Accepted, Is.True);
            Assert.That(result.Highlight, Is.True);
            Assert.That(result.PayXp, Is.False);
            Assert.That(result.Completed, Is.False);
            Assert.That(result.CompleteSound, Is.False);
        }

        [Test]
        public void CompletingPaysAndSettlesTheQuestForEverybody()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();
            journal.Set(Quest, Accepted, global, 0);

            QuestSetResult result = journal.Set(Quest, Completed, global, 5);
            Assert.That(result.PayXp, Is.True);
            Assert.That(result.Completed, Is.True);
            Assert.That(result.CompleteSound, Is.True);
            Assert.That(result.State, Is.EqualTo(Completed));
            Assert.That(global.Get(Quest), Is.EqualTo(Completed));
        }

        [Test]
        public void FinishedQuestIsLocked()
        {
            foreach (int final in new[] { Completed, OtherCompleted, Botched })
            {
                var journal = new QuestJournal();
                var global = new QuestGlobalStates();
                journal.Set(Quest, final, global, 0);
                Assert.That(journal.State(Quest), Is.EqualTo(final));
                Assert.That(journal.Set(Quest, Botched, global, 1).Changed, Is.False, $"after {final}");
                Assert.That(journal.Set(Quest, Completed, global, 1).PayXp, Is.False, $"after {final}");
            }
        }

        [Test]
        public void BotchKeepsTheStateTheQuestWasIn()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();
            journal.Set(Quest, Achieved, global, 0);

            QuestSetResult result = journal.Set(Quest, Botched, global, 3);
            Assert.That(result.State, Is.EqualTo(Botched));
            Assert.That(result.PayXp, Is.False);
            Assert.That(journal.Raw(Quest), Is.EqualTo(Achieved | QuestLog.BotchedModifier));
            Assert.That(journal.State(Quest), Is.EqualTo(Botched));
            Assert.That(global.Get(Quest), Is.EqualTo(Botched));
        }

        [Test]
        public void QuestBotchedBeforeThePcHeardOfItStaysOutOfTheLogbook()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();

            QuestSetResult result = journal.Set(Quest, Botched, global, 0);
            Assert.That(result.Changed, Is.True);
            Assert.That(result.Highlight, Is.False);
            Assert.That(journal.State(Quest), Is.EqualTo(Botched), "dialogs and scripts still read it as botched");
            Assert.That(journal.LogbookEntries(), Is.Empty);
        }

        [Test]
        public void GlobalBotchLeavesThePcRecordAloneUntilItsNextChange()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();
            journal.Set(Quest, Achieved, global, 0);

            global.Set(Quest, Botched); // SAT_SET_QUEST_GLOBAL_STATE: Mrs. Rolland dies
            Assert.That(journal.State(Quest), Is.EqualTo(Achieved), "the report line (qu 1113 3) is still offered");

            // Lying to the firearms master: "completed" is asked for, the XP is paid, the quest ends up botched.
            QuestSetResult result = journal.Set(Quest, Completed, global, 9);
            Assert.That(result.PayXp, Is.True);
            Assert.That(result.Completed, Is.False, "no alignment shift, no +10 reaction");
            Assert.That(result.CompleteSound, Is.False);
            Assert.That(result.State, Is.EqualTo(Botched));
            Assert.That(journal.Raw(Quest), Is.EqualTo(Achieved | QuestLog.BotchedModifier));
        }

        [Test]
        public void GloballyBotchedQuestBotchesAnyChangeEvenAMention()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();
            global.Set(Quest, Botched);

            QuestSetResult result = journal.Set(Quest, Mentioned, global, 0);
            Assert.That(result.State, Is.EqualTo(Botched));
            Assert.That(journal.Raw(Quest), Is.EqualTo(Unknown | QuestLog.BotchedModifier));
            Assert.That(journal.LogbookEntries(), Is.Empty);
        }

        [Test]
        public void GloballyCompletedQuestIsCompletedByAnother()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();
            global.Set(Quest, Completed);

            QuestSetResult accepted = journal.Set(Quest, Accepted, global, 0);
            Assert.That(accepted.State, Is.EqualTo(OtherCompleted));
            Assert.That(accepted.Accepted, Is.False, "the reaction floor needs a quest that really is accepted");
            Assert.That(journal.Set(Quest, Completed, global, 1).Changed, Is.False, "and that is final");
        }

        [Test]
        public void AskingForCompletedByAnotherSettlesTheQuestAsCompleted()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();

            QuestSetResult result = journal.Set(Quest, OtherCompleted, global, 0);
            Assert.That(result.State, Is.EqualTo(OtherCompleted));
            Assert.That(result.PayXp, Is.False);
            Assert.That(global.Get(Quest), Is.EqualTo(Completed));
        }

        [Test]
        public void UnbotchRestoresTheEarlierStateAndReopensTheQuest()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();
            journal.Set(Quest, Mentioned, global, 0);
            journal.Set(Quest, Botched, global, 1);

            QuestSetResult result = journal.Unbotch(Quest, global, 7);
            Assert.That(result.Changed, Is.True);
            Assert.That(result.State, Is.EqualTo(Mentioned));
            Assert.That(result.Highlight, Is.True);
            Assert.That(result.CompleteSound, Is.False);
            Assert.That(journal.Raw(Quest), Is.EqualTo(Mentioned));
            Assert.That(journal.Time(Quest), Is.EqualTo(7));
            Assert.That(global.Get(Quest), Is.EqualTo(Accepted));
            Assert.That(journal.Set(Quest, Completed, global, 8).Completed, Is.True, "and it can be finished now");
        }

        [Test]
        public void UnbotchNeedsAGlobalBotch()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();
            journal.Set(Quest, Accepted, global, 0);

            QuestSetResult result = journal.Unbotch(Quest, global, 5);
            Assert.That(result.Changed, Is.False);
            Assert.That(journal.Time(Quest), Is.EqualTo(0));
        }

        [Test]
        public void GlobalStateDefaultsToAcceptedAndStoresOnlyTheTwoEndings()
        {
            var global = new QuestGlobalStates();
            Assert.That(global.Get(Quest), Is.EqualTo(Accepted));

            Assert.That(global.Set(Quest, Achieved), Is.EqualTo(Accepted), "anything but 4 and 6 is ignored");
            Assert.That(global.Get(Quest), Is.EqualTo(Accepted));

            Assert.That(global.Set(Quest, Botched), Is.EqualTo(Botched));
            Assert.That(global.Set(Quest, Completed), Is.EqualTo(Botched), "a settled quest stays settled");
            Assert.That(global.Get(Quest), Is.EqualTo(Botched));

            global.Reset();
            Assert.That(global.Get(Quest), Is.EqualTo(Accepted));
        }

        [Test]
        public void LogbookListsKnownQuestsByTheTimeOfTheirLastChange()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();
            journal.Set(1001, Accepted, global, 10);
            journal.Set(1002, Mentioned, global, 20);
            journal.Set(1003, Accepted, global, 30);
            journal.Set(1001, Botched, global, 40); // restamped: moves to the end, listed as botched

            List<QuestLogEntry> entries = journal.LogbookEntries();
            Assert.That(entries.ConvertAll(e => e.Num), Is.EqualTo(new[] { 1002, 1003, 1001 }));
            Assert.That(entries[2].State, Is.EqualTo(QuestState.Botched));
            Assert.That(entries[2].Time, Is.EqualTo(40));
        }

        // quest_get_logbook_data sorts by time alone with the runtime's qsort (0x58A548): of two quests of
        // one time the higher number comes first, whatever order they were written in.
        [Test]
        public void QuestsOfOneTimeComeOutAsTheRetailSortLeavesThem()
        {
            var journal = new QuestJournal();
            var global = new QuestGlobalStates();
            journal.Set(1005, Accepted, global, 20);
            journal.Set(1002, Accepted, global, 20);
            journal.Set(1009, Mentioned, global, 10);

            Assert.That(journal.LogbookEntries().ConvertAll(e => e.Num), Is.EqualTo(new[] { 1009, 1005, 1002 }));

            journal.Set(1007, Mentioned, global, 20);
            Assert.That(journal.LogbookEntries().ConvertAll(e => e.Num), Is.EqualTo(new[] { 1009, 1007, 1005, 1002 }));
        }

        [Test]
        public void QuestWithNoMetadataPaysTheDefaultLevel()
        {
            var xp = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(1, "800"),
            };
            QuestLog log = QuestLog.FromMes(null, xpQuest: new Arcanum.Formats.Text.MesFile(xp));
            Assert.That(log.QuestXp(1500), Is.EqualTo(800), "quest_mod_load leaves every slot at level 1");
            Assert.That(log.QuestXp(10361), Is.EqualTo(0), "outside the quest range");
        }

        [Test]
        public void ShortMetadataRowLeavesTheMissingDialogLinesAtNone()
        {
            var rows = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(1000, "5 -10 100 101"),
            };
            QuestLog log = QuestLog.FromMes(null, gameQuest: new Arcanum.Formats.Text.MesFile(rows));
            Assert.That(log.DialogEntry(1000, QuestState.Mentioned), Is.EqualTo(101));
            Assert.That(log.DialogEntry(1000, QuestState.Accepted), Is.EqualTo(-1));
            Assert.That(log.DialogEntry(1000, QuestState.Botched, DialogBank.Dumb), Is.EqualTo(-1));
        }
    }
}
