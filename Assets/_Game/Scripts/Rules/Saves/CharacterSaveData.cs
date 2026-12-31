using System.Collections.Generic;
using Arcanum.Runtime.Character;
using Newtonsoft.Json;

namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// Root save model — the on-disk JSON shape. Mirrors the Screen-pet pattern: <c>[JsonProperty]</c> on a
    /// private backing field (the data Newtonsoft writes), <c>[JsonIgnore]</c> on the public accessor, and a
    /// <see cref="Clone"/> so the background writer serializes an isolated snapshot. Grows as more is saved
    /// (skills, quests, world flags…); missing fields deserialize to defaults.
    /// </summary>
    public sealed class CharacterSaveData
    {
        [JsonProperty("saveName", Order = -1, NullValueHandling = NullValueHandling.Ignore)] internal string SaveName;
        [JsonIgnore] internal bool HasPlayer => player != null;

        /// <summary>The files it was played with; null in a save from before they were kept.</summary>
        [JsonProperty("files", NullValueHandling = NullValueHandling.Ignore)] internal DataSet Files;

        /// <summary>The save itself could not be read, and this is the one before it (<c>.bak</c>).</summary>
        [JsonIgnore] internal bool IsBackup;

        /// <summary>The language of the names in the save (<see cref="SavedNames"/>); null for the texts of the install.</summary>
        [JsonProperty("language", NullValueHandling = NullValueHandling.Ignore)] public string Language;
        [JsonProperty] private PlayerSaveData player;
        [JsonProperty] private WorldSaveData world;
        [JsonProperty] private GameplaySettings gameplay;

        [JsonIgnore]
        public PlayerSaveData Player
        {
            get => player ??= new PlayerSaveData();
            set => player = value;
        }

        [JsonIgnore]
        public WorldSaveData World
        {
            get => world ??= new WorldSaveData();
            set => world = value;
        }

        /// <summary>Per-profile gameplay toggles — deliberate divergences from retail, all default OFF
        /// (retail behaviour); see documentation_unity/gameplay-options.md.</summary>
        [JsonIgnore]
        public GameplaySettings Gameplay
        {
            get => gameplay ??= new GameplaySettings();
            set => gameplay = value;
        }

        public CharacterSaveData Clone() => new CharacterSaveData
        { Language = Language, Files = Files, player = player?.Clone(), world = world?.Clone(), gameplay = gameplay?.Clone() };

        /// <summary>The copy the writer thread serializes (<see cref="WorldSaveData.Snapshot"/>).</summary>
        internal CharacterSaveData Snapshot() => new CharacterSaveData
        { Language = Language, Files = Files, player = player?.Clone(), world = world?.Snapshot(), gameplay = gameplay?.Clone() };
    }

    /// <summary>The controlled player's persisted state.</summary>
    public sealed class PlayerSaveData
    {
        [JsonProperty] private int[] baseStats;   // OBJ_F_CRITTER_STAT_BASE primaries (engine STAT_* order)
        [JsonProperty] private int[] basicSkills; // BASIC_SKILL_* ranks
        [JsonProperty] private int[] techSkills;  // TECH_SKILL_* ranks
        [JsonProperty] private int gold;
        [JsonProperty] private int level = 1;
        [JsonProperty] private int xp;
        [JsonProperty] private int unspentPoints;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] private int autoLevelScheme;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] private int playerPrototype;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private int? baseAge;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private int? magickPointsBase, techPointsBase;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] private int hpPoints, fatiguePoints;
        [JsonProperty] private int hpDamage;
        [JsonProperty] private int fatigueDamage;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private uint? objectFlags, spellFlags, critterFlags2, artId, originalShapeArt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private int? critterFlags;
        [JsonProperty] private CritterStatusRecord status;
        [JsonProperty] private int poisonLevel;
        [JsonProperty] private float poisonDamageSeconds = -1f, poisonRecoverySeconds = -1f;
        [JsonProperty] private Dictionary<int, int> flags = new Dictionary<int, int>();
        [JsonProperty] private Dictionary<int, int> pcVars = new Dictionary<int, int>();
        [JsonProperty] private Dictionary<int, int> quests = new Dictionary<int, int>(); // num → raw state (botched = state | 0x100)
        [JsonProperty] private Dictionary<int, long> questTimes; // game time of each quest's last change; null in an older save
        [JsonProperty] private Dictionary<int, int> questGlobal; // engine quest_gstate, settled quests only; null in an older save
        [JsonProperty] private Logbook logbook;
        [JsonProperty] private bool logbookUnread;               // the logbook button is highlighted (intgame's saved button art)
        [JsonProperty] private bool mapButtonLit, characterButtonLit, inventoryButtonLit; // the other three, saved the same way
        [JsonProperty] private int alignment;
        [JsonProperty] private int fatePoints;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] private int nextGamblingRoll;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] private int armedFates;
        [JsonProperty] private int[] reputations;
        [JsonProperty] private long[] reputationTimes;
        [JsonProperty] private int[] blessings;      // gamebless.mes ids held (paired with blessingTimes)
        [JsonProperty] private long[] blessingTimes; // game time received, index-paired with blessings
        [JsonProperty] private int[] curses;         // gamecurse.mes ids held (paired with curseTimes)
        [JsonProperty] private long[] curseTimes;
        [JsonProperty] private int[] knownAreas;
        [JsonProperty] private int lastKnownArea; // engine area_last_known_area (0 = none)
        [JsonProperty] private int[] rumors;
        [JsonProperty] private long[] rumorTimes;
        [JsonProperty] private int spellMastery = -1;
        [JsonProperty] private int[] knownSpells; // Magick spell Ids learned (chargen + sheet purchases)
        [JsonProperty] private int[] techDegrees; // degree per TechDiscipline (0 = Layman .. 7 = Doctorate)
        [JsonProperty] private int[] foundSchematics; // blueprint schematics collected (OBJ_F_PC_SCHEMATICS_FOUND_IDX)
        [JsonProperty] private int race = -1;      // Character.Race; -1 = not captured (fresh/legacy save)
        [JsonProperty] private bool female;
        [JsonProperty] private int background = -1; // BackgroundLibrary index; -1 = none
        [JsonProperty] private string playerName;   // chosen name (chargen); null = unnamed
        [JsonProperty] private int portrait = -1;   // gameport.mes portrait number; -1 = unset
        [JsonProperty] private int storyState;                       // global story milestone
        [JsonProperty] private Dictionary<int, int> globalFlags = new Dictionary<int, int>();
        [JsonProperty] private Dictionary<int, int> globalVars = new Dictionary<int, int>();
        [JsonProperty] private int[] quelledRumors;                  // engine rumor_qstate (rq / SAT_QUELL_RUMOR)
        [JsonProperty] private int[] newspapers;                     // the 25-slot newspaper queue (np effect)
        [JsonProperty] private int newspaperCount;                   // queue fill (engine newspaper_queue_size)
        [JsonProperty] private int? newspaperDay;                    // calendar day of the last rotation; null = legacy save
        [JsonProperty] private List<ActiveEffectRecord> activeEffects;   // live spell/script effects on the PC
        [JsonProperty] private bool marksInEffects;              // activeEffects holds those of blessings and curses too
        [JsonProperty] private List<MaintainRecord> maintainedSpells;    // the PC's active maintained spells

        [JsonIgnore] public int[] BaseStats { get => baseStats; set => baseStats = value; }
        [JsonIgnore] public int[] BasicSkills { get => basicSkills; set => basicSkills = value; }
        [JsonIgnore] public int[] TechSkills { get => techSkills; set => techSkills = value; }
        [JsonIgnore] public int Gold { get => gold; set => gold = value; }
        [JsonIgnore] public int? MagickPointsBase { get => magickPointsBase; set => magickPointsBase = value; }
        [JsonIgnore] public int? TechPointsBase { get => techPointsBase; set => techPointsBase = value; }
        [JsonIgnore] public uint? OriginalShapeArt { get => originalShapeArt; set => originalShapeArt = value; }
        [JsonIgnore] public uint? ArtId { get => artId; set => artId = value; }
        [JsonIgnore] public uint? ObjectFlags { get => objectFlags; set => objectFlags = value; }
        [JsonIgnore] public uint? SpellFlags { get => spellFlags; set => spellFlags = value; }
        [JsonIgnore] public uint? CritterFlags2 { get => critterFlags2; set => critterFlags2 = value; }
        [JsonIgnore] public int? CritterFlags { get => critterFlags; set => critterFlags = value; }
        [JsonIgnore] public CritterStatusRecord Status { get => status; set => status = value; }
        [JsonIgnore] public int PoisonLevel { get => poisonLevel; set => poisonLevel = value; }
        [JsonIgnore] public float PoisonDamageSeconds { get => poisonDamageSeconds; set => poisonDamageSeconds = value; }
        [JsonIgnore] public float PoisonRecoverySeconds { get => poisonRecoverySeconds; set => poisonRecoverySeconds = value; }
        [JsonIgnore] public int Level { get => level; set => level = value; }
        [JsonIgnore] public int Xp { get => xp; set => xp = value; }
        [JsonIgnore] public int PlayerPrototype { get => playerPrototype; set => playerPrototype = value; }
        [JsonIgnore] public int BaseAge { get => baseAge ?? 20; set => baseAge = value; }
        [JsonIgnore] public int AutoLevelScheme { get => autoLevelScheme; set => autoLevelScheme = value; }
        [JsonIgnore] public int UnspentPoints { get => unspentPoints; set => unspentPoints = value; }
        [JsonIgnore] public int HpPoints { get => hpPoints; set => hpPoints = value; }
        [JsonIgnore] public int FatiguePoints { get => fatiguePoints; set => fatiguePoints = value; }
        [JsonIgnore] public int HpDamage { get => hpDamage; set => hpDamage = value; }
        [JsonIgnore] public int FatigueDamage { get => fatigueDamage; set => fatigueDamage = value; }
        [JsonIgnore] public Dictionary<int, int> Flags => flags ??= new Dictionary<int, int>();
        [JsonIgnore] public Dictionary<int, int> PcVars => pcVars ??= new Dictionary<int, int>();
        [JsonIgnore] public Dictionary<int, int> Quests => quests ??= new Dictionary<int, int>();
        [JsonIgnore] public Dictionary<int, long> QuestTimes => questTimes ??= new Dictionary<int, long>();
        [JsonIgnore] public Dictionary<int, int> QuestGlobal => questGlobal ??= new Dictionary<int, int>();

        /// <summary>False for a save written before the global quest states existed: its quests hold a
        /// botched quest as the plain state 6 and the global states have to be derived.</summary>
        [JsonIgnore] public bool HasQuestGlobal => questGlobal != null;
        [JsonIgnore] public Logbook Logbook { get => logbook; set => logbook = value; }
        [JsonIgnore] public bool LogbookUnread { get => logbookUnread; set => logbookUnread = value; }
        [JsonIgnore] public bool MapButtonLit { get => mapButtonLit; set => mapButtonLit = value; }
        [JsonIgnore] public bool CharacterButtonLit { get => characterButtonLit; set => characterButtonLit = value; }
        [JsonIgnore] public bool InventoryButtonLit { get => inventoryButtonLit; set => inventoryButtonLit = value; }
        [JsonIgnore] public int Alignment { get => alignment; set => alignment = value; }
        [JsonIgnore] public int FatePoints { get => fatePoints; set => fatePoints = value; }
        [JsonIgnore] public int NextGamblingRoll { get => nextGamblingRoll; set => nextGamblingRoll = value; }
        [JsonIgnore] public int ArmedFates { get => armedFates; set => armedFates = value; }
        [JsonIgnore] public long[] ReputationTimes { get => reputationTimes; set => reputationTimes = value; }
        [JsonIgnore] public int[] Reputations { get => reputations; set => reputations = value; }
        [JsonIgnore] public int[] Blessings { get => blessings; set => blessings = value; }
        [JsonIgnore] public long[] BlessingTimes { get => blessingTimes; set => blessingTimes = value; }
        [JsonIgnore] public int[] Curses { get => curses; set => curses = value; }
        [JsonIgnore] public long[] CurseTimes { get => curseTimes; set => curseTimes = value; }
        [JsonIgnore] public int[] KnownAreas { get => knownAreas; set => knownAreas = value; }
        [JsonIgnore] public int LastKnownArea { get => lastKnownArea; set => lastKnownArea = value; }
        [JsonIgnore] public long[] RumorTimes { get => rumorTimes; set => rumorTimes = value; }
        [JsonIgnore] public int[] Rumors { get => rumors; set => rumors = value; }
        [JsonIgnore] public int SpellMastery { get => spellMastery; set => spellMastery = value; }
        [JsonIgnore] public int[] KnownSpells { get => knownSpells; set => knownSpells = value; }
        [JsonIgnore] public int[] TechDegrees { get => techDegrees; set => techDegrees = value; }
        [JsonIgnore] public int[] FoundSchematics { get => foundSchematics; set => foundSchematics = value; }
        [JsonIgnore] public int Race { get => race; set => race = value; }
        [JsonIgnore] public bool Female { get => female; set => female = value; }
        [JsonIgnore] public int Background { get => background; set => background = value; }
        [JsonIgnore] public string PlayerName { get => playerName; set => playerName = value; }
        [JsonIgnore] public int Portrait { get => portrait; set => portrait = value; }
        [JsonIgnore] public int StoryState { get => storyState; set => storyState = value; }
        [JsonIgnore] public Dictionary<int, int> GlobalFlags => globalFlags ??= new Dictionary<int, int>();
        [JsonIgnore] public Dictionary<int, int> GlobalVars => globalVars ??= new Dictionary<int, int>();
        [JsonIgnore] public int[] QuelledRumors { get => quelledRumors; set => quelledRumors = value; }
        [JsonIgnore] public int[] Newspapers { get => newspapers; set => newspapers = value; }
        [JsonIgnore] public int NewspaperCount { get => newspaperCount; set => newspaperCount = value; }
        [JsonIgnore] public int? NewspaperDay { get => newspaperDay; set => newspaperDay = value; }
        [JsonIgnore] public List<ActiveEffectRecord> ActiveEffects { get => activeEffects; set => activeEffects = value; }
        [JsonIgnore] public bool MarksInEffects { get => marksInEffects; set => marksInEffects = value; }
        [JsonIgnore] public List<MaintainRecord> MaintainedSpells { get => maintainedSpells; set => maintainedSpells = value; }

        public PlayerSaveData Clone() => new PlayerSaveData
        {
            magickPointsBase = magickPointsBase,
            techPointsBase = techPointsBase,
            baseStats = baseStats != null ? (int[])baseStats.Clone() : null,
            basicSkills = basicSkills != null ? (int[])basicSkills.Clone() : null,
            techSkills = techSkills != null ? (int[])techSkills.Clone() : null,
            gold = gold,
            level = level,
            xp = xp,
            unspentPoints = unspentPoints,
            autoLevelScheme = autoLevelScheme,
            playerPrototype = playerPrototype,
            baseAge = baseAge,
            hpPoints = hpPoints,
            fatiguePoints = fatiguePoints,
            hpDamage = hpDamage,
            fatigueDamage = fatigueDamage,
            artId = artId,
            originalShapeArt = originalShapeArt,
            objectFlags = objectFlags,
            spellFlags = spellFlags,
            critterFlags = critterFlags,
            critterFlags2 = critterFlags2,
            status = status?.Clone(),
            poisonLevel = poisonLevel,
            poisonDamageSeconds = poisonDamageSeconds,
            poisonRecoverySeconds = poisonRecoverySeconds,
            flags = flags != null ? new Dictionary<int, int>(flags) : new Dictionary<int, int>(),
            pcVars = pcVars != null ? new Dictionary<int, int>(pcVars) : new Dictionary<int, int>(),
            quests = quests != null ? new Dictionary<int, int>(quests) : new Dictionary<int, int>(),
            questTimes = questTimes != null ? new Dictionary<int, long>(questTimes) : null,
            questGlobal = questGlobal != null ? new Dictionary<int, int>(questGlobal) : null,
            logbook = logbook?.Clone(),
            logbookUnread = logbookUnread,
            mapButtonLit = mapButtonLit,
            characterButtonLit = characterButtonLit,
            inventoryButtonLit = inventoryButtonLit,
            alignment = alignment,
            fatePoints = fatePoints,
            armedFates = armedFates,
            nextGamblingRoll = nextGamblingRoll,
            reputationTimes = reputationTimes != null ? (long[])reputationTimes.Clone() : null,
            reputations = reputations != null ? (int[])reputations.Clone() : null,
            blessings = blessings != null ? (int[])blessings.Clone() : null,
            blessingTimes = blessingTimes != null ? (long[])blessingTimes.Clone() : null,
            curses = curses != null ? (int[])curses.Clone() : null,
            curseTimes = curseTimes != null ? (long[])curseTimes.Clone() : null,
            knownAreas = knownAreas != null ? (int[])knownAreas.Clone() : null,
            lastKnownArea = lastKnownArea,
            rumorTimes = rumorTimes != null ? (long[])rumorTimes.Clone() : null,
            rumors = rumors != null ? (int[])rumors.Clone() : null,
            spellMastery = spellMastery,
            knownSpells = knownSpells != null ? (int[])knownSpells.Clone() : null,
            techDegrees = techDegrees != null ? (int[])techDegrees.Clone() : null,
            foundSchematics = foundSchematics != null ? (int[])foundSchematics.Clone() : null,
            race = race,
            female = female,
            background = background,
            playerName = playerName,
            portrait = portrait,
            storyState = storyState,
            globalFlags = globalFlags != null ? new Dictionary<int, int>(globalFlags) : new Dictionary<int, int>(),
            globalVars = globalVars != null ? new Dictionary<int, int>(globalVars) : new Dictionary<int, int>(),
            quelledRumors = quelledRumors != null ? (int[])quelledRumors.Clone() : null,
            newspapers = newspapers != null ? (int[])newspapers.Clone() : null,
            newspaperCount = newspaperCount,
            newspaperDay = newspaperDay,
            activeEffects = ActiveEffectRecord.CloneList(activeEffects),
            marksInEffects = marksInEffects,
            maintainedSpells = maintainedSpells != null ? new List<MaintainRecord>(maintainedSpells) : null,
        };
    }

    /// <summary>A live effect on the PC that must survive a reload — rebuildable from its
    /// <c>rules/effect.mes</c> id. Causes whose systems re-apply on load (race, background, worn items)
    /// are NOT recorded; this carries spell buffs, blessings, curses and script-applied effects.</summary>
    public sealed class ActiveEffectRecord
    {
        [JsonProperty] public int Id;        // effect.mes number
        [JsonProperty] public int Cause;     // EffectCause
        [JsonProperty] public float Duration; // seconds remaining; ≤ 0 = permanent-until-removed
        [JsonProperty] public long SpellInstanceId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? SourceSpell;
        [JsonProperty] public bool HasModifiers; // old records reconstruct effect.mes; new records preserve the actual rolled modifiers
        [JsonProperty] public string Name;
        [JsonProperty] public int[] StatDeltas, ResistDeltas, BasicSkillDeltas, TechSkillDeltas;
        [JsonProperty] public EffectModifier[] Modifiers;
        [JsonProperty] public int AcDelta, MaxHpDelta, MagickPointsDelta, TechPointsDelta, AptitudeDelta;

        public ActiveEffectRecord Clone()
        {
            var copy = (ActiveEffectRecord)MemberwiseClone();
            copy.StatDeltas = StatDeltas != null ? (int[])StatDeltas.Clone() : null;
            copy.ResistDeltas = ResistDeltas != null ? (int[])ResistDeltas.Clone() : null;
            copy.BasicSkillDeltas = BasicSkillDeltas != null ? (int[])BasicSkillDeltas.Clone() : null;
            copy.TechSkillDeltas = TechSkillDeltas != null ? (int[])TechSkillDeltas.Clone() : null;
            copy.Modifiers = CloneModifiers(Modifiers);
            return copy;
        }

        public static EffectModifier[] CloneModifiers(EffectModifier[] modifiers)
        {
            if (modifiers == null) return null;
            var copy = new EffectModifier[modifiers.Length];
            for (int i = 0; i < copy.Length; i++)
                if (modifiers[i] != null) copy[i] = new EffectModifier
                { Attribute = modifiers[i].Attribute, Operation = modifiers[i].Operation, Value = modifiers[i].Value };
            return copy;
        }

        public static List<ActiveEffectRecord> CloneList(List<ActiveEffectRecord> records)
        {
            if (records == null) return null;
            var copy = new List<ActiveEffectRecord>(records.Count);
            foreach (ActiveEffectRecord record in records) copy.Add(record.Clone());
            return copy;
        }
    }

    /// <summary>An active maintained spell of the PC (the engine saves whole magictech runs;
    /// ours carries spell + upkeep timer + target OID and relinks on load).</summary>
    public sealed class MaintainRecord
    {
        [JsonProperty] public int Spell;      // spell id (0–79)
        [JsonProperty] public float Timer;    // seconds to the next upkeep tick
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string TargetOid; // null = self
    }
}
