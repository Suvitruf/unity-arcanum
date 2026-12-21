using System.Collections.Generic;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// DI singleton pointing at the <see cref="PlayerCharacter"/> this client controls. The single entry
    /// point the UI and dialog use — they go through <c>LocalPlayer.Character</c> regardless of how many
    /// players are in the instance. Set when the local PC spawns.
    /// </summary>
    public sealed class LocalPlayer
    {
        public PlayerCharacter Character { get; set; }
    }

    /// <summary>
    /// DI singleton for shared, non-player world state — global script flags (← <c>script_global_flag</c>).
    /// Server-authoritative in a networked instance. (Per-NPC "local" flags live on the NPC's WorldObject.)
    /// </summary>
    public sealed class GameState
    {
        private readonly Dictionary<int, int> _globalFlags = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _globalVars = new Dictionary<int, int>();
        private readonly HashSet<int> _quelledRumors = new HashSet<int>();

        /// <summary>The global story-state milestone (engine <c>script_story_state</c>); dialog/script `ss`.
        /// Only ever advances (engine <c>script_story_state_set</c>).</summary>
        public int StoryState { get; private set; }
        public void SetStoryState(int value) { if (value > StoryState) StoryState = value; }

        public int GlobalFlag(int index) => _globalFlags.TryGetValue(index, out int v) ? v : 0;
        public void SetGlobalFlag(int index, int value) => _globalFlags[index] = value;

        public int GlobalVar(int index) => _globalVars.TryGetValue(index, out int v) ? v : 0;
        public void SetGlobalVar(int index, int value) => _globalVars[index] = value;

        /// <summary>A rumor's quest is quelled/resolved (engine global <c>rumor_qstate</c>); the dialog <c>rq</c>
        /// / script <c>SCT_RUMOR_QUELLED</c> gate reads it, <c>SAT_QUELL_RUMOR</c> sets it.</summary>
        public bool RumorQuelled(int rumor) => _quelledRumors.Contains(rumor);
        public void SetRumorQuelled(int rumor) => _quelledRumors.Add(rumor);

        /// <summary>The global state of every quest (engine <c>quest_gstate</c>): scripts read and set it,
        /// and every PC quest change is checked against it.</summary>
        public Formats.Quest.QuestGlobalStates Quests { get; } = new Formats.Quest.QuestGlobalStates();

        /// <summary>The newspaper queue: scripts and the dialog <c>np</c> effect enqueue story papers, the
        /// world rotates it every game midnight, the newsboy dialog sells from it.</summary>
        public NewspaperQueue Newspapers { get; } = new NewspaperQueue();

        // Expose the dicts so the save layer can capture/apply global flags/vars (they drive quest/story gates).
        public IEnumerable<KeyValuePair<int, int>> GlobalFlags => _globalFlags;
        public IEnumerable<KeyValuePair<int, int>> GlobalVars => _globalVars;
        public IEnumerable<int> QuelledRumors => _quelledRumors;
    }

    /// <summary>
    /// The engine's 25-slot newspaper queue (newspaper.c): indexes 0–3 = past story papers (−1 = none),
    /// index 4 = today's issue, 5+ = future. Story-specific numbers (&lt; 5000) are de-duplicated; a
    /// priority enqueue becomes tomorrow's issue. <see cref="Rotate"/> is the engine's daily
    /// <c>rotate_newspapers</c>; the world calls it once per game midnight (the engine's
    /// <c>TIMEEVENT_TYPE_NEWSPAPERS</c>, first due at the first midnight of a new game, then every 24 h).
    /// </summary>
    public sealed class NewspaperQueue
    {
        public const int Size = 25;          // QUEUE_SIZE
        public const int CurrentIndex = 4;   // NEWSPAPER_CURRENT
        public const int GenericNum = 5000;  // GENERIC_NEWSPAPER_NUM — 5000 + 10·k generic issues

        public const int GenericStep = 10;   // generic issues are 5000, 5010, 5020, …

        private readonly int[] _queue = new int[Size];
        private int _count;

        /// <summary>The calendar day (<c>GameCalendar.Days</c>) the queue was last rotated for; −1 = not
        /// known yet (a new game, or a save from before rotation existed) — the world then starts counting
        /// from the current day. Stands in for the engine's saved pending time event.</summary>
        public int RotationDay { get; set; } = -1;

        public NewspaperQueue() => Reset();

        /// <summary>Today's paper number.</summary>
        public int Current => _queue[CurrentIndex];

        /// <summary>Engine <c>newspaper_get</c>: slots 0–3 are the older story papers (0 = oldest, −1 =
        /// none), 4 is today's issue.</summary>
        public int Get(int slot) => slot >= 0 && slot < Size ? _queue[slot] : -1;

        /// <summary>Engine <c>newspaper_reset</c>: no past papers, a generic issue today.</summary>
        public void Reset()
        {
            for (int i = 0; i < Size; i++) _queue[i] = i < CurrentIndex ? -1 : 0;
            _queue[CurrentIndex] = GenericNum;
            _count = CurrentIndex + 1;
            RotationDay = -1;
        }

        /// <summary>
        /// Engine <c>rotate_newspapers</c> (0x4BF2C0) — a day passes. A generic issue just vanishes and
        /// tomorrow's paper becomes today's; a story paper moves into the "older issues" slots (the
        /// oldest falls off). With nothing queued, today becomes <paramref name="pickGeneric"/>'s issue.
        /// The slot past the new end keeps its stale value, as in the engine (see <see cref="Enqueue"/>).
        /// </summary>
        public void Rotate(System.Func<int> pickGeneric)
        {
            int index = _queue[CurrentIndex] < GenericNum ? 0 : CurrentIndex;
            _count--;
            for (; index < _count; index++) _queue[index] = _queue[index + 1];
            if (_count < CurrentIndex + 1)
            {
                _queue[CurrentIndex] = pickGeneric != null ? pickGeneric() : GenericNum;
                _count = CurrentIndex + 1;
            }
        }

        /// <summary>Engine <c>pick_random_generic_newspaper</c> (0x4BF330): the generic issues are the
        /// consecutive headline keys 5000, 5010, … up to the first missing one (5000 is assumed to
        /// exist); one is chosen at random. It may repeat yesterday's.</summary>
        public static int PickRandomGeneric(System.Func<int, bool> hasHeadline, System.Random random)
        {
            int count = 0;
            int num = GenericNum;
            do
            {
                count++;
                num += GenericStep;
            }
            while (hasHeadline != null && hasHeadline(num));

            return GenericNum + (random != null ? random.Next(count) : 0) * GenericStep;
        }

        /// <summary>Engine <c>newspaper_enqueue</c>: priority ⇒ inserted as tomorrow's issue (the future
        /// section shifts down); else appended (the last slot is overwritten when full). A story-specific
        /// paper (&lt; 5000) already queued is skipped — the engine scans all 25 slots for that, stale
        /// entries past the end included, so a paper that has just rotated out of the tail can stay
        /// blocked for a while.</summary>
        public void Enqueue(int num, bool priority)
        {
            if (num < GenericNum && System.Array.IndexOf(_queue, num) >= 0) return;

            if (priority)
            {
                for (int i = Size - 1; i > CurrentIndex; i--) _queue[i] = _queue[i - 1];
                _queue[CurrentIndex + 1] = num;
                if (_count < Size) _count++;
            }
            else if (_count < Size) _queue[_count++] = num;
            else _queue[Size - 1] = num;
        }

        // Save plumbing — the queue serializes whole, like the engine's newspaper_save.
        public int[] Snapshot() => (int[])_queue.Clone();
        public int Count => _count;

        public void Restore(int[] queue, int count)
        {
            if (queue == null || queue.Length != Size) return;
            System.Array.Copy(queue, _queue, Size);
            _count = System.Math.Max(CurrentIndex + 1, System.Math.Min(count, Size));
        }
    }
}
