using NUnit.Framework;
using Arcanum.Runtime.Character;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the newspaper queue against newspaper.c: enqueue (0x4BF140), the daily rotation
    /// (0x4BF2C0) and the random generic issue (0x4BF330).</summary>
    public class NewspaperQueueTests
    {
        [Test]
        public void Reset_NoPastPapers_GenericToday()
        {
            var q = new NewspaperQueue();
            for (int slot = 0; slot < 4; slot++) Assert.AreEqual(-1, q.Get(slot));
            Assert.AreEqual(5000, q.Get(NewspaperQueue.CurrentIndex));
            Assert.AreEqual(5, q.Count);
        }

        [Test]
        public void Rotate_GenericToday_VanishesAndTomorrowBecomesToday()
        {
            var q = new NewspaperQueue();
            q.Enqueue(1040, false);
            q.Rotate(() => 5030);
            Assert.AreEqual(1040, q.Current);
            Assert.AreEqual(-1, q.Get(3)); // a generic issue is never archived
            Assert.AreEqual(5, q.Count);
        }

        [Test]
        public void Rotate_StoryToday_MovesIntoTheOlderIssues()
        {
            var q = new NewspaperQueue();
            q.Enqueue(1040, false);
            q.Enqueue(1050, false);
            q.Rotate(() => 5030); // today = 1040
            q.Rotate(() => 5030); // 1040 archived, today = 1050
            Assert.AreEqual(1040, q.Get(3));
            Assert.AreEqual(1050, q.Current);
            q.Rotate(() => 5030); // nothing queued: both archived, a generic issue today
            Assert.AreEqual(1040, q.Get(2));
            Assert.AreEqual(1050, q.Get(3));
            Assert.AreEqual(5030, q.Current);
        }

        [Test]
        public void Rotate_OldestStoryPaperFallsOff()
        {
            var q = new NewspaperQueue();
            for (int n = 1040; n <= 1080; n += 10) q.Enqueue(n, false);
            for (int day = 0; day < 6; day++) q.Rotate(() => 5000);
            // Five story papers went through "today"; only the last four are kept.
            Assert.AreEqual(1050, q.Get(0));
            Assert.AreEqual(1080, q.Get(3));
            Assert.AreEqual(5000, q.Current);
        }

        [Test]
        public void Enqueue_PriorityBecomesTomorrow_StoryPapersAreNotRepeated()
        {
            var q = new NewspaperQueue();
            q.Enqueue(1040, false);
            q.Enqueue(1050, true);
            q.Enqueue(1040, false); // already queued
            Assert.AreEqual(1050, q.Get(5));
            Assert.AreEqual(1040, q.Get(6));
            Assert.AreEqual(7, q.Count);

            // The duplicate scan covers stale slots past the end too (the engine scans all 25).
            q.Rotate(() => 5000);
            q.Rotate(() => 5000); // 1050 archived, today = 1040; slot 5 still holds a stale 1040
            q.Rotate(() => 5000); // 1040 archived
            q.Enqueue(1050, false);
            Assert.AreEqual(5, q.Count);
        }

        [Test]
        public void PickRandomGeneric_CountsConsecutiveHeadlines()
        {
            // Headlines exist for 5000..5040: five issues to choose from.
            var seen = new System.Collections.Generic.HashSet<int>();
            var rng = new System.Random(7);
            for (int i = 0; i < 200; i++)
                seen.Add(NewspaperQueue.PickRandomGeneric(num => num <= 5040, rng));
            CollectionAssert.AreEquivalent(new[] { 5000, 5010, 5020, 5030, 5040 }, seen);
            // No table at all: only 5000.
            Assert.AreEqual(5000, NewspaperQueue.PickRandomGeneric(null, rng));
        }
    }
}
