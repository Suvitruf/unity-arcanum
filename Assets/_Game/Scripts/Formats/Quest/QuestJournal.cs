using System.Collections.Generic;

namespace Arcanum.Formats.Quest
{
    /// <summary>One quest's record on a PC (engine <c>PcQuestState</c>, quest.h): the raw state — a
    /// <see cref="QuestState"/> below <see cref="QuestState.Botched"/>, optionally OR'd with
    /// <see cref="QuestLog.BotchedModifier"/> — and the game time of its last change.</summary>
    public struct QuestRecord
    {
        public int State;
        public long Time;
    }

    /// <summary>What a quest state change did (engine <c>quest_state_set</c> + <c>quest_state_set_internal</c>,
    /// <c>quest_unbotch</c>). The journal only changes the records; the host applies the rest.</summary>
    public struct QuestSetResult
    {
        /// <summary>The PC's record was written (the request passed the engine's guards).</summary>
        public bool Changed;

        /// <summary>The state the PC is in after the call, as <c>quest_state_get</c> reports it.</summary>
        public int State;

        /// <summary>Pay the quest's XP. The engine pays as soon as Completed is requested, BEFORE the global
        /// state turns the request into OtherCompleted or Botched (quest.c:386) — so this can be set while
        /// <see cref="Completed"/> is not.</summary>
        public bool PayXp;

        /// <summary>The final state is Completed: shift the alignment and give the NPC +10 reaction.</summary>
        public bool Completed;

        /// <summary>The final state is Accepted: raise the NPC's reaction to at least 41.</summary>
        public bool Accepted;

        /// <summary>Play the quest-complete sound.</summary>
        public bool CompleteSound;

        /// <summary>The PC knows the quest: highlight the logbook button.</summary>
        public bool Highlight;
    }

    /// <summary>A line of the logbook's quest page (engine <c>QuestLogbookEntry</c>).</summary>
    public readonly struct QuestLogEntry
    {
        public readonly int Num;
        public readonly long Time;
        public readonly QuestState State;

        public QuestLogEntry(int num, long time, QuestState state)
        {
            Num = num;
            Time = time;
            State = state;
        }
    }

    /// <summary>
    /// The global state of every quest (engine <c>quest_gstate</c>, quest.c:66). Only three values exist:
    /// Accepted — the default, even when nobody has taken the quest — Completed (some PC finished it) and
    /// Botched (nobody can finish it any more).
    /// </summary>
    public sealed class QuestGlobalStates
    {
        private const int Accepted = (int)QuestState.Accepted;
        private const int Completed = (int)QuestState.Completed;
        private const int Botched = (int)QuestState.Botched;

        private readonly Dictionary<int, int> _settled = new Dictionary<int, int>(); // quests no longer at the default

        /// <summary>Engine <c>quest_global_state_get</c>.</summary>
        public int Get(int num) => _settled.TryGetValue(num, out int state) ? state : Accepted;

        /// <summary>Engine <c>quest_global_state_set</c>: a settled quest stays as it is, and only Completed
        /// and Botched are ever stored — any other request does nothing. Returns the state it reports.</summary>
        public int Set(int num, int state)
        {
            int old = Get(num);
            if (old == Completed || old == Botched) return old;
            if (state != Completed && state != Botched) return Accepted;
            _settled[num] = state;
            return state;
        }

        /// <summary>Writes a state with no rules — the journal's own transitions and a loaded save.</summary>
        public void Restore(int num, int state)
        {
            if (state == Completed || state == Botched) _settled[num] = state;
            else _settled.Remove(num);
        }

        /// <summary>Engine <c>quest_reset</c>: every quest back to the default.</summary>
        public void Reset() => _settled.Clear();

        /// <summary>The quests that are completed or botched (num → state), for the save.</summary>
        public IEnumerable<KeyValuePair<int, int>> Settled => _settled;
    }

    /// <summary>
    /// A PC's quest records and the engine's rules for changing them (quest.c <c>quest_state_get</c>,
    /// <c>quest_state_set</c>, <c>quest_state_set_internal</c>, <c>quest_unbotch</c>,
    /// <c>quest_get_logbook_data</c>). Holds no world: the caller passes the global states and the game time,
    /// and applies what the returned <see cref="QuestSetResult"/> asks for.
    /// </summary>
    public sealed class QuestJournal
    {
        private const int Unknown = (int)QuestState.Unknown;
        private const int Accepted = (int)QuestState.Accepted;
        private const int Completed = (int)QuestState.Completed;
        private const int OtherCompleted = (int)QuestState.OtherCompleted;
        private const int Botched = (int)QuestState.Botched;

        private readonly Dictionary<int, QuestRecord> _records = new Dictionary<int, QuestRecord>();

        /// <summary>The stored state, botched modifier included.</summary>
        public int Raw(int num) => _records.TryGetValue(num, out QuestRecord record) ? record.State : Unknown;

        /// <summary>Engine <c>quest_state_get</c>: a botched quest reads as Botched whatever it was before.</summary>
        public int State(int num)
        {
            int raw = Raw(num);
            return QuestLog.IsBotched(raw) ? Botched : raw;
        }

        /// <summary>The game time of the quest's last change (0 = never).</summary>
        public long Time(int num) => _records.TryGetValue(num, out QuestRecord record) ? record.Time : 0L;

        /// <summary>All records (num → raw state + time), for the save.</summary>
        public IEnumerable<KeyValuePair<int, QuestRecord>> Records => _records;

        /// <summary>Engine <c>quest_state_set</c>: a completed or botched quest is locked, a quest never
        /// moves back, and Completed pays XP before the global state has its say.</summary>
        public QuestSetResult Set(int num, int state, QuestGlobalStates global, long now)
        {
            int old = State(num);
            var result = new QuestSetResult
            {
                State = old,
            };
            if (old == Completed || old == OtherCompleted || old == Botched) return result;
            if (old >= state) return result;

            result.PayXp = state == Completed;

            // quest_state_set_internal: the first PC to finish or botch a quest settles it for everybody;
            // after that every change turns into "completed by another" or a botch.
            int settled = global.Get(num);
            if (settled == Accepted)
            {
                if (state == Completed || state == OtherCompleted) global.Restore(num, Completed);
                else if (state == Botched) global.Restore(num, Botched);
            }
            else
            {
                state = settled == Completed ? OtherCompleted : Botched;
            }

            // A botch keeps the state the quest was in and only marks it.
            _records.TryGetValue(num, out QuestRecord record);
            record.State = state == Botched ? QuestLog.WithBotched(record.State) : state;
            record.Time = now;
            _records[num] = record;

            result.Changed = true;
            result.State = state;
            result.Completed = state == Completed;
            result.CompleteSound = result.Completed;
            result.Accepted = state == Accepted;
            result.Highlight = (int)QuestLog.StripBotched(record.State) != Unknown;
            return result;
        }

        /// <summary>Engine <c>quest_unbotch</c>: only a quest that is botched GLOBALLY can be restored. The
        /// global state returns to the default and the PC's record to the state it had before the botch.</summary>
        public QuestSetResult Unbotch(int num, QuestGlobalStates global, long now)
        {
            var result = new QuestSetResult
            {
                State = global.Get(num), // quest.c:486 — a quest that is not botched reports its global state
            };
            if (result.State != Botched) return result;

            global.Restore(num, Accepted);
            _records.TryGetValue(num, out QuestRecord record);
            record.State = (int)QuestLog.StripBotched(record.State);
            record.Time = now;
            _records[num] = record;

            result.Changed = true;
            result.State = record.State;
            result.CompleteSound = record.State == Completed;
            result.Highlight = record.State != Unknown;
            return result;
        }

        /// <summary>Engine <c>quest_get_logbook_data</c>: the quests the PC knows, oldest change first. A quest
        /// botched before the PC heard of it is not listed. The engine collects them by quest number and
        /// sorts by time alone with a sort that is not stable, so quests of one time come out in the order
        /// that routine leaves (<see cref="Text.RetailSort"/>) — two of them the higher number first.</summary>
        public List<QuestLogEntry> LogbookEntries()
        {
            var entries = new List<QuestLogEntry>();
            foreach (KeyValuePair<int, QuestRecord> kv in _records)
            {
                int raw = kv.Value.State;
                if ((int)QuestLog.StripBotched(raw) == Unknown) continue;
                QuestState state = QuestLog.IsBotched(raw) ? QuestState.Botched : (QuestState)raw;
                entries.Add(new QuestLogEntry(kv.Key, kv.Value.Time, state));
            }

            entries.Sort((a, b) => a.Num.CompareTo(b.Num)); // the engine's scan of its 2000 slots
            Text.RetailSort.Sort(entries, (a, b) => a.Time.CompareTo(b.Time));
            return entries;
        }

        /// <summary>Writes a record with no rules — a loaded save and the debug panel.</summary>
        public void Restore(int num, int rawState, long time)
        {
            _records[num] = new QuestRecord
            {
                State = rawState,
                Time = time,
            };
        }

        public void Forget(int num) => _records.Remove(num);

        public void Clear() => _records.Clear();
    }
}
