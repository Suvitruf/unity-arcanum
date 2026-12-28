using System.Collections.Generic;
using Arcanum.Formats.Quest;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// A player-controlled critter. Adds the player-only state over <see cref="Critter"/>: who controls it
    /// (<see cref="OwnerPeerId"/>/<see cref="IsLocal"/> — for many-players/MMO later) and per-player
    /// <see cref="Story"/> (flags + quests). The character this client drives is the one with IsLocal.
    /// </summary>
    public sealed class PlayerCharacter : Critter
    {
        public int OwnerPeerId;
        public bool IsLocal;

        public int BaseAge { get; set; } = 20;

        /// <summary>Per-player dialog/quest state (owned by the controlling client).</summary>
        public CharacterStory Story { get; } = new CharacterStory();

        /// <summary>Blueprint schematics collected in the world (engine
        /// <c>OBJ_F_PC_SCHEMATICS_FOUND_IDX</c>) — tech-degree schematics derive from
        /// <see cref="Critter.TechDegrees"/> instead.</summary>
        public readonly System.Collections.Generic.List<int> SchematicsFound = new System.Collections.Generic.List<int>();

        /// <summary>Reports an accepted XP award after the total changes; the local player drives advancement UI.</summary>
        public event System.Action<int> ExperienceAwarded;

        // Only a successful training command triggers the background hook. Loading packed skills is silent.
        internal event System.Action TrainingAccepted;
        internal void NotifyTrainingAccepted() => TrainingAccepted?.Invoke();

        /// <summary>An armed fate was used (<c>fate_ui_handle_fate_resolved</c>): the window lets its button up. Nothing
        /// else tells the player.</summary>
        public event System.Action<Fate> FateResolved;
        internal void NotifyFateResolved(Fate fate) => FateResolved?.Invoke(fate);

        /// <summary>Where this character reads the game's difficulty from (the profile's gameplay
        /// settings in the game). Unset means Normal.</summary>
        public System.Func<GameDifficulty> DifficultySource;

        /// <summary>The difficulty this character plays at (engine <c>gamelib_game_difficulty_get</c>).</summary>
        public GameDifficulty Difficulty => DifficultySource?.Invoke() ?? GameDifficulty.Normal;

        /// <summary>Engine <c>critter_give_xp</c> (critter.c:1837) — the one way a PC gains experience,
        /// whatever the source (a kill, a quest, a script).</summary>
        public void GiveExperience(int xp)
        {
            if (xp <= 0 || Stats.Hp <= 0 || (Body && Body.IsDead)) return;

            // The difficulty scales the award first (retail 0x45F143: easy adds a half, hard takes a
            // quarter away; arcanum-ce takes a half on hard).
            xp = GameDifficultyRules.Scale(xp, Difficulty);
            // effect_adjust_xp_gain: effects carrying "xpgain" (effect.mes 339, +10 %) scale every award.
            xp = Effects.Adjust("xpgain", xp);
            Xp = (int)System.Math.Min(2000000000L, (long)Xp + xp); // STAT_EXPERIENCE_POINTS maximum
            ExperienceAwarded?.Invoke(xp);
        }

        public PlayerCharacter(WorldObject body, CritterStats stats, bool isLocal = true) : base(body, stats)
        {
            IsLocal = isLocal;
        }
    }

    /// <summary>A blessing or curse held by a PC (engine <c>OBJ_F_PC_BLESSING_IDX</c> +
    /// <c>_TS_IDX</c> pairs): the gamebless/gamecurse id plus the game time it was received —
    /// the logbook merges both lists chronologically.</summary>
    public sealed class BlessCurseMark
    {
        public int Id;
        public long Time;
    }

    /// <summary>Per-player flags, vars and quest states (← engine <c>script_pc_flag</c> / <c>pc_var</c> / <c>quest_state</c>).</summary>
    public sealed class CharacterStory
    {
        private readonly Dictionary<int, int> _flags = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _vars = new Dictionary<int, int>();
        private readonly QuestJournal _quests = new QuestJournal();
        private QuestGlobalStates _globalQuests = new QuestGlobalStates();
        private System.Func<long> _questClock;
        private readonly List<int> _reputations = new List<int>();
        private readonly Dictionary<int, long> _reputationTimes = new Dictionary<int, long>();
        private readonly HashSet<int> _knownAreas = new HashSet<int>();
        private readonly Dictionary<int, long> _rumors = new Dictionary<int, long>();
        private readonly List<BlessCurseMark> _blessings = new List<BlessCurseMark>();
        private readonly List<BlessCurseMark> _curses = new List<BlessCurseMark>();

        // Narrative statuses the engine keeps as STATs / per-PC sets, driven by dialog (al/fp/rp/ru/mm) + scripts.
        private int _alignment;

        /// <summary>STAT_ALIGNMENT: −1000 (evil) … +1000 (good). Every write is clamped to that range, as
        /// the engine's <c>stat_base_set</c> clamps a stat to its limits (stat.c:63, :99) — the dialog
        /// <c>al</c> effect, a finished quest, a theft.</summary>
        public int Alignment
        {
            get => _alignment;
            set
            {
                int old = _alignment;
                _alignment = value < MinAlignment ? MinAlignment : value > MaxAlignment ? MaxAlignment : value;
                if (_alignment != old) AlignmentChanged?.Invoke(old, _alignment);
            }
        }

        /// <summary>The alignment actually changed (old, new) — the engine's <c>stat_base_set</c> tells
        /// the PC's followers to look at their leader again (stat.c:739).</summary>
        public event System.Action<int, int> AlignmentChanged;

        public const int MinAlignment = -1000;
        public const int MaxAlignment = 1000;
        public int FatePoints;  // STAT_FATE_POINTS; dialog `fp`
        // skill.c:408, 998. Draw before the next save, even for an unused skill.
        public int NextGamblingRoll = new System.Random().Next(1, 101);
        public int ArmedFates;  // OBJ_F_PC_FLAGS_FATE: the fates bought and not yet used (FateRules)

        /// <summary>The logbook has something the player has not looked at: the HUD's logbook button wears
        /// its highlighted art (engine <c>ui_toggle_primary_button(UI_PRIMARY_BUTTON_LOGBOOK)</c>). Raised by
        /// a change to a known quest, a reputation, a blessing or a curse; put out when the logbook opens.
        /// Saved with the game, as the engine saves the button's art.</summary>
        public bool LogbookUnread { get; set; }

        public bool HasReputation(int id) => _reputationTimes.ContainsKey(id);
        public long ReputationTime(int id) => _reputationTimes.TryGetValue(id, out long time) ? time : 0L;
        public void AddReputation(int id) => AddReputation(id, QuestTime());

        internal void AddReputation(int id, long time)
        {
            if (!_reputationTimes.TryAdd(id, time)) return;
            _reputations.Add(id); // a regained reputation belongs at the end (reputation.c:441)
            LogbookUnread = true;
        }

        public void RemoveReputation(int id)
        {
            if (!_reputationTimes.Remove(id)) return;
            _reputations.Remove(id);
            LogbookUnread = true;
        }
        public IEnumerable<int> Reputations => _reputations;

        public bool AreaKnown(int id) => _knownAreas.Contains(id);

        /// <summary>Engine <c>area_set_known</c>: an area learned for the first time also becomes the
        /// <see cref="LastKnownArea"/>.</summary>
        public void MarkAreaKnown(int id)
        {
            if (!_knownAreas.Add(id)) return;
            if (id > 0) LastKnownArea = id;
            MapButtonLit = true; // area.c:433 — ui_toggle_primary_button(UI_PRIMARY_BUTTON_WORLDMAP, true)
        }

        /// <summary>The interface's map button is lit: an area was learned since the map was last opened
        /// (engine <c>intgame_ui_primary_button_highlighted_icons</c>). Saved with the game, as the engine
        /// saves the art of its primary buttons (<c>intgame_save</c>, 0x54A1A0).</summary>
        public bool MapButtonLit { get; set; }

        /// <summary>The interface's character button is lit: the character gained a level since the sheet
        /// was last opened (level.c:527). Saved like the others.</summary>
        public bool CharacterButtonLit { get; set; }

        /// <summary>The interface's inventory button is lit: an item entered or left the character's
        /// inventory since the inventory was last opened (item.c:3764, 4383). Saved like the others.</summary>
        public bool InventoryButtonLit { get; set; }

        public IEnumerable<int> KnownAreas => _knownAreas;

        /// <summary>The area learned most recently and not reached yet (engine
        /// <c>area_last_known_area</c>; 0 = none) — the map marks it as a new location.</summary>
        public int LastKnownArea { get; set; }

        public bool RumorKnown(int id) => _rumors.ContainsKey(id);
        public long RumorTime(int id) => _rumors.TryGetValue(id, out long time) ? time : 0L;
        public void SetRumorKnown(int id) => SetRumorKnown(id, QuestTime());
        internal void SetRumorKnown(int id, long time) => _rumors.TryAdd(id, time);
        public IEnumerable<int> Rumors => _rumors.Keys;

        public List<int> JournalRumors()
        {
            // rumor_get_logbook_data (0x4C5A40) scans the ids upwards and sorts by time alone with the
            // runtime's qsort, which is not stable: rumors of one time come out as that routine leaves them.
            var entries = new List<int>(_rumors.Keys);
            entries.Sort();
            Arcanum.Formats.Text.RetailSort.Sort(entries, (a, b) => _rumors[a].CompareTo(_rumors[b]));
            return entries;
        }

        // Blessings/curses (engine bless.c/curse.c): PC-only ordered lists with receipt times; adds
        // dedupe (bless_has guard), removes drop the first match (bless_remove).
        public IReadOnlyList<BlessCurseMark> Blessings => _blessings;
        public IReadOnlyList<BlessCurseMark> Curses => _curses;
        public bool HasBlessing(int id) => HasMark(_blessings, id);
        public bool HasCurse(int id) => HasMark(_curses, id);
        public bool AddBlessing(int id, long time) => Unread(AddMark(_blessings, id, time));  // bless.c:185
        public bool AddCurse(int id, long time) => Unread(AddMark(_curses, id, time));        // curse.c:184
        public bool RemoveBlessing(int id) => Unread(RemoveMark(_blessings, id));             // bless.c:239
        public bool RemoveCurse(int id) => Unread(RemoveMark(_curses, id));                   // curse.c:238

        // A blessing or curse gained or lost lights the logbook button.
        private bool Unread(bool changed)
        {
            if (changed) LogbookUnread = true;
            return changed;
        }

        private static bool HasMark(List<BlessCurseMark> list, int id)
        {
            foreach (BlessCurseMark m in list)
                if (m.Id == id) return true;
            return false;
        }

        private static bool AddMark(List<BlessCurseMark> list, int id, long time)
        {
            if (HasMark(list, id)) return false;
            list.Add(new BlessCurseMark { Id = id, Time = time });
            return true;
        }

        private static bool RemoveMark(List<BlessCurseMark> list, int id)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Id == id) { list.RemoveAt(i); return true; }
            return false;
        }

        public int Flag(int index) => _flags.TryGetValue(index, out int v) ? v : 0;
        public void SetFlag(int index, int value) => _flags[index] = value;

        /// <summary>All flags the PC has set (index → value), for the save.</summary>
        public IEnumerable<KeyValuePair<int, int>> Flags => _flags;

        /// <summary>Wipe all quest state, the global one included (debug reset before re-seeding the
        /// starting quest).</summary>
        public void ClearQuests()
        {
            _quests.Clear();
            _globalQuests.Reset();
        }

        public int Var(int index) => _vars.TryGetValue(index, out int v) ? v : 0;
        public void SetVar(int index, int value) => _vars[index] = value;

        /// <summary>All per-PC script variables (index → value), for the save.</summary>
        public IEnumerable<KeyValuePair<int, int>> Vars => _vars;

        /// <summary>The PC's quest records and the engine's rules for them.</summary>
        public QuestJournal QuestJournal => _quests;

        /// <summary>The global quest states this PC's changes are checked against (engine
        /// <c>quest_gstate</c>). The world binds the game's own; until then the story keeps a private set.</summary>
        public QuestGlobalStates GlobalQuests => _globalQuests;

        /// <summary>Ties the quest rules to the world: the game's global quest states and its clock (the
        /// game time stamped on every quest change).</summary>
        public void BindQuestWorld(QuestGlobalStates global, System.Func<long> clock)
        {
            if (global != null) _globalQuests = global;
            _questClock = clock;
        }

        /// <summary>The quest's state as the engine reports it (<c>quest_state_get</c>): a botched quest
        /// reads as Botched whatever state it was botched in.</summary>
        public int Quest(int num) => _quests.State(num);

        /// <summary>Fired when a quest's record changes: the quest, what the change asks for (XP,
        /// alignment, reaction, sound, logbook highlight) and the NPC the change came through, if any.</summary>
        public event System.Action<int, QuestSetResult, object> QuestChanged;

        /// <summary>Engine <c>quest_state_set</c> — the path the dialog <c>qu</c> effect and the script
        /// <c>SAT_SET_PC_QUEST_STATE</c> take. <paramref name="npc"/> is the dialog partner or the script's
        /// attachee, whose reaction a new or finished quest improves.</summary>
        public QuestSetResult SetQuest(int num, int state, object npc = null)
        {
            QuestSetResult result = _quests.Set(num, state, _globalQuests, QuestTime());
            if (result.Changed) QuestChanged?.Invoke(num, result, npc);
            return result;
        }

        /// <summary>Engine <c>quest_unbotch</c> (script <c>SAT_SET_PC_QUEST_UNBOTCHED</c>).</summary>
        public QuestSetResult UnbotchQuest(int num)
        {
            QuestSetResult result = _quests.Unbotch(num, _globalQuests, QuestTime());
            if (result.Changed) QuestChanged?.Invoke(num, result, null);
            return result;
        }

        /// <summary>Puts a quest into a state with no rules and no rewards — the debug panel, which must
        /// be able to move a quest back. The global state follows, so the quest can be played again.</summary>
        public void ForceSetQuest(int num, int state)
        {
            int raw = state == (int)QuestState.Botched ? QuestLog.WithBotched(_quests.Raw(num)) : state;
            if (state == (int)QuestState.Unknown) _quests.Forget(num);
            else _quests.Restore(num, raw, QuestTime());
            _globalQuests.Restore(num, state == (int)QuestState.OtherCompleted ? (int)QuestState.Completed : state);
            var result = new QuestSetResult
            {
                Changed = true,
                State = _quests.State(num),
                Highlight = QuestLog.IsKnown(raw),
            };
            QuestChanged?.Invoke(num, result, null);
        }

        /// <summary>Restores a saved record exactly: no rules, no event.</summary>
        public void RestoreQuest(int num, int rawState, long time) => _quests.Restore(num, rawState, time);

        private long QuestTime() => _questClock != null ? _questClock() : 0L;

        /// <summary>Non-quest logbook tallies (kills + injuries), engine <c>game/logbook.c</c>.</summary>
        public Logbook Logbook { get; internal set; } = new Logbook();
    }
}
