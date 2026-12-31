using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// A runtime, mutable game object — the source of truth for one placed thing (scenery, door,
    /// critter, …) and the bridge between its parsed data, its on-screen view, and interaction.
    /// State changes here (e.g. a door's art id) re-render the view and update <see cref="WorldState"/>.
    /// </summary>
    public sealed class WorldObject : MonoBehaviour
    {
        public ObjectType Type;
        [SerializeField] private Vector2Int RenderTile;
        private static long _nextCreationOrder;
        internal long CreationOrder { get; } = System.Threading.Interlocked.Increment(ref _nextCreationOrder);
        // Of the worlds it only knows where to find them: whoever keeps one object does not keep all the others.
        private System.WeakReference<WorldState> _index, _statIndex;

        /// <summary>The world it is listed in, by its tile. Null for the player and for what is carried.</summary>
        internal WorldState IndexedWorld
        {
            get => _index != null && _index.TryGetTarget(out WorldState world) ? world : null;
            set => _index = value?.Link;
        }

        internal bool IsIndexedBy(WorldState world) => ReferenceEquals(_index, world.Link);

        /// <summary>The world whose light and weather its stats follow. The player has one too.</summary>
        internal WorldState StatWorld
        {
            get => _statIndex != null && _statIndex.TryGetTarget(out WorldState world) ? world : null;
            set => _statIndex = value?.Link;
        }

        internal long PickOrder { get; set; }
        internal int PickIndex { get; set; }
        internal uint LightArtId, LightFlags;
        internal int LightColor;
        internal float LightStartTime;
        internal uint ShadowArtId = 0x90300001; // OBJ_F_SHADOW: med_critter in the prototype of every creature but one

        // How the picture is laid over what is behind it (OBJ_F_BLIT_FLAGS, TIG_ART_BLT_BLEND_*), how much is left of one that
        // is seen through (OBJ_F_BLIT_ALPHA, of 255), and its size in percent (OBJ_F_BLIT_SCALE).
        internal const uint Shines = 0x10, Darkens = 0x40, SeenThrough = 0x100;
        public uint BlitFlags;
        public int BlitAlpha = 255, BlitScale = 100;

        public Vector2Int Tile
        {
            get => RenderTile;
            set
            {
                if (RenderTile == value) return;
                TileKey = 0;
                IndexedWorld?.MoveIndex(this, RenderTile, value);
                RenderTile = value;
            }
        }

        /// <summary>Which part of its tile the data puts it on (<see cref="DrawOrder.KeyOf"/>). What moves or is moved
        /// stands in the middle, that is 0.</summary>
        internal int TileKey { get; set; }

        /// <summary>The same for whoever walks, but of this moment: how far over the tile they are.</summary>
        internal int WalkKey { get; set; }

        /// <summary>The tile it has its place in the order of: for whoever walks the one it is over.</summary>
        internal Vector2Int DrawnOn { get; set; }

        /// <summary>Its number among the things on the tile, which is the order they are drawn in: less than 0 behind the
        /// middle, more before it.</summary>
        internal float TilePlace { get; set; }
        internal uint? OriginalShapeArt;
        internal long LastFireTurn = -1;
        internal float FireFrame;
        public uint ArtId;               // current art id (mutable — drives the sprite)

        /// <summary>The way a critter looks (0–7). It lives in the current art id, as in the engine
        /// (<c>OBJ_F_CURRENT_AID</c>): sight, the backstab and the save read it there, so whatever turns a critter
        /// writes it here. The player's own is <c>PlayerController.Facing</c>.</summary>
        internal int Facing
        {
            get => CritterArtResolver.RotationOf(ArtId);
            set => ArtId = CritterArtResolver.WithRotation(ArtId, value);
        }

        internal const uint Flat = 0x4, NoBlock = 0x400; // OF_FLAT, OF_NO_BLOCK

        internal const uint NoSlip = 0x1000; // OCF2_NO_SLIP, in CritterFlags2: ice does not matter to it

        internal const uint OfInventory = 0x1000; // OF_INVENTORY (ObjectFlags, not CritterFlags2 — coincides with NoSlip's bit)

        /// <summary>Held in a pack or worn, not placed on the map — its sprite is disabled and its transform
        /// stale, so nothing that floats text over a map position should target it. <see cref="ParentOid"/>
        /// is the primary signal (as in <c>SpellTargetMatcher</c>'s own inventory check); OF_INVENTORY
        /// covers objects staged straight from data whose flags were authored in but whose holder wasn't.</summary>
        internal bool IsInInventory => !string.IsNullOrEmpty(ParentOid) || (ObjectFlags & OfInventory) != 0;

        // OF_PROVIDES_COVER, OF_SHOOT_THROUGH, OF_SEE_THROUGH: every PC and NPC is made with them (obj.c:2744).
        internal const uint CreatureFlags = 0x4030;

        /// <summary>OF_FLAT: drawn under everything that stands (<see cref="DrawOrder"/>), without a shadow.</summary>
        internal bool IsFlat => (ObjectFlags & Flat) != 0;

        // OF_WADING: it is in shallow water, which shows unless it walks on it (OF_WATER_WALKING). OF_DISALLOW_WADING.
        internal const uint Wading = 0x20000, WaterWalking = 0x40000, NeverWades = 0x4000000;

        internal const float WadingDepth = 15f; // in pixels

        internal bool IsWading => (ObjectFlags & Wading) != 0;

        private const uint HardlySeen = 0x240, Shrunk = 0x80, Stoned = 0x80000, Frozen = 0x10000000, AnimatedDead = 0x20000000; // OF_*, the first is OF_TRANSLUCENT and OF_INVISIBLE
        private const uint SpellShrunk = 0x80000; // OSF_SHRUNK

        /// <summary>OF_INVISIBLE, OSF_INVISIBLE. Only who detects the invisible sees it.</summary>
        internal bool IsInvisible => (ObjectFlags & 0x200) != 0 || (SpellFlags & 1) != 0;

        /// <summary>The pointer may meet it. It finds the invisible as well: <c>sub_43D9F0</c> asks for OF_OFF alone, and the
        /// question whether it is a target for OF_DONTDRAW.</summary>
        internal bool IsThereToPick => View && (View.enabled || (IsInvisible && !Off && (ObjectFlags & 0x100) == 0));

        /// <summary>OF_STONED: all the colours are gone.</summary>
        internal bool IsStone => (ObjectFlags & Stoned) != 0;

        internal bool IsFrozen => (ObjectFlags & Frozen) != 0;

        /// <summary>Its colours are added to what is behind it, or multiplied with it. Such a picture is drawn whole
        /// (<c>object_setup_blit</c> 0x443170 asks for nothing else then).</summary>
        internal bool IsBlended => IsFrozen || (BlitFlags & (Shines | Darkens)) != 0;

        /// <summary>The size of the picture and of all that hangs on it: its own, and half of that for who was shrunk.</summary>
        internal float DrawnScale => BlitScale / 100f * ((ObjectFlags & Shrunk) != 0 || (SpellFlags & SpellShrunk) != 0 ? 0.5f : 1f);

        /// <summary>What its state leaves of the colours, on top of the light (sub_442520, retail 0x442A05): blue for the
        /// frozen, green for the dead that walk. Half of it for what is hardly seen.</summary>
        internal Color StateTint
        {
            get
            {
                if (IsBlended) return IsFrozen ? new Color32(0, 128, 255, 255) : Color.white;
                if ((BlitFlags & SeenThrough) != 0) return new Color(1f, 1f, 1f, BlitAlpha / 255f);
                Color tint = (ObjectFlags & AnimatedDead) != 0 ? new Color32(0, 255, 0, 255) : Color.white;
                if ((ObjectFlags & HardlySeen) != 0 || (SpellFlags & 1) != 0) tint.a = 0.5f;
                return tint;
            }
        }

        /// <summary>Drawn lower than it stands (<c>ShallowWater</c>).</summary>
        internal bool IsSunk => (ObjectFlags & (Wading | WaterWalking)) == Wading;

        /// <summary>How far from its place the picture is drawn, and with it all that hangs on it.</summary>
        internal Vector3 PictureShift
            => IsSunk && View && View.sprite ? Vector3.down * (WadingDepth / View.sprite.pixelsPerUnit) : Vector3.zero;

        /// <summary>Where the picture is seen.</summary>
        internal Bounds PictureBounds
        {
            get
            {
                Bounds bounds = View.bounds;
                bounds.center += PictureShift;
                return bounds;
            }
        }

        /// <summary>Scenery the clock switches on and off (OSCF_NOCTURNAL, not while it is gone and waits to come back:
        /// light.c:sub_4DDD90): see <c>NocturnalController</c>.</summary>
        internal bool FollowsTheHour => Type == ObjectType.Scenery && (SceneryFlags & 0x404) == 4;

        /// <summary>A wall before the player: the pointer goes through it (<c>HouseView</c>).</summary>
        internal bool IsSeenThrough { get; set; }

        public uint WallFlags, PortalFlags, ContainerFlags, SceneryFlags, TrapFlags, CritterFlags2;
        public int CritHitChart; // OBJ_F_CRITTER_CRIT_HIT_CHART (CRIT_BODY_TYPE_*)
        public uint DestroyedArtId = uint.MaxValue;
        public int SceneryRespawnDelay;
        public long RespawnAtMs;
        public long ItemDecayAtMs;
        public uint ObjectFlags;         // OBJ_F_FLAGS, including shoot-through and spell-mutated state
        public string DisplayName;       // description.mes name, for tooltips (critters: the KNOWN name)
        public string UnknownName;       // critters: OBJ_F_CRITTER_DESCRIPTION_UNKNOWN — shown until the PC
                                         // has met them (engine critter_description_get; null = no split)

        /// <summary>The name to display right now (engine <c>critter_description_get</c>): an unmet
        /// critter shows its generic <see cref="UnknownName"/> ("Half Elf Priest"), switching to
        /// <see cref="DisplayName"/> ("Arbalah") once a conversation marks it met.</summary>
        public string EffectiveName
            => UnknownName != null && !(Critter is Character.NpcCharacter npc && npc.Met)
                ? UnknownName : DisplayName;
        public int NameIndex;            // OBJ_F_NAME — name index for the script ObjIsNamed / dialog `pa` (0 = none)
        public int DescriptionIndex;     // OBJ_F_DESCRIPTION — distinct from the script-facing name index
        public int PrototypeNumber;
        public SpriteRenderer View;
        private Sprite _icon;
        private string _iconPath;
        private System.WeakReference<Art.ArtCache> _iconArt;

        // Inventory layout, skills and UI all need the exact same sprite on first use.
        public Sprite Icon
        {
            get
            {
                if (_iconPath != null) Icon = _iconArt.TryGetTarget(out Art.ArtCache art) ? art.Icon(_iconPath) : null;
                return _icon;
            }
            set
            {
                _icon = value;
                _iconPath = null;
                _iconArt = null;
            }
        }

        internal void DeferIcon(Art.ArtCache art, string path)
        {
            _iconArt = art?.Link;
            _iconPath = art != null ? path : null;
        }

        public int MagicWeightAdjustment;
        public int Weight;               // OBJ_F_ITEM_WEIGHT (items only)
        public int Worth;                // OBJ_F_ITEM_WORTH — base coin value (items only)
        public WeaponFields WeaponData;  // parsed OBJ_F_WEAPON_* (weapon items only)
        public bool Blocks;              // contributes to the walkability grid
        public bool ClickThrough;        // OBJ_F_FLAGS & OF_CLICK_THROUGH — cursor ignores it (trees/clutter):
                                         // no highlight, no rollover, no click (engine target.c skips these)

        // Interaction state (extend per type as features land).
        public bool IsOpen;              // portals/doors
        internal bool PortalAnimating { get; set; }
        internal bool ClosesItself { get; set; } // an open door that is going to shut, or is on its way (DoorCloser)
        public int KeyId;
        public int[] KeyRingIds;
        public bool PortalOpenable = true; // portals: false for single-frame art ("Non Opening Window")
        /// <summary>The raw LOCKED bit of a door's or a container's flags (whether the lock holds right
        /// now also depends on the hour and the other flags: <see cref="ObjectLocks.IsLocked"/>). Other
        /// objects only remember what a script set.</summary>
        public bool Locked
        {
            get => ObjectLocks.IsLockable(this) ? (ObjectLocks.Flags(this) & ObjectLocks.Locked) != 0 : _lockedByScript;
            set
            {
                if (ObjectLocks.IsLockable(this)) ObjectLocks.SetFlag(this, ObjectLocks.Locked, value);
                else _lockedByScript = value;
            }
        }

        private bool _lockedByScript;
        internal List<long> AdditionalLockEvents;
        public long RelockAtMs;          // game ms at which a lock opened without a key locks itself again (0 = none)
        public int InventorySource;      // OBJ_F_CONTAINER_/CRITTER_INVENTORY_SOURCE: the rules/InvenSource.mes set its stock is rolled from (0 = none)
        public long RestockAtMs;         // game ms at which that stock is looked at again (0 = none)
        public long DecayAtMs;           // game ms at which a dead body, or the pool of blood under it, is taken away (0 = never)
        public int GeneratorData;        // NPCs: OBJ_F_NPC_GENERATOR_DATA — a monster generator's packed orders (GeneratorInfo)
        public long NextGeneratorMs;     // game ms of a generator's next attempt (not saved: 0 = at once, as after a sector load)
        public string ClonedFromOid;     // a creature a generator made: the generator it is a copy of
        public long UnjamAtMs;           // game ms at which a jammed lock works again (0 = none)
        public int DialogNum;            // NPCs: dialog number from OBJ_F_SCRIPTS (0 = none)
        public int UseScriptNum;         // SAP_USE script from OBJ_F_SCRIPTS (door teleporters/levers; 0 = none)
        public int ExamineScriptNum;     // SAP_EXAMINE script (signs/examinable scenery — usually floats text; 0 = none)
        public int HeartbeatScriptNum;       // SAP_HEARTBEAT script (periodic AI / self-gating NPCs; 0 = none)
        public int FirstHeartbeatScriptNum;  // SAP_FIRST_HEARTBEAT script (runs once; 0 = none)
        public bool Off;                 // OF_OFF — inactive/hidden (e.g. a heartbeat toggled it off); not rendered
        public WorldObject WhosInMe;     // beds: OBJ_F_SCENERY_WHOS_IN_ME (70) — who sleeps in it; never in shipped data
        public string WhosInMeOid;       // … as saved, until the sleeper is materialized too
        public long[] Waypoints;         // NPCs: OBJ_F_NPC_WAYPOINTS_IDX — the patrol route (packed global tiles)
        public int WaypointCurrent;      // NPCs: OBJ_F_NPC_WAYPOINT_CURRENT
        public bool Invulnerable;        // OF_INVULNERABLE — damage-immune (SAT_TOGGLE_INVULNERABILITY / authored)
        public int AutoLevelScheme;      // OBJ_F_CRITTER_AUTO_LEVEL_SCHEME — rules/gamelevel.mes scheme that spends its points (0 = none)
        public int FatiguePoints, FatigueAdjustment; // critters: OBJ_F_CRITTER_FATIGUE_PTS / _ADJ
        public bool HasGrown;            // auto-levelling changed the authored stats — they are saved (CritterGrowthRecord)
        public bool FirstHeartbeatDone;  // SAP_FIRST_HEARTBEAT already fired
        public float NextHeartbeat;      // Time.time of the next heartbeat tick (engine ai_timeevent schedule)
        public float NextStandpointTick; // … and of the next look at its standpoint, on the same schedule
        public float NextKosTick;        // … and of the next look for someone to attack on sight
        internal bool EncounterDestroyVetoed;

        /// <summary>Per-attachment-point script state (engine <c>Script{flags, counters}</c> in
        /// <c>OBJ_F_SCRIPTS_IDX</c>): local flags bit-packed in <see cref="ScriptSlotState.Flags"/>, four
        /// 8-bit counters packed in <see cref="ScriptSlotState.Counters"/>. Persists across invocations —
        /// shared by the script VM (SCT/SAT local flags/counters) and the dialog <c>lf</c>/<c>lc</c> codes
        /// (which the engine stores on the SAP_DIALOG slot).</summary>
        public sealed class ScriptSlotState
        {
            public uint Flags;
            public uint Counters;
        }

        internal Action StopSpottedTrapEffect;
        private Dictionary<int, ScriptSlotState> _scriptSlots;
        private Dictionary<Sap, int> _additionalScripts;

        // What a copy of this object does not take over: who it is, where it is, what it holds, and
        // everything that is the state of a moment rather than what its author gave it.
        private static readonly HashSet<string> NotCopied = new HashSet<string>
        {
            nameof(Oid), nameof(ParentOid), nameof(ClonedFromOid), nameof(InvLocation), nameof(Off), nameof(IsDead),
            nameof(IsFollower), nameof(IsSummoned), nameof(IsGoldPurse), nameof(IsOpen), nameof(Blocks), nameof(ClickThrough),
            nameof(LeaderOid), nameof(FleeingFromOid), nameof(WhosInMeOid), nameof(HasGrown), nameof(FirstHeartbeatDone),
            nameof(StandpointSnapDone), nameof(NextHeartbeat), nameof(NextStandpointTick), nameof(NextKosTick),
            nameof(NextGeneratorMs), nameof(RespawnAtMs), nameof(ItemDecayAtMs), nameof(RelockAtMs), nameof(RestockAtMs),
            nameof(DecayAtMs), nameof(UnjamAtMs), nameof(WaitUntilMs), nameof(NewSectorLast), nameof(ManaRechargeElapsed),
        };

        /// <summary>Takes over what another object was authored with — every plain value and array among
        /// the public fields, and its scripts with their local state — as the engine's
        /// <c>object_duplicate</c> copies an object's fields. Identity, place, inventory, the links to
        /// other objects and the timers are not taken; references are never shared.</summary>
        public void CopyAuthoredStateFrom(WorldObject source)
        {
            if (!source || source == this) return;
            foreach (System.Reflection.FieldInfo field in typeof(WorldObject).GetFields(
                         System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (NotCopied.Contains(field.Name)) continue;
                Type type = field.FieldType;
                object value = field.GetValue(source);
                if (type.IsValueType || type == typeof(string)) field.SetValue(this, value);
                else if (value is Array array && array.GetType().GetElementType().IsValueType) field.SetValue(this, array.Clone());
            }

            _scriptSlots = null;
            if (source._scriptSlots != null)
            {
                _scriptSlots = new Dictionary<int, ScriptSlotState>();
                foreach (KeyValuePair<int, ScriptSlotState> slot in source._scriptSlots)
                    _scriptSlots[slot.Key] = new ScriptSlotState { Flags = slot.Value.Flags, Counters = slot.Value.Counters };
            }

            _additionalScripts = source._additionalScripts != null ? new Dictionary<Sap, int>(source._additionalScripts) : null;
        }

        /// <summary>The persistent script state for one attachment point (created on first use).</summary>
        public ScriptSlotState ScriptSlot(int sap)
        {
            _scriptSlots ??= new Dictionary<int, ScriptSlotState>();
            if (!_scriptSlots.TryGetValue(sap, out ScriptSlotState s))
                _scriptSlots[sap] = s = new ScriptSlotState();
            return s;
        }

        /// <summary>All touched script slots (null until one is used) — the save system diffs them.</summary>
        public IReadOnlyDictionary<int, ScriptSlotState> ScriptSlotsView => _scriptSlots;

        // Some callers write the original attachment fields directly, bypassing SetScriptNumber.
        internal bool HasAttachedScripts => UseScriptNum != 0 || ExamineScriptNum != 0 || DialogNum != 0
            || HeartbeatScriptNum != 0 || FirstHeartbeatScriptNum != 0 || DyingScriptNum != 0
            || ResurrectScriptNum != 0 || EnterCombatScriptNum != 0 || NewSectorScriptNum != 0
            || WillKosScriptNum != 0 || BuyObjectScriptNum != 0 || DialogOverrideNum != 0
            || _additionalScripts?.Count > 0;

        /// <summary>The script assigned to an attachment point represented by this world model.</summary>
        public int ScriptNumber(Sap sap) => sap switch
        {
            Sap.Use => UseScriptNum,
            Sap.Examine => ExamineScriptNum,
            Sap.Dialog => DialogNum,
            Sap.Heartbeat => HeartbeatScriptNum,
            Sap.FirstHeartbeat => FirstHeartbeatScriptNum,
            Sap.Dying => DyingScriptNum,
            Sap.Resurrect => ResurrectScriptNum,
            Sap.EnterCombat => EnterCombatScriptNum,
            Sap.NewSector => NewSectorScriptNum,
            Sap.WillKos => WillKosScriptNum,
            Sap.BuyObject => BuyObjectScriptNum,
            Sap.DialogOverride => DialogOverrideNum,
            _ => _additionalScripts != null && _additionalScripts.TryGetValue(sap, out int number) ? number : 0,
        };

        /// <summary>Assign/remove an attachment script; its local flags and counters remain in the slot.</summary>
        public void SetScriptNumber(Sap sap, int number)
        {
            switch (sap)
            {
                case Sap.Use: UseScriptNum = number; break;
                case Sap.Examine: ExamineScriptNum = number; break;
                case Sap.Dialog: DialogNum = number; break;
                case Sap.Heartbeat: HeartbeatScriptNum = number; break;
                case Sap.FirstHeartbeat: FirstHeartbeatScriptNum = number; break;
                case Sap.Dying: DyingScriptNum = number; break;
                case Sap.Resurrect: ResurrectScriptNum = number; break;
                case Sap.EnterCombat: EnterCombatScriptNum = number; break;
                case Sap.NewSector: NewSectorScriptNum = number; break;
                case Sap.WillKos: WillKosScriptNum = number; break;
                case Sap.BuyObject: BuyObjectScriptNum = number; break;
                case Sap.DialogOverride: DialogOverrideNum = number; break;
                default:
                    // Unassigned numbers read as zero. The independent flags and counters
                    // in _scriptSlots survive a removal, including an explicit saved zero.
                    if (number == 0) _additionalScripts?.Remove(sap);
                    else
                    {
                        _additionalScripts ??= new Dictionary<Sap, int>();
                        _additionalScripts[sap] = number;
                    }
                    break;
            }
        }
        public int InvLocation = -1;     // items: worn slot (1000–1008) or loose grid cell; -1 = unset

        // Combat: the character-data model for a critter (lazily created), and death state.
        public Character.Critter Critter;
        public bool IsDead;
        public int HpDamage;             // OBJ_F_HP_DAMAGE — damage taken; current HP = MaxHp − HpDamage (see documentation/combat-and-characters.md)
        public int ExperienceWorth;      // OBJ_F_NPC_EXPERIENCE_WORTH; zeroed after a credited death
        public int ExperiencePool;       // OBJ_F_NPC_EXPERIENCE_POOL; drained by attributed HP damage
        public bool IsFollower;          // NPCs: recruited into the party via a dialog `jo` (join) effect
        public int ReactionBase = 50;    // NPCs: OBJ_F_NPC_REACTION_BASE — authored starting reaction (50 = neutral)
        public int Portrait;             // critters: OBJ_F_CRITTER_PORTRAIT — gameport.mes portrait id (party UI)
        public int RetailPriceMultiplier; // NPCs: OBJ_F_NPC_RETAIL_PRICE_MULTIPLIER — barter markup % (0 = unset)
        public string SubstituteInventoryOid; // NPCs: OBJ_F_NPC_SUBSTITUTE_INVENTORY — merchant store container OID key
        public int GoldQuantity;         // gold piles: OBJ_F_GOLD_QUANTITY — coins in the stack
        public int AmmoQuantity;         // ammo items: OBJ_F_AMMO_QUANTITY — shots left in the stack
        public int AmmoItemType = -1;    // ammo items: OBJ_F_AMMO_TYPE (matches a weapon's AmmoType)
        public int Material;             // OBJ_F_MATERIAL — drives item-drop/melee sound classes
        public int SoundEffect;          // OBJ_F_SOUND_EFFECT — the object's sound-id base (0 = none)
        public int BuyObjectScriptNum;   // NPCs: SAP_BUY_OBJECT script — merchant's "will I buy this?" veto (0 = none)
        public int DialogOverrideNum;    // NPCs: SAP_DIALOG_OVERRIDE script — its .dlg also holds barter chatter overrides
        public int ItemFlags;            // items: OBJ_F_ITEM_FLAGS (OIF_* — won't-sell, stolen, …)
        public int ItemComplexity;       // OBJ_F_ITEM_MAGIC_TECH_COMPLEXITY, instance over prototype
        public int HpPoints, HpAdjustment; // non-critter durability (OBJ_F_HP_PTS + OBJ_F_HP_ADJ)
        public int GenericFlags, GenericUsageBonus, GenericUsageCountRemaining;
        public bool IsGoldPurse; // native OBJ_F_CRITTER_GOLD identity; hidden from the ordinary item grid
        public WorldObject GoldPurse;
        public int NotifyNpc;             // name of the NPC guarding this portal/container; zero disables notification
        public int LockDifficulty;
        public int TrapDifficulty;        // OBJ_F_TRAP_DIFFICULTY: what a trap on the ground adds to disarming it
        public int NpcWait;
        public string LeaderOid;
        // Ordered native direct follower array; null permits reconstruction for older save records.
        // A waiting NPC retains LeaderOid but is removed from this list (ai.c:1489).
        public List<string> FollowerOids;
        public long WaitUntilMs = -1; // absolute game clock; -1 means no wait-expiry event
        public int ItemSpell = -1;       // usable magic items: OBJ_F_ITEM_SPELL_1 (spell id; -1 = none — engine's 10000)
        internal Saves.ThrownItemRecord PendingThrow;
        public int[] AdditionalItemSpells;
        public int ItemAiAction;
        public int ItemSpellAt(int slot) => slot == 0 ? ItemSpell
            : slot > 0 && slot <= (AdditionalItemSpells?.Length ?? 0) ? AdditionalItemSpells[slot - 1] : -1;
        public int SpellMana;            // usable magic items: OBJ_F_ITEM_SPELL_MANA_STORE charges (1/use, negative = infinite)
        public int ManaStore;            // OBJ_F_ITEM_MANA_STORE: worn equipment's rechargeable casting reserve
        public uint SpellFlags;         // OBJ_F_SPELL_FLAGS; authored bits plus active invocation ownership
        public int ManaRechargeDebt;     // reserve consumed since the last completed recharge
        public float ManaRechargeElapsed; // simulation seconds since the current recharge event was scheduled
        public int WrittenSubtype = -1;  // written items: OBJ_F_WRITTEN_SUBTYPE (WRITTEN_TYPE_* — 5 = schematic); -1 = not written
        public int WrittenStartLine;     // written items: OBJ_F_WRITTEN_TEXT_START_LINE (a blueprint's schematic.mes key)
        public int NpcFlags;             // NPCs: OBJ_F_NPC_FLAGS (ONF_* — KOS 0x100, KOS_OVERRIDE 0x800, FENCE, …)

        // OBJ_F_NPC_FLAGS bits shared across systems (obj_flags.h) — the follower-order family.
        public const int OnfDemaintainSpells = 0x01000000;
        public const int OnfAiWaitHere = 0x08;   // ONF_AI_WAIT_HERE — told to wait (dialog `wa`; `uw` rejoins)
        public const int OnfAiSpreadOut = 0x10;  // ONF_AI_SPREAD_OUT — formation: follow at wider ranges
        public const int OnfJilted = 0x20;       // ONF_JILTED — abandoned by the PC (wait timer expired), or left on its own

        // The follower should look at its leader again (ai.c ai_check_leader): raised when the leader's
        // alignment changes (stat.c:739) or the follower's reaction to it is lowered (reaction.c:288),
        // together with the reason in critter flags 2.
        public const int OnfCheckLeader = 0x10000;           // ONF_CHECK_LEADER
        public const uint Ocf2TargetLock = 0x00200000; // OCF2_TARGET_LOCK
        public const uint Ocf2CheckReactionBad = 0x01000000; // OCF2_CHECK_REACTION_BAD
        public const uint Ocf2CheckAlignGood = 0x02000000;   // OCF2_CHECK_ALIGN_GOOD — the leader became better
        public const uint Ocf2CheckAlignBad = 0x04000000;    // OCF2_CHECK_ALIGN_BAD — the leader became worse
        public const uint Ocf2CheckLeaderReasons = Ocf2CheckReactionBad | Ocf2CheckAlignGood | Ocf2CheckAlignBad;
        public const int OnfKosOverride = 0x800; // ONF_KOS_OVERRIDE — never kill-on-sight (Charm sets it)
        public const int OnfNoAttack = 0x20000000; // ONF_NO_ATTACK — told to back off: takes no target, not even in self-defence

        /// <summary>Conjured by a summon spell (engine OSF_SUMMONED). Saved with its invocation
        /// or permanent spell objects, separately from ordinary follower records.</summary>
        public bool IsSummoned;

        // OBJ_F_CRITTER_FLAGS bits (obj_flags.h).
        internal const int JunkPilePrototype = 3023 + 20; // BP_JUNK_PILE, a basic prototype (ArcanumSectorDemo.BasicPrototypeOffset)
        public const int OcfUndead = 0x04;           // OCF_UNDEAD — no fatigue knockout; undead-only spell filters
        public const int OcfConcealed = 0x01;        // OCF_IS_CONCEALED: what sight asks
        public const int OcfMovingSilently = 0x02;   // OCF_MOVING_SILENTLY: what hearing asks; set and cleared with the first
        public const int OcfAnimal = 0x08;           // OCF_ANIMAL
        public const int OcfEncounter = 0x20000;     // OCF_ENCOUNTER — script CREATE_OBJECT, not a world-map ambush
        public const int OcfMechanical = 0x20000000; // OCF_MECHANICAL
        public const int OcfFleeing = 0x10;
        public const int OcfSurrendered = 0x4000;
        public string FleeingFromOid;

        /// <summary>It has given up (<c>ai_surrendered</c>). Whoever flees has not.</summary>
        public bool HasSurrendered => Type == ObjectType.Npc && (CritterFlags & (OcfFleeing | OcfSurrendered)) == OcfSurrendered;

        /// <summary>It has taken up its stance.</summary>
        public bool IsInCombat => Interaction.IsCreature(this) && (CritterFlags & CombatScriptCallbacks.CombatModeFlag) != 0;

        public Saves.NpcCombatMemory CombatMemory;
        public int CritterFlags;         // critters: OBJ_F_CRITTER_FLAGS (OCF_* — undead/animal/monster/mechanical …)
        public int AiPacket;             // NPCs: OBJ_F_NPC_AI_DATA — rules/ai_params.mes row (KOS/flee thresholds)
        public int SocialClass;          // NPCs: OBJ_F_NPC_SOCIAL_CLASS (SOCIAL_CLASS_* — 6 = guard)
        public int Origin;               // NPCs: OBJ_F_NPC_ORIGIN — home town/area id (guard protection, reputation filters)
        public int Faction;              // NPCs: OBJ_F_NPC_FACTION (0 = none; same nonzero faction = allies)
        public long StandpointDay;       // NPCs: OBJ_F_NPC_STANDPOINT_DAY — packed home tile 6:00–20:59 (0 = none)
        public long StandpointNight;     // NPCs: OBJ_F_NPC_STANDPOINT_NIGHT — packed home tile 21:00–5:59 (0 = none)
        public int TeleportMap;          // critters: OBJ_F_CRITTER_TELEPORT_MAP — the map the standpoints live on
        public bool StandpointSnapDone;  // the one-time forced snap on materialize ran (engine load-time pass)

        public const int OnfWanders = 0x1000;       // ONF_WANDERS — mills within 4 tiles of the standpoint
        public const int OnfWaypointsDay = 0x2;     // ONF_WAYPOINTS_DAY — walks its patrol route by day
        public const int OnfWaypointsNight = 0x4;   // ONF_WAYPOINTS_NIGHT — … by night
        public const int OnfWaypointsBed = 0x200;   // ONF_WAYPOINTS_BED — has looked for the bed at this standpoint
        public const int OnfWandersInDark = 0x2000; // ONF_WANDERS_IN_DARK — wanders seeking unlit tiles
        public int WillKosScriptNum;     // NPCs: SAP_WILL_KOS script — kill-on-sight veto hook (0 = none)
        public int ResurrectScriptNum; // SAP_RESURRECT can veto resurrection before state changes
        public int DyingScriptNum;       // SAP_DYING script — runs as the critter dies (story hooks; 0 = none)
        public int EnterCombatScriptNum; // SAP_ENTER_COMBAT script — runs when the critter turns hostile (0 = none)
        public int NewSectorScriptNum;   // SAP_NEW_SECTOR script — runs when the critter walks into a new sector (0 = none)
        public Vector2Int? NewSectorLast; // tracker for the NEW_SECTOR trigger (last sector seen)
        public int[] StatBase;           // NPCs: OBJ_F_CRITTER_STAT_BASE_IDX (proto/instance) — real base stats; null ⇒ defaults
        public int[] AuthoredEffects;      // NPCs: OBJ_F_CRITTER_EFFECTS_IDX as authored — effect.mes numbers
        public int[] AuthoredEffectCauses; // … and OBJ_F_CRITTER_EFFECT_CAUSE_IDX, the EFFECT_CAUSE_* of each
        public int[] SpellTech;          // OBJ_F_CRITTER_SPELL_TECH_IDX: ranks 0–15, mastery 16, degrees 17–24
        public int[] BasicSkills;        // NPCs: OBJ_F_CRITTER_BASIC_SKILL_IDX — ranks by BASIC_SKILL_* (combat/dialog)
        public int[] TechSkills;         // NPCs: OBJ_F_CRITTER_TECH_SKILL_IDX — ranks by TECH_SKILL_*
        public int[] Resistances;        // NPCs: OBJ_F_RESISTANCE_IDX — base damage resistances by RESISTANCE_TYPE_*
        public uint? UseArtId, InventoryArtId;
        public uint? PaperDollArtId;     // weapons, armour: OBJ_F_*_PAPER_DOLL_AID — the art worn on a doll
        public Sprite DollIcon;          // that art, once it has been asked for
        public int ArmorFlags = 2; // default medium torso armor (obj.c)
        public int? ArmorMagicAc;
        public int[] ArmorMagicResist;
        public int? ArmorAc;             // items: OBJ_F_ARMOR_AC_ADJ — armour's AC bonus
        public int? UnarmedBonusDamage;   // OBJ_F_ARMOR_UNARMED_BONUS_DAMAGE, when worn in the gauntlet slot
        public int UnidentifiedDescription; // items: OBJ_F_ITEM_DESCRIPTION_UNKNOWN, the name until the item is identified
        public int EffectsLine;             // items: OBJ_F_ITEM_DESCRIPTION_EFFECTS, a line of item_effect.mes
        public int ItemDiscipline = -1;   // OBJ_F_ITEM_DISCIPLINE: the TECH_* a technological item belongs to
        public int ArmorSilentMove;       // OBJ_F_ARMOR_SILENT_MOVE_ADJ: negative for armour that is heard
        public int ArmorMagicSilentMove;  // OBJ_F_ARMOR_MAGIC_SILENT_MOVE_ADJ, scaled by the wearer's aptitude
        public int[] NaturalDamage;       // OBJ_F_NPC_DAMAGE_IDX, min/max per damage type
        public int[] ArmorResist;        // items: OBJ_F_ARMOR_RESISTANCE_ADJ_IDX — armour's resistance bonus by type

        /// <summary>The combat model for this critter, created on first use. Uses the real parsed base stats +
        /// skills (<see cref="StatBase"/>/<see cref="BasicSkills"/>, keyed by STAT_*/BASIC_SKILL_*) when
        /// available — driving HP, weapon to-hit and dialog checks — else falls back to defaults. Resistances
        /// are read off this object in combat (<c>CombatStats.Resistance</c>). Returns null for non-critters.</summary>
        public Character.Critter EnsureCritter()
        {
            if (Critter != null) return Critter;
            if (Type != ObjectType.Npc && Type != ObjectType.Pc) return null;
            Character.CritterStats stats = StatBase != null
                ? Character.CritterStats.FromStatBase(StatBase)
                : Character.CritterStats.Default();
            // object_hp_max / critter_fatigue_max: the bought (×4) and the flat part of the pools.
            stats.HpPts = HpPoints;
            stats.HpAdj = HpAdjustment;
            stats.FatiguePts = FatiguePoints;
            stats.FatigueAdj = FatigueAdjustment;
            stats.RecalculateDerived();
            var npc = new Character.NpcCharacter(this, stats, DialogNum) { Reaction = ReactionBase, Level = stats.Level };
            if (StatBase != null && StatBase.Length > StatUnspentPoints) npc.UnspentPoints = StatBase[StatUnspentPoints];
            if (BasicSkills != null) npc.Skills.LoadBasic(BasicSkills);
            if (TechSkills != null) npc.Skills.LoadTech(TechSkills);
            if (SpellTech != null)
                for (int tech = 0; tech < npc.TechDegrees.Length && 17 + tech < SpellTech.Length; tech++)
                    npc.TechDegrees[tech] = System.Math.Clamp(SpellTech[17 + tech], 0, 7);
            LayAuthoredEffects(npc); // before the wound is fitted: they move the maximum of the pools
            // Spawn wounded: HpDamage is "damage taken" (current HP = MaxHp − HpDamage). A placed-dead corpse
            // (IsDead, e.g. the 32000 kill sentinel) keeps full damage → 0 HP; a live critter is clamped to
            // MaxHp − 1 so a stale/oversized authored wound can't accidentally spawn it dead.
            stats.HpDamage = IsDead ? stats.MaxHp
                           : (HpDamage > 0 ? System.Math.Min(HpDamage, stats.MaxHp - 1) : 0);
            Critter = npc;
            BindKnownSpells();
            return Critter;
        }

        private const int EffectCauseRace = 0, EffectCauseBackground = 1, EffectCauseClass = 2, EffectCauseGender = 9;

        // An NPC is made with an effect list of its own (OBJ_F_CRITTER_EFFECTS_IDX and its causes, on
        // the prototype and overridden on a placed object): the effects of its race, class and gender,
        // which every reading of a stat goes through (stat.c:513 effect_adjust_stat_level) — Sebastian's
        // intelligence is his base 9 and the +4 of his class. Of 3792 placed NPCs 1834 carry their own
        // list; the only other entries the shipped data holds are 162 speed penalties of a load
        // (effect 158, cause "item"), which are laid on as the load's own effect so that the next
        // weighing counts them (Encumbrance). The race, class and gender effects are marked authored
        // and are laid on at every build instead of being saved.
        private void LayAuthoredEffects(Character.Critter critter, bool identityOnly = false)
        {
            if (AuthoredEffects == null) return;
            using Character.CritterEffects.RebuildScope building = critter.Effects.Rebuilding(); // the list is read, not added to
            for (int i = 0; i < AuthoredEffects.Length; i++)
            {
                int cause = AuthoredEffectCauses != null && i < AuthoredEffectCauses.Length ? AuthoredEffectCauses[i] : EffectCauseRace;
                bool isIdentity = cause == EffectCauseRace || cause == EffectCauseBackground
                    || cause == EffectCauseClass || cause == EffectCauseGender;
                if (identityOnly && !isIdentity) continue;
                Character.Effect effect = Character.Casting.World.BuildAuthoredEffect(AuthoredEffects[i], cause);
                if (effect == null) continue; // an entry with nothing to change (the human race)
                effect.IsAuthored = isIdentity;
                critter.Effects.Add(effect);
            }
        }

        /// <summary>Gives the object the effect list it was made with — a follower's own, restored from
        /// a save over the list of the prototype its body was rebuilt from. A critter already built
        /// changes its race, class and gender effects for the new ones; the entries that live in play
        /// (a load's penalty) come from the save's own effect records.</summary>
        public void SetAuthoredEffects(int[] effects, int[] causes)
        {
            AuthoredEffects = effects;
            AuthoredEffectCauses = causes;
            Character.Critter critter = Critter;
            if (critter == null) return;
            using Character.CritterEffects.RebuildScope building = critter.Effects.Rebuilding();
            var old = new System.Collections.Generic.List<Character.Effect>();
            foreach (Character.Effect effect in critter.Effects.Active)
                if (effect.IsAuthored) old.Add(effect);
            foreach (Character.Effect effect in old) critter.Effects.Remove(effect);
            LayAuthoredEffects(critter, identityOnly: true);
        }

        /// <summary>The object has entries in its authored list that live and change in play (the
        /// penalties of a load): its saved effects are then written even when none is left.</summary>
        public bool HasLiveAuthoredEffects
        {
            get
            {
                if (AuthoredEffects == null) return false;
                for (int i = 0; i < AuthoredEffects.Length; i++)
                {
                    int cause = AuthoredEffectCauses != null && i < AuthoredEffectCauses.Length ? AuthoredEffectCauses[i] : EffectCauseRace;
                    if (cause != EffectCauseRace && cause != EffectCauseBackground && cause != EffectCauseClass
                        && cause != EffectCauseGender) return true;
                }

                return false;
            }
        }

        private const int StatLevel = 17, StatUnspentPoints = 21; // STAT_* indices in OBJ_F_CRITTER_STAT_BASE_IDX
        private const int SpellTechSlots = 25, FirstTechSlot = 17, MasterySlot = 16;

        /// <summary>The number of spells this critter knows in a college (engine
        /// <c>spell_college_level_get</c> on <c>OBJ_F_CRITTER_SPELL_TECH_IDX</c>).</summary>
        public int SpellCollegeLevel(int college)
            => SpellTech != null && college >= 0 && college < MasterySlot && college < SpellTech.Length
                ? Math.Clamp(SpellTech[college], 0, 5) : 0;

        public int SpellMastery => SpellTech != null && SpellTech.Length > MasterySlot &&
            SpellTech[MasterySlot] >= 0 && SpellTech[MasterySlot] < MasterySlot ? SpellTech[MasterySlot] : -1;

        public bool KnowsSpell(int id) => id >= 0 && id < 80 &&
            (SpellCollegeLevel(id / 5) > id % 5 || (Critter?.Spells.Knows(id) ?? false));

        private void CopySpellTech()
        {
            int mastery = SpellMastery;
            SpellTech = Resized(SpellTech, SpellTechSlots);
            SpellTech[MasterySlot] = mastery;
        }

        public void SetSpellCollegeLevel(int college, int level)
        {
            if (college < 0 || college >= MasterySlot) return;
            CopySpellTech();
            SpellTech[college] = Math.Clamp(level, 0, 5);
            if (Critter != null) BindCollegeSpells(college);
        }

        public bool TryGrantSpellMastery(int college)
        {
            if (SpellMastery != -1 || SpellCollegeLevel(college) < 5) return false;
            CopySpellTech();
            SpellTech[MasterySlot] = college;
            if (Type == ObjectType.Npc) HasGrown = true;
            return true;
        }

        internal void RestorePlayerSpells(int[] ids, int mastery)
        {
            CopySpellTech();
            Array.Clear(SpellTech, 0, MasterySlot);
            if (ids != null)
                foreach (int id in ids)
                    if (id >= 0 && id < 80) SpellTech[id / 5] = Math.Max(SpellTech[id / 5], id % 5 + 1);
            SpellTech[MasterySlot] = mastery >= 0 && mastery < MasterySlot ? mastery : -1;
        }

        private void BindCollegeSpells(int college)
        {
            int rank = SpellCollegeLevel(college);
            Critter.Spells.RemoveAboveRank(college, rank);
            for (int i = 0; i < rank; i++)
                Critter.Spells.Learn(Character.Casting.World.FindSpell(5 * college + i));
        }

        internal void BindKnownSpells()
        {
            if (Critter == null || SpellTech == null) return;
            for (int i = 0; i < MasterySlot; i++) BindCollegeSpells(i);
        }

        /// <summary>Writes the critter's levelled-up numbers back into the object's field arrays — the
        /// engine keeps them there, and the AI, dialog checks and the save read them from there.</summary>
        public void StoreCritterGrowth()
        {
            Character.Critter c = Critter;
            if (c == null) return;
            StatBase = Resized(StatBase, StatUnspentPoints + 1);
            for (int i = 0; i < Character.CritterStats.BasicCount; i++) StatBase[i] = c.Stats.Base((Character.Stat)i);
            StatBase[StatLevel] = c.Level;
            StatBase[StatUnspentPoints] = c.UnspentPoints;
            BasicSkills = c.Skills.PackedBasic();
            TechSkills = c.Skills.PackedTech();
            CopySpellTech();
            for (int tech = 0; tech < c.TechDegrees.Length; tech++) SpellTech[FirstTechSlot + tech] = c.TechDegrees[tech];
            HpPoints = c.Stats.HpPts;
            FatiguePoints = c.Stats.FatiguePts;
            HasGrown = true;
        }

        /// <summary>Loads saved growth: into the field arrays, and into the live critter when one exists.</summary>
        public void RestoreCritterGrowth(int[] statBase, int[] basicSkills, int[] techSkills, int[] spellTech,
            int hpPoints, int fatiguePoints)
        {
            if (statBase != null) StatBase = (int[])statBase.Clone();
            if (basicSkills != null) BasicSkills = (int[])basicSkills.Clone();
            if (techSkills != null) TechSkills = (int[])techSkills.Clone();
            if (spellTech != null) SpellTech = (int[])spellTech.Clone();
            HpPoints = hpPoints;
            FatiguePoints = fatiguePoints;
            HasGrown = true;

            Character.Critter c = Critter;
            if (c == null) return; // not built yet: EnsureCritter reads the arrays above
            if (spellTech != null) BindKnownSpells();
            if (StatBase != null)
            {
                for (int i = 0; i < Character.CritterStats.BasicCount && i < StatBase.Length; i++)
                    if (StatBase[i] > 0) c.Stats.SetBase((Character.Stat)i, StatBase[i]);
                if (StatBase.Length > StatLevel && StatBase[StatLevel] > 0) c.Level = StatBase[StatLevel];
                if (StatBase.Length > StatUnspentPoints) c.UnspentPoints = StatBase[StatUnspentPoints];
            }
            if (BasicSkills != null) c.Skills.LoadBasic(BasicSkills);
            if (TechSkills != null) c.Skills.LoadTech(TechSkills);
            if (SpellTech != null)
                for (int tech = 0; tech < c.TechDegrees.Length && FirstTechSlot + tech < SpellTech.Length; tech++)
                    c.TechDegrees[tech] = System.Math.Clamp(SpellTech[FirstTechSlot + tech], 0, 7);
            c.Stats.HpPts = HpPoints;
            c.Stats.FatiguePts = FatiguePoints;
            c.Stats.RecalculateDerived(c.Level);
        }

        internal void SetBaseAlignment(int value)
        {
            StatBase = Resized(StatBase, 20);
            StatBase[19] = value;
        }

        private static int[] Resized(int[] values, int length)
        {
            // Always a copy: an instance may still share its array with the prototype it came from.
            var copy = new int[System.Math.Max(length, values?.Length ?? 0)];
            if (values != null) System.Array.Copy(values, copy, values.Length);
            return copy;
        }

        // Identity + inventory: holders (containers/critters/player) own a list of item WorldObjects.
        public string Oid;               // this object's ObjectID key
        public string ParentOid;         // holder's OID key (items only), else null
        internal Saves.WorldDeltas.Baseline SaveBaseline; // what the map data said of it (WorldDeltas)
        internal Saves.WorldItemRecord Placement; // an item as the map data lays it out, until there is a record of it (WorldItemStore)
        public List<WorldObject> Inventory;  // lazily created when this object holds items

        public List<WorldObject> EnsureInventory() => Inventory ??= new List<WorldObject>();

        /// <summary>Who draws it anew when its art changes, supplied by the loader. A weak reference like that to its world.</summary>
        public System.WeakReference<IObjectPictures> Pictures;

        /// <summary>Its picture for the art it has now. Null where there is none.</summary>
        internal Sprite Redraw() => Pictures != null && Pictures.TryGetTarget(out IObjectPictures pictures) ? pictures.PictureOf(this) : null;

        /// <summary>Swap the art id and refresh the sprite (used when a door opens, etc.).</summary>
        public void SetArt(uint artId)
        {
            ArtId = artId;
            if (Pictures != null && View != null)
            {
                Sprite s = Redraw();
                if (s != null) View.sprite = s;
                IndexedWorld?.NoteFixture(this);
            }
        }
    }
}
