using System.Collections.Generic;
using Newtonsoft.Json;

namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// The world-state section of the save — our analog of the engine's <c>Save\Current</c> folder
    /// (see documentation_unity/saves.md): per-map object deltas (the <c>.dif</c> files), the session (map +
    /// player location + clock, the map/teleport part of <c>data.sav</c>), and the player's inventory
    /// as full records (the "mobile" overlay — items belong to the character, not a map).
    /// </summary>
    public sealed class WorldSaveData
    {
        [JsonProperty] private int version = 1;
        [JsonProperty] private string map;                 // current map folder ("maps/<name>"), null = fresh game
        [JsonProperty] private int globalX, globalY;       // player tile in GLOBAL coords (render + center·64)
        [JsonProperty] private float hour = -1f;           // game clock (TimeOfDay.Hour); -1 = unset
        [JsonProperty] private int calendarDays = -1;      // GameCalendar.Days; -1 = legacy save (hour only)
        [JsonProperty] private double calendarMs;          // GameCalendar.MsOfDay
        [JsonProperty] private string combatTurn;          // TB fight in progress: current actor ("PLAYER" or OID)
        [JsonProperty] private long combatTurnSequence; // monotonic animation hazard turn guard
        [JsonProperty] private int combatAp;               // …and their REMAINING action points (anti save-scum)
        [JsonProperty]
        private Dictionary<string, Dictionary<string, ObjectDelta>> maps
            = new Dictionary<string, Dictionary<string, ObjectDelta>>(); // map folder → OID → delta
        [JsonProperty] private List<ItemRecord> playerItems = new List<ItemRecord>();
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private Dictionary<int, int> playerScriptNumbers;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private Dictionary<int, long> playerScriptSlots;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private List<string> playerFollowerOids;
        [JsonProperty] private List<WorldItemRecord> worldItems; // null = legacy save without world-item ownership records
        [JsonProperty] private List<FollowerRecord> followers = new List<FollowerRecord>(); // companion item overlays
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<WorldActorRecord> Actors;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<WorldPropRecord> Props;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<LocationScriptRecord> LocationScripts;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, List<long>> ClockSectors;
        [JsonProperty] private List<ScriptCallRecord> scriptCalls; // pending delayed script calls (timeevent_save)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private List<BlastRecord> blasts; // laid charges waiting to go off
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private List<HotkeyRecord> hotkeys; // the bar's skill and spell slots
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private byte[] monsterGenerators;  // monstergen_state: alive count and off bit per generator id
        [JsonProperty] private long mapEnteredMs = -1;             // game ms of the arrival on the current map; -1 = a save from before it was kept
        [JsonProperty] private long wmapNextFireMs = -1;           // next random-encounter deadline (game ms)
        [JsonProperty] private List<WmapTriggerRecord> wmapTriggers; // per-entry fire counts (wmap_rnd_save)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        private Dictionary<int, string> townMapFog; // town map id → known-tile bits, base64 (the engine's .tmf)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        private Dictionary<int, string> townMapNotes; // town map id → its notes file, base64 (the engine's .tmn)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        private string worldMapNotes; // the player's world-map notes, base64 of the same record layout
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        private Dictionary<string, string> sectorBlocks; // map folder → its blocked sectors once a script changed them, base64 (the engine's map.sbf in the save)
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool FollowersFolded;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public int FirstFollower;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public int SelectedSpellCollege;
        [JsonProperty] private List<ActiveSpellRecord> activeSpells; // null = legacy save; empty = no active invocations
        [JsonProperty] private List<SpellVisualRecord> spellVisuals; // independently living eye-candy left after invocation retirement
        [JsonProperty] private List<SpellObjectRecord> spellObjects; // permanent objects left by retired invocations

        [JsonIgnore] public int Version { get => version; set => version = value; }
        [JsonIgnore] public string Map { get => map; set => map = value; }
        [JsonIgnore] public int GlobalX { get => globalX; set => globalX = value; }
        [JsonIgnore] public int GlobalY { get => globalY; set => globalY = value; }
        [JsonIgnore] public float Hour { get => hour; set => hour = value; }
        [JsonIgnore] public int CalendarDays { get => calendarDays; set => calendarDays = value; }
        [JsonIgnore] public double CalendarMs { get => calendarMs; set => calendarMs = value; }
        [JsonIgnore] public string CombatTurn { get => combatTurn; set => combatTurn = value; }
        [JsonIgnore] public long CombatTurnSequence { get => combatTurnSequence; set => combatTurnSequence = value; }
        [JsonIgnore] public int CombatAp { get => combatAp; set => combatAp = value; }
        [JsonIgnore] public Dictionary<string, Dictionary<string, ObjectDelta>> Maps { get => maps; set => maps = value; }
        [JsonIgnore] public List<ItemRecord> PlayerItems { get => playerItems; set => playerItems = value; }
        [JsonIgnore] public Dictionary<int, int> PlayerScriptNumbers { get => playerScriptNumbers; set => playerScriptNumbers = value; }
        [JsonIgnore] public Dictionary<int, long> PlayerScriptSlots { get => playerScriptSlots; set => playerScriptSlots = value; }
        [JsonIgnore] public List<string> PlayerFollowerOids { get => playerFollowerOids; set => playerFollowerOids = value; }
        [JsonIgnore] public List<WorldItemRecord> WorldItems { get => worldItems; set => worldItems = value; }
        [JsonIgnore] public List<FollowerRecord> Followers { get => followers; set => followers = value; }
        [JsonIgnore] public List<ScriptCallRecord> ScriptCalls { get => scriptCalls; set => scriptCalls = value; }
        [JsonIgnore] public List<BlastRecord> Blasts { get => blasts; set => blasts = value; }
        [JsonIgnore] public List<HotkeyRecord> Hotkeys { get => hotkeys; set => hotkeys = value; }
        [JsonIgnore] public byte[] MonsterGenerators { get => monsterGenerators; set => monsterGenerators = value; }
        [JsonIgnore] public long MapEnteredAtMs { get => mapEnteredMs; set => mapEnteredMs = value; }
        [JsonIgnore] public long WmapNextFireMs { get => wmapNextFireMs; set => wmapNextFireMs = value; }
        [JsonIgnore] public Dictionary<int, string> TownMapFog { get => townMapFog; set => townMapFog = value; }
        [JsonIgnore] public Dictionary<int, string> TownMapNotes { get => townMapNotes; set => townMapNotes = value; }
        [JsonIgnore] public string WorldMapNotes { get => worldMapNotes; set => worldMapNotes = value; }
        [JsonIgnore] public Dictionary<string, string> SectorBlocks { get => sectorBlocks; set => sectorBlocks = value; }
        [JsonIgnore] public List<WmapTriggerRecord> WmapTriggers { get => wmapTriggers; set => wmapTriggers = value; }
        [JsonIgnore] public List<ActiveSpellRecord> ActiveSpells { get => activeSpells; set => activeSpells = value; }
        [JsonIgnore] public List<SpellVisualRecord> SpellVisuals { get => spellVisuals; set => spellVisuals = value; }
        [JsonIgnore] public List<SpellObjectRecord> SpellObjects { get => spellObjects; set => spellObjects = value; }

        public WorldSaveData Clone()
        {
            var clone = new WorldSaveData
            {
                FollowersFolded = FollowersFolded,
                FirstFollower = FirstFollower,
                SelectedSpellCollege = SelectedSpellCollege,
                version = version,
                map = map,
                globalX = globalX,
                globalY = globalY,
                hour = hour,
                calendarDays = calendarDays,
                calendarMs = calendarMs,
                combatTurn = combatTurn,
                combatAp = combatAp,
                combatTurnSequence = combatTurnSequence,
                mapEnteredMs = mapEnteredMs,
                wmapNextFireMs = wmapNextFireMs,
                worldMapNotes = worldMapNotes,
            };
            foreach (KeyValuePair<string, Dictionary<string, ObjectDelta>> m in maps)
            {
                var table = new Dictionary<string, ObjectDelta>(m.Value.Count);
                foreach (KeyValuePair<string, ObjectDelta> e in m.Value) table[e.Key] = e.Value.Clone();
                clone.maps[m.Key] = table;
            }
            if (townMapFog != null) clone.townMapFog = new Dictionary<int, string>(townMapFog);
            if (townMapNotes != null) clone.townMapNotes = new Dictionary<int, string>(townMapNotes);
            if (sectorBlocks != null) clone.sectorBlocks = new Dictionary<string, string>(sectorBlocks);
            ItemRecord.CopyItems(playerItems, clone.playerItems);
            if (playerScriptNumbers != null) clone.playerScriptNumbers = new Dictionary<int, int>(playerScriptNumbers);
            if (playerScriptSlots != null) clone.playerScriptSlots = new Dictionary<int, long>(playerScriptSlots);
            if (playerFollowerOids != null) clone.playerFollowerOids = new List<string>(playerFollowerOids);
            if (worldItems != null)
            {
                clone.worldItems = new List<WorldItemRecord>(worldItems.Count);
                foreach (WorldItemRecord item in worldItems)
                    if (item != null) clone.worldItems.Add(item.Clone());
            }
            if (ClockSectors != null)
            {
                clone.ClockSectors = new Dictionary<string, List<long>>();
                foreach (var pair in ClockSectors) clone.ClockSectors[pair.Key] = new List<long>(pair.Value);
            }
            if (LocationScripts != null) clone.LocationScripts = LocationScripts.ConvertAll(slot => slot.Clone());
            if (Props != null) clone.Props = Props.ConvertAll(prop => prop.Clone());
            if (Actors != null) clone.Actors = Actors.ConvertAll(actor => actor.Clone());
            if (followers != null)
                foreach (FollowerRecord f in followers)
                    if (f != null) clone.followers.Add(f.Clone());
            if (spellVisuals != null)
            {
                clone.spellVisuals = new List<SpellVisualRecord>(spellVisuals.Count);
                foreach (SpellVisualRecord visual in spellVisuals) clone.spellVisuals.Add(visual.Clone());
            }
            if (spellObjects != null)
            {
                clone.spellObjects = new List<SpellObjectRecord>(spellObjects.Count);
                foreach (SpellObjectRecord obj in spellObjects) clone.spellObjects.Add(obj.Clone());
            }
            if (activeSpells != null)
            {
                clone.activeSpells = new List<ActiveSpellRecord>(activeSpells.Count);
                foreach (ActiveSpellRecord spell in activeSpells) clone.activeSpells.Add(spell.Clone());
            }
            if (scriptCalls != null)
            {
                clone.scriptCalls = new List<ScriptCallRecord>(scriptCalls.Count);
                foreach (ScriptCallRecord c in scriptCalls) clone.scriptCalls.Add(c.Clone());
            }
            if (monsterGenerators != null) clone.monsterGenerators = (byte[])monsterGenerators.Clone();
            if (blasts != null)
            {
                clone.blasts = new List<BlastRecord>(blasts.Count);
                foreach (BlastRecord b in blasts) clone.blasts.Add(b.Clone());
            }

            if (hotkeys != null)
            {
                clone.hotkeys = new List<HotkeyRecord>(hotkeys.Count);
                foreach (HotkeyRecord h in hotkeys) clone.hotkeys.Add(h.Clone());
            }
            if (wmapTriggers != null)
            {
                clone.wmapTriggers = new List<WmapTriggerRecord>();
                foreach (WmapTriggerRecord t in wmapTriggers)
                    clone.wmapTriggers.Add(new WmapTriggerRecord { Num = t.Num, Count = t.Count });
            }
            return clone;
        }
    }

    /// <summary>
    /// One object's saved changes vs its authored <c>.sec</c>/<c>.mob</c> state — every field optional and
    /// written only when it differs (the JSON analog of the engine's per-field <c>modified</c> bitmap,
    /// obj.c <c>object_field_write_if_dif</c>). <c>ParentOid == "PLAYER"</c> or <see cref="Removed"/>
    /// means the object must not materialize from map data (owned by the player section / consumed).
    /// </summary>
    public sealed class ObjectDelta
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? Dead;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? HpDamage;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? FatigueDamage;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? HpAdjustment, Alignment;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? MagickPointsBase, TechPointsBase;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ExperienceWorth;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ExperiencePool;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? AutoLevelScheme;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public CritterGrowthRecord Growth; // auto-levelled stats
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ManaStore;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ManaRechargeDebt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? ManaRechargeElapsed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? PoisonLevel;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? PoisonDamageSeconds, PoisonRecoverySeconds;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? Off;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? Locked;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? ArtId, OriginalShapeArt; // carries door frames, corpse art, …
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? ObjectFlags, SpellFlags;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? CritterFlags2, PortalFlags, ContainerFlags, SceneryFlags, TrapFlags;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? InvLocation;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string ParentOid;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? Reaction;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? Met;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? Gold;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? Follower;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? Hostile; // mid-fight NPC (combat brain active)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long? StandpointDay, StandpointNight;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? TeleportMap, WaypointCurrent;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? NpcFlags; // ONF_* (wait-here / spread-out / jilted orders)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string FleeingFromOid;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string LeaderOid; // empty explicitly clears the authored leader
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string WhosInMeOid; // a bed's sleeper; empty = nobody
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public NpcCombatMemory CombatMemory;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> FollowerOids; // full ordered array; empty clears
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long? WaitUntilMs, RespawnAtMs;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long[] AdditionalLockEvents;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long? RelockAtMs, UnjamAtMs; // lock events (documentation_unity/locks.md)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long? RestockAtMs;           // the pending restock (documentation_unity/timed-systems.md)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long? DecayAtMs;             // when a dead body is taken away
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? GeneratorData;          // a generator's count of what it has made
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? InventorySource;        // 0 once a spawn-once chest has rolled its loot
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? CritterFlags;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? FirstHeartbeatDone;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? HeartbeatRemoved; // SAT_REMOVE_THIS_SCRIPT (greet-once)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? Removed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? TileX; // critters that moved
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? TileY; // (corpses stay put)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<int, long> ScriptSlots; // SAP → flags | counters<<32
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<int, int> ScriptNumbers; // SAP → changed script number (0 removes)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<ActiveEffectRecord> ActiveEffects;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public CritterStatusRecord Status;

        [JsonIgnore]
        public bool IsEmpty =>
            Dead == null && HpDamage == null && FatigueDamage == null && HpAdjustment == null && Alignment == null && ExperienceWorth == null && ExperiencePool == null
            && MagickPointsBase == null && TechPointsBase == null && AutoLevelScheme == null && Growth == null
            && ManaStore == null && ManaRechargeDebt == null && ManaRechargeElapsed == null
            && PoisonLevel == null && PoisonDamageSeconds == null && PoisonRecoverySeconds == null
            && Off == null && Locked == null && ArtId == null && OriginalShapeArt == null
            && ObjectFlags == null && SpellFlags == null && CritterFlags == null && CritterFlags2 == null
            && PortalFlags == null && ContainerFlags == null && SceneryFlags == null && TrapFlags == null
            && InvLocation == null && ParentOid == null && Reaction == null && Met == null && Gold == null
            && StandpointDay == null && StandpointNight == null && TeleportMap == null && WaypointCurrent == null
            && Follower == null && Hostile == null && CombatMemory == null && FleeingFromOid == null && NpcFlags == null && LeaderOid == null && WhosInMeOid == null && FollowerOids == null
            && WaitUntilMs == null && RespawnAtMs == null && RelockAtMs == null && UnjamAtMs == null && AdditionalLockEvents == null && RestockAtMs == null && InventorySource == null && DecayAtMs == null && GeneratorData == null && FirstHeartbeatDone == null && HeartbeatRemoved == null
            && Status == null && Removed == null && ScriptSlots == null && ScriptNumbers == null && ActiveEffects == null && TileX == null && TileY == null;

        public ObjectDelta Clone()
        {
            var c = (ObjectDelta)MemberwiseClone();
            c.AdditionalLockEvents = (long[])AdditionalLockEvents?.Clone();
            c.CombatMemory = CombatMemory?.Clone();
            if (FollowerOids != null) c.FollowerOids = new List<string>(FollowerOids);
            if (ScriptSlots != null) c.ScriptSlots = new Dictionary<int, long>(ScriptSlots);
            if (ScriptNumbers != null) c.ScriptNumbers = new Dictionary<int, int>(ScriptNumbers);
            c.ActiveEffects = ActiveEffectRecord.CloneList(ActiveEffects);
            c.Status = Status?.Clone();
            return c;
        }
    }

    /// <summary>A pending delayed script call (<c>SAT_CALL_SCRIPT_IN/_AT</c>) — the engine's saved
    /// <c>TIMEEVENT_TYPE_SCRIPT</c> node: absolute game-time fire stamp + script/line + the two object
    /// references as OIDs (its <c>ObjectID</c> snapshots).</summary>
    /// <summary>A slot of the hotkey bar that holds a skill or a spell (the engine's
    /// <c>hotkey_ui_save</c> record). An item slot needs none: the item's own inventory location is
    /// 2000 + slot.</summary>
    public sealed class HotkeyRecord
    {
        [JsonProperty] public int Slot, Kind, Data; // Kind 2 skill, 3 spell, 4 item spell. Slots -1 and -2 hold recent actions.
        [JsonProperty] public string ItemOid;

        public HotkeyRecord Clone() => (HotkeyRecord)MemberwiseClone();
    }

    /// <summary>A laid charge — dynamite, a time bomb — waiting to go off (the engine's saveable
    /// <c>TIMEEVENT_TYPE_TRAPS</c> node): the spell, the tile on its map, and the lit thing lying there.</summary>
    public sealed class BlastRecord
    {
        [JsonProperty] public long FireAtMs;
        [JsonProperty] public int Spell;
        [JsonProperty] public string Map;
        [JsonProperty] public int X, Y; // global tile
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string ObjectOid;

        public BlastRecord Clone() => (BlastRecord)MemberwiseClone();
    }

    public sealed class ScriptCallRecord
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string ParkedMap;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long? TriggerSector, AttacheeSector;
        [JsonProperty] public long FireAtMs;
        [JsonProperty] public int Script;
        [JsonProperty] public int Line;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string TriggererOid;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string AttacheeOid;

        public ScriptCallRecord Clone() => (ScriptCallRecord)MemberwiseClone();
    }

    /// <summary>One random-encounter table entry's lifetime fire count, keyed by its wmap_rnd.mes key
    /// (the engine's <c>WmapRndSaveInfo</c> {trigger_cnt, message_num} pair).</summary>
    public sealed class WmapTriggerRecord
    {
        [JsonProperty] public int Num;
        [JsonProperty] public int Count;
    }

    /// <summary>The current disposition of an ordinary item, keyed by its stable OID across maps.</summary>
    public sealed class WorldItemRecord
    {
        [JsonProperty] public string Oid;
        [JsonProperty] public string Map;
        [JsonProperty] public string ParentOid;
        [JsonProperty] public int GlobalX, GlobalY;
        [JsonProperty] public bool Carried, Removed;
        [JsonProperty] public ItemRecord Item;

        public WorldItemRecord Clone()
        {
            var copy = (WorldItemRecord)MemberwiseClone();
            copy.Item = Item?.Clone();
            return copy;
        }
    }

    /// <summary>An item's instance state, applied over its prototype on load. Missing optional fields
    /// retain the prototype defaults in legacy saves; explicit zero and empty arrays are overrides.</summary>
    public sealed class ItemRecord
    {
        [JsonProperty] public string Oid;
        [JsonProperty] public int Proto;
        [JsonProperty] public int InvLocation;
        [JsonProperty] public int? SpellMana; // wand/scroll charges at save; null = legacy record (proto default)
        [JsonProperty] public int? Ammo;      // ammo stack quantity at save; null = legacy record
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ItemFlags; // includes OIF_IDENTIFIED; null = authored default
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ItemComplexity;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ManaStore;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ManaRechargeDebt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? ManaRechargeElapsed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? ArtId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? NameIndex;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? DescriptionIndex;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string DisplayName;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? Weight, MagicWeightAdjustment, Worth, GoldQuantity, AmmoItemType;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? Material, SoundEffect, ItemSpell;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ThrownItemRecord PendingThrow;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long? DecayAtMs;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] AdditionalItemSpells;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ItemAiAction;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? KeyId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] KeyRingIds;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? ObjectFlags, SpellFlags;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? Off, Invulnerable, Blocks, ClickThrough;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? IsSummoned;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? HpDamage;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? HpPoints, HpAdjustment;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? GenericFlags, GenericUsageBonus, GenericUsageCountRemaining;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? IsGoldPurse;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? WrittenSubtype, WrittenStartLine;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? FirstHeartbeatDone;
        // Preserve explicit removals without allocating a dense dictionary for each snapshot copy.
        // A missing property in an old save still means "inherit from the prototype".
        private Dictionary<int, int> _scriptNumbers;
        private bool _clearsAllScripts;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<int, int> ScriptNumbers
        {
            get
            {
                if (_clearsAllScripts) ScriptNumbers = ItemSaveMapper.CaptureNumbers(null);
                return _scriptNumbers;
            }
            set
            {
                _scriptNumbers = value;
                _clearsAllScripts = false;
            }
        }

        internal void ClearAllScripts()
        {
            _scriptNumbers = null;
            _clearsAllScripts = true;
        }

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<int, long> ScriptSlots;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ItemWeaponRecord WeaponData;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ArmorAc, ArmorMagicAc, ArmorFlags, UnarmedBonusDamage;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? UseArtId, InventoryArtId, PaperDollArtId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] ArmorResist, ArmorMagicResist;

        internal static void CopyItems(List<ItemRecord> source, List<ItemRecord> destination)
        {
            if (source == null) return;
            foreach (ItemRecord item in source)
                if (item != null) destination.Add(item.Clone());
        }

        public ItemRecord Clone()
        {
            var copy = (ItemRecord)MemberwiseClone();
            if (_scriptNumbers != null) copy.ScriptNumbers = new Dictionary<int, int>(_scriptNumbers);
            if (ScriptSlots != null) copy.ScriptSlots = new Dictionary<int, long>(ScriptSlots);
            copy.WeaponData = WeaponData?.Clone();
            copy.PendingThrow = PendingThrow?.Clone();
            if (AdditionalItemSpells != null) copy.AdditionalItemSpells = (int[])AdditionalItemSpells.Clone();
            if (KeyRingIds != null) copy.KeyRingIds = (int[])KeyRingIds.Clone();
            copy.ArmorMagicResist = (int[])ArmorMagicResist?.Clone();
            copy.ArmorResist = ArmorResist != null ? (int[])ArmorResist.Clone() : null;
            return copy;
        }
    }

    /// <summary>Mutable weapon fields kept independently of the shared prototype and its damage arrays.</summary>
    public sealed class ItemWeaponRecord
    {
        [JsonProperty] public int Flags, BonusToHit, SpeedFactor, Range, MinStrength;
        [JsonProperty] public int? MagicHitAdjustment, MagicCritHitChance, MagicCritMissChance;
        [JsonProperty] public int? MagicSpeedAdjustment, MagicRangeAdjustment, MagicMinStrengthAdjustment;
        [JsonProperty] public int[] MagicDamageAdjustment;
        [JsonProperty] public int AmmoType, AmmoConsumption, MissileAid, MagicTechComplexity;
        [JsonProperty] public int[] DamageMin, DamageMax;

        public ItemWeaponRecord Clone()
        {
            var copy = (ItemWeaponRecord)MemberwiseClone();
            copy.MagicDamageAdjustment = MagicDamageAdjustment != null ? (int[])MagicDamageAdjustment.Clone() : null;
            copy.DamageMin = DamageMin != null ? (int[])DamageMin.Clone() : null;
            copy.DamageMax = DamageMax != null ? (int[])DamageMax.Clone() : null;
            return copy;
        }
    }

    public sealed class LocationScriptRecord
    {
        public string Map;
        public bool Tile;
        public long Key;
        public int Number;
        public uint Flags, Counters;
        public LocationScriptRecord Clone() => (LocationScriptRecord)MemberwiseClone();
    }

    /// <summary>Placement of a script-created prop. State changes use the same deltas as authored props.</summary>
    public sealed class WorldPropRecord
    {
        public string Oid, Map;
        public int Proto, X, Y;
        public WorldPropRecord Clone() => (WorldPropRecord)MemberwiseClone();
    }

    /// <summary>A mobile NPC outside the party. Its OID also suppresses the original map instance.
    /// The ordinary world item store owns its gear. A removed record has no destination.</summary>
    public sealed class WorldActorRecord
    {
        public string Oid, Map;
        public int X, Y;
        public FollowerRecord Actor;
        public bool Dead, Off, Met, Removed;
        // A recruited NPC also suppresses its old placement. Only destruction ends remote follower links.
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool Destroyed;
        public long WaitUntilMs, DecayAtMs, RestockAtMs;
        public int InventorySource, Faction, AiPacket, NpcWait, Origin, SocialClass, TeleportMap;
        public int HpAdjustment, FatigueAdjustment;
        public long StandpointDay, StandpointNight;
        public string SubstituteInventoryOid, FleeingFromOid;
        public int[] Resistances;

        public WorldActorRecord Clone()
        {
            var copy = (WorldActorRecord)MemberwiseClone();
            copy.Actor = Actor?.Clone();
            copy.Resistances = (int[])Resistances?.Clone();
            return copy;
        }
    }

    /// <summary>A party follower's map-independent inventory overlay — their items as full records, keyed by the
    /// follower's OID so they re-attach to him on load whatever map he re-materializes on (the companion analog
    /// of <see cref="WorldSaveData.PlayerItems"/>). Follower gear can't ride on per-map deltas: player-given
    /// items have no map baseline, and a follower's home map may not be the loaded one.</summary>
    public sealed class FollowerRecord
    {
        [JsonProperty] public string Oid;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string LeaderOid;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public NpcCombatMemory CombatMemory;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> FollowerOids;
        [JsonProperty] public int Proto;         // enough to rebuild the body if his home-map mob isn't loaded
        [JsonProperty] public int NameIndex;     // OBJ_F_NAME (pa checks, ObjIsNamed)
        [JsonProperty] public string DisplayName;
        [JsonProperty] public uint ArtId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? ObjectFlags, SpellFlags, CritterFlags2, OriginalShapeArt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? PortalFlags, ContainerFlags, SceneryFlags;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? CritterFlags, NpcFlags;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] NaturalDamage;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long? StandpointDay, StandpointNight;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? TeleportMap, WaypointCurrent;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long[] Waypoints;
        [JsonProperty] public int Portrait;
        [JsonProperty] public int DialogNum;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<int, int> ScriptNumbers;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<int, long> ScriptSlots;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? FirstHeartbeatDone;
        [JsonProperty] public int HpDamage;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? FatigueDamage;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? MagickPointsBase, TechPointsBase;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? PoisonLevel;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? PoisonDamageSeconds, PoisonRecoverySeconds;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ExperienceWorth;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ExperiencePool;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? AutoLevelScheme;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public CritterGrowthRecord Growth;
        [JsonProperty] public int Reaction;
        [JsonProperty] public int Gold;
        [JsonProperty] public List<ItemRecord> Items = new List<ItemRecord>();
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<ActiveEffectRecord> ActiveEffects;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public CritterStatusRecord Status;

        public FollowerRecord Clone()
        {
            var c = (FollowerRecord)MemberwiseClone();
            c.Waypoints = (long[])Waypoints?.Clone();
            c.NaturalDamage = (int[])NaturalDamage?.Clone();
            c.CombatMemory = CombatMemory?.Clone();
            if (FollowerOids != null) c.FollowerOids = new List<string>(FollowerOids);
            if (ScriptNumbers != null) c.ScriptNumbers = new Dictionary<int, int>(ScriptNumbers);
            if (ScriptSlots != null) c.ScriptSlots = new Dictionary<int, long>(ScriptSlots);
            c.Items = new List<ItemRecord>();
            ItemRecord.CopyItems(Items, c.Items);
            c.ActiveEffects = ActiveEffectRecord.CloneList(ActiveEffects);
            c.Status = Status?.Clone();
            return c;
        }
    }
}
