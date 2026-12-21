using System.Collections.Generic;
using Arcanum.Runtime.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The delayed-script-call queue (engine TIMEEVENT_TYPE_SCRIPT slice) — ordering, retry
    /// semantics, single-node removal, save round-trip.</summary>
    public sealed class ScriptTimeEventsTests
    {
        [Test]
        public void PumpFiresDueEntriesInTimeOrder()
        {
            var q = new ScriptTimeEvents();
            q.Schedule(3000, 30, 0, null, "C");
            q.Schedule(1000, 10, 0, null, "A");
            q.Schedule(2000, 20, 0, null, "B");
            q.Schedule(9000, 90, 0, null, "later");

            var fired = new List<int>();
            q.Pump(5000, e => { fired.Add(e.ScriptNum); return true; });

            Assert.That(fired, Is.EqualTo(new[] { 10, 20, 30 })); // sorted, the 9000 one stays
            Assert.That(q.Pending, Has.Count.EqualTo(1));
            Assert.That(q.Pending[0].ScriptNum, Is.EqualTo(90));
        }

        [Test]
        public void UnresolvableEntryStaysQueuedAndRetries()
        {
            var q = new ScriptTimeEvents();
            q.Schedule(1000, 10, 0, "GHOST", null);

            int attempts = 0;
            q.Pump(2000, e => { attempts++; return false; }); // object not materialized — keep
            Assert.That(q.Pending, Has.Count.EqualTo(1));

            q.Pump(3000, e => { attempts++; return true; });  // resolved now — fires and leaves
            Assert.That(attempts, Is.EqualTo(2));
            Assert.That(q.Pending, Is.Empty);
        }

        [Test]
        public void RemoveFirstMatchesScriptAndAttacheeOnly()
        {
            var q = new ScriptTimeEvents();
            q.Schedule(1000, 10, 0, null, "NPC");
            q.Schedule(2000, 10, 0, null, "NPC"); // second matching node survives (engine clears ONE)
            q.Schedule(3000, 10, 0, null, "OTHER");

            Assert.That(q.RemoveFirst(10, "NPC"), Is.True);
            Assert.That(q.Pending, Has.Count.EqualTo(2));
            Assert.That(q.Pending[0].FireAtMs, Is.EqualTo(2000));
            Assert.That(q.RemoveFirst(99, "NPC"), Is.False); // no such script
        }

        [Test]
        public void EqualDeadlinesKeepNewestFirstThroughRetriesAndRestore()
        {
            var q = new ScriptTimeEvents();
            q.Schedule(10, 1, 0, "A", "B");
            q.Schedule(10, 2, 0, "A", "B");
            q.Pump(10, _ => false);
            var restored = new ScriptTimeEvents();
            restored.Restore(q.Pending);
            restored.Schedule(10, 3, 0, "A", "B");
            var fired = new List<int>();
            restored.Pump(10, e => { fired.Add(e.ScriptNum); return true; });
            Assert.That(fired, Is.EqualTo(new[] { 3, 2, 1 }));
        }

        [Test]
        public void OnlyTwoTravellersCarryACallAcrossMaps()
        {
            var q = new ScriptTimeEvents();
            q.Schedule(1, 1, 0, "PC", null);
            q.Schedule(2, 2, 0, "NPC", "PC");
            q.Schedule(3, 3, 0, "PC", "PC");
            q.ChangeMap("A", "B", id => id == "PC");
            Assert.IsFalse(q.RemoveFirst(1, null));
            var fired = new List<int>();
            q.Pump(5, e => { fired.Add(e.ScriptNum); return true; });
            Assert.That(fired, Is.EqualTo(new[] { 3 }));
            q.ChangeMap("B", "a", _ => false);
            q.Pump(6, e => { fired.Add(e.ScriptNum); return true; });
            Assert.That(fired, Is.EqualTo(new[] { 3, 1, 2 }));
        }

        [Test]
        public void DestructionCancelsBothRolesEvenDuringDispatch()
        {
            var q = new ScriptTimeEvents();
            q.Schedule(1, 1, 0, null, null);
            q.Schedule(2, 2, 0, "NPC", null);
            q.Schedule(3, 3, 0, null, "NPC");
            q.Pump(5, e =>
            {
                Assert.AreEqual(1, e.ScriptNum);
                q.RemoveObject("NPC");
                return true;
            });
            Assert.IsEmpty(q.Pending);
        }

        [Test]
        public void RestoreRebuildsSortedQueue()
        {
            var q = new ScriptTimeEvents();
            q.Restore(new[]
            {
                new ScriptTimeEvents.Entry { FireAtMs = 5000, ScriptNum = 50, Line = 2, AttacheeOid = "B" },
                new ScriptTimeEvents.Entry { FireAtMs = 1000, ScriptNum = 10, Line = 0, TriggererOid = "PLAYER" },
            });
            Assert.That(q.Pending, Has.Count.EqualTo(2));
            Assert.That(q.Pending[0].ScriptNum, Is.EqualTo(10)); // re-sorted on restore
            Assert.That(q.Pending[1].Line, Is.EqualTo(2));
        }

        [Test]
        public void EntryScheduledDuringPumpFiresNextPumpNotThisOne()
        {
            var q = new ScriptTimeEvents();
            q.Schedule(1000, 10, 0, null, null);

            var fired = new List<int>();
            q.Pump(2000, e =>
            {
                fired.Add(e.ScriptNum);
                if (e.ScriptNum == 10) q.Schedule(1500, 11, 0, null, null); // already "due" — but a same-pump
                return true;                                                // self-reschedule must not loop
            });
            Assert.That(fired, Is.EqualTo(new[] { 10 }));

            q.Pump(2000, e => { fired.Add(e.ScriptNum); return true; });
            Assert.That(fired, Is.EqualTo(new[] { 10, 11 }));
        }
    }
}
