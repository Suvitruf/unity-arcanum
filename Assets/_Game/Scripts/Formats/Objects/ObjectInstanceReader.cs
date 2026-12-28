using System.Collections.Generic;

namespace Arcanum.Formats.Objects
{
    /// <summary>A weapon's combat stats, parsed from the <c>OBJ_F_WEAPON_*</c> fields (per damage type for
    /// the damage ranges). Tech complexity + range + ammo decide which skill governs the attack.</summary>
    public sealed class WeaponFields
    {
        public const int DamageTypeCount = 5;
        public int Flags;
        public int BonusToHit;
        public int SpeedFactor;
        public int MagicHitAdjustment;
        public int MagicCritHitChance;
        public int MagicCritMissChance;
        public int CritHitChart;        // OBJ_F_WEAPON_CRIT_HIT_CHART (CRIT_HIT_TYPE_*)
        public int CritMissChart;       // OBJ_F_WEAPON_CRIT_MISS_CHART (CRIT_MISS_TYPE_*)
        public int MagicCritHitEffect;  // severity of a critical hit
        public int MagicCritMissEffect; // severity of a critical miss
        public int MagicSpeedAdjustment;
        public int MagicRangeAdjustment;
        public readonly int[] MagicDamageAdjustment = new int[DamageTypeCount];
        public int Range = 1;
        public int MinStrength;
        public int MagicMinStrengthAdjustment; // OBJ_F_WEAPON_MAGIC_MIN_STRENGTH_ADJ
        public int AmmoType = 10000;
        public int AmmoConsumption = 1; // OBJ_F_WEAPON_AMMO_CONSUMPTION — ammo spent per shot
        public int MissileAid = -1; // OBJ_F_WEAPON_MISSILE_AID — projectile art id fired by a ranged weapon (−1 = none)
        public int MagicTechComplexity; // from the item group; −value = tech
        public readonly int[] DamageMin = new int[DamageTypeCount];
        public readonly int[] DamageMax = new int[DamageTypeCount];
    }

    /// <summary>One sparse OBJ_F_SCRIPTS entry, including the instance's local script state.</summary>
    public sealed class ObjectScriptAttachment
    {
        public int AttachmentPoint, Number;
        public uint Flags, Counters;
    }

    /// <summary>One placed object instance, decoded from a sector object list or a <c>.mob</c>.</summary>
    public sealed class ObjectInstance
    {
        public ObjectType Type { get; }

        /// <summary>Prototype number this instance derives from (<c>prototype_oid.d.a</c>).</summary>
        public int PrototypeNumber { get; }

        /// <summary>Raw packed <c>OBJ_F_LOCATION</c>, or null if not overridden on the instance.</summary>
        public long? Location { get; }

        /// <summary>Tile X within the sector (0..63), if a location was present.</summary>
        public int TileX => Location.HasValue ? (int)(Location.Value & 0x3F) : -1;

        public int TileY => Location.HasValue ? (int)((Location.Value >> 32) & 0x3F) : -1;

        /// <summary>Instance's own art id (<c>OBJ_F_CURRENT_AID</c>), or null if inherited from the prototype.</summary>
        public uint? CurrentArtId { get; }

        /// <summary>Sub-tile draw offset in screen pixels (<c>OBJ_F_OFFSET_X/Y</c>).</summary>
        public int OffsetX { get; }

        public int OffsetY { get; }

        /// <summary>Display-name id (<c>OBJ_F_DESCRIPTION</c>) into description.mes, or null if inherited from the prototype.</summary>
        public int? Description { get; internal set; }

        /// <summary>Object flags (<c>OBJ_F_FLAGS</c>, the <c>OF_*</c> bitset), or null if inherited from the prototype.</summary>
        public int? Flags { get; internal set; }

        /// <summary>Dialog number from the NPC's scripts (<c>SAP_DIALOG</c>, else <c>SAP_DIALOG_OVERRIDE</c>); 0 = none.</summary>
        public int DialogNum { get; internal set; }

        /// <summary>The <c>SAP_USE</c> script number from <c>OBJ_F_SCRIPTS</c> — the script that runs when this
        /// object is used/clicked (door teleporters, levers); 0 = none.</summary>
        public int UseScriptNum { get; internal set; }

        /// <summary>The <c>SAP_EXAMINE</c> script number — runs when the object is looked at (signs, examinable
        /// scenery; usually floats a line of text); 0 = none.</summary>
        public int ExamineScriptNum { get; internal set; }

        /// <summary>The <c>SAP_HEARTBEAT</c> / <c>SAP_FIRST_HEARTBEAT</c> script numbers — periodic ticks (AI,
        /// and self-gating NPCs that toggle off/kill themselves unless a quest flag is set); 0 = none.</summary>
        public int HeartbeatScriptNum { get; internal set; }

        public int FirstHeartbeatScriptNum { get; internal set; }

        /// <summary>The <c>SAP_BUY_OBJECT</c> script number — a merchant's veto hook, run when the PC offers
        /// an item for sale (<c>item_check_sell</c>); 0 = none.</summary>
        public int BuyObjectScriptNum { get; internal set; }

        /// <summary>The <c>SAP_WILL_KOS</c> script number — an NPC's veto hook over kill-on-sight decisions
        /// (<c>ai_check_kos</c>: script returns skip-default ⇒ never KOS that target); 0 = none.</summary>
        public int WillKosScriptNum { get; internal set; }

        /// <summary><c>SAP_DYING</c> / <c>SAP_ENTER_COMBAT</c> / <c>SAP_NEW_SECTOR</c> scripts (0 = none).</summary>
        public int DyingScriptNum { get; internal set; }
        public int ResurrectScriptNum { get; internal set; }

        public int EnterCombatScriptNum { get; internal set; }

        public int NewSectorScriptNum { get; internal set; }

        /// <summary>Every populated script slot (SAP index → script number) — audit/tooling surface; the
        /// gameplay-relevant slots above stay the fast path. Null when the object has no scripts.</summary>
        public List<KeyValuePair<int, int>> ScriptSlots { get; internal set; }

        /// <summary>Full authored script array. Null inherits the prototype; an empty array explicitly
        /// clears it. Includes zero script numbers and each slot's initial local flags/counters.</summary>
        public List<ObjectScriptAttachment> ScriptAttachments { get; internal set; }

        /// <summary>The <c>SAP_DIALOG_OVERRIDE</c> script number, kept separately from <see cref="DialogNum"/>
        /// (which already falls back to it): its <c>.dlg</c> also carries per-NPC barter chatter at lines
        /// 11999+range/100 (<c>dialog_copy_npc_override_msg</c>); 0 = none.</summary>
        public int DialogOverrideNum { get; internal set; }

        /// <summary><c>OBJ_F_HP_DAMAGE</c> — damage taken. A critter is dead (engine <c>critter_is_dead</c>:
        /// <c>hp_current ≤ 0</c>) when this reaches max HP; crash-site bodies are placed with the 32000 kill
        /// sentinel. 0 = none.</summary>
        public int HpDamage { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_REACTION_BASE</c>: the authored starting reaction toward the PC
        /// (engine default 50 = neutral); null if inherited from the prototype.</summary>
        public int? ReactionBase { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_RETAIL_PRICE_MULTIPLIER</c> — the merchant's markup percentage used
        /// by barter pricing (item.c <c>item_cost</c>); null if inherited from the prototype.</summary>
        public int? RetailPriceMultiplier { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_FLAGS</c> (<c>ONF_*</c>: KOS, KOS_OVERRIDE, FENCE, …); null if unset.</summary>
        public int? NpcFlags { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_AI_DATA</c> — the row index into <c>rules/ai_params.mes</c>
        /// (flee/KOS/alignment thresholds, engine <c>ai_copy_params</c>); null if unset.</summary>
        public int? AiData { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_GENERATOR_DATA</c> (field 301) — a monster generator's packed
        /// orders (made so far, total, concurrent, id, flags; monstergen.c); null if unset.</summary>
        public int? GeneratorData { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_SOCIAL_CLASS</c> (engine <c>SOCIAL_CLASS_*</c> — guards protect
        /// their town, shopkeepers barter, …); null if unset.</summary>
        public int? SocialClass { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_ORIGIN</c> — the home town/area id (guards protect same-origin
        /// critters; reputation effects can filter by it); null if unset.</summary>
        public int? Origin { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_STANDPOINT_DAY</c> — the packed tile the NPC stands at from
        /// 6:00–20:59 (engine <c>ai_standpoints_process</c>); null if unset.</summary>
        public long? StandpointDay { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_STANDPOINT_NIGHT</c> — the packed tile from 21:00–5:59; null if unset.</summary>
        public long? StandpointNight { get; internal set; }

        /// <summary>OBJ_F_NPC_WAYPOINTS_IDX — the patrol route, packed tile locations in order (null when
        /// the object stores none).</summary>
        public long[] Waypoints { get; internal set; }

        /// <summary>OBJ_F_NPC_WAYPOINT_CURRENT — the index of the waypoint being walked to.</summary>
        public int? WaypointCurrent { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_TELEPORT_MAP</c> — the map the standpoints live on
        /// (a cross-map commuter when it differs from the NPC's home map); null if unset.</summary>
        public int? TeleportMap { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_SUBSTITUTE_INVENTORY</c> — ObjectID of the merchant's store
        /// container (barter trades against its inventory, not the NPC's own); null if none.</summary>
        public byte[] SubstituteInventoryOid { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_EXPERIENCE_WORTH</c> (field 285) — XP the killer earns, via the engine
        /// formula <c>20 × worth / 100</c> (critter.c:702); null if inherited from the prototype.</summary>
        public int? ExperienceWorth { get; internal set; }
        public int? ExperiencePool { get; internal set; }

        /// <summary><c>OBJ_F_NAME</c> (field 22) — the object's name index (engine <c>SCT_OBJ_IS_NAMED</c>); null if unset.</summary>
        public int? NameIndex { get; internal set; }

        /// <summary>For items, <c>OBJ_F_ITEM_INV_LOCATION</c>: a worn slot (1000–1008) or a loose grid cell; -1 = unset.</summary>
        public int InvLocation { get; }

        /// <summary>For items, <c>OBJ_F_ITEM_INV_AID</c>: the compact inventory-icon art id, or null if inherited from the prototype.</summary>
        public uint? InvAid { get; }
        public uint? UseArtId { get; internal set; }
        /// <summary>For weapons and armour, <c>OBJ_F_WEAPON_PAPER_DOLL_AID</c> /
        /// <c>OBJ_F_ARMOR_PAPER_DOLL_AID</c>: the art the item is drawn with on a paper doll, or null if
        /// inherited from the prototype.</summary>
        public uint? PaperDollArtId { get; internal set; }
        public int? ArmorFlags { get; internal set; }

        /// <summary>For items, <c>OBJ_F_ITEM_WEIGHT</c> / <c>OBJ_F_ITEM_WORTH</c>; null if inherited from the prototype.</summary>
        public int? Weight { get; }
        public int? MagicWeightAdjustment { get; internal set; }

        public int? Worth { get; }

        /// <summary>Parsed <c>OBJ_F_WEAPON_*</c> combat stats; null unless this is a weapon record.</summary>
        public WeaponFields Weapon { get; internal set; }
        internal uint[] WeaponFieldBitmap { get; set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_STAT_BASE_IDX</c> — base stats indexed by <c>STAT_*</c>
        /// (STR..CHA = 0..7, LEVEL = 17); null if inherited from the prototype. Absent keys are 0.</summary>
        public int[] StatBase { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_SPELL_TECH_IDX</c> — spell college levels in slots 0–16
        /// and tech-discipline degrees in slots 17–24 (tech.c <c>SEVENTEEN</c>); null if inherited.</summary>
        public int[] SpellTech { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_EFFECTS_IDX</c> — the <c>rules/effect.mes</c> numbers
        /// laid on the critter (its race, class and gender, and what a load costs it), in the order
        /// stored; null if inherited from the prototype.</summary>
        public int[] Effects { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_EFFECT_CAUSE_IDX</c> — the <c>EFFECT_CAUSE_*</c> of
        /// each entry of <see cref="Effects"/>; null if inherited.</summary>
        public int[] EffectCauses { get; internal set; }

        /// <summary>For ammo items, <c>OBJ_F_AMMO_QUANTITY</c> / <c>OBJ_F_AMMO_TYPE</c> — the stack's shot
        /// count and which weapons feed on it (arrow/bullet/charge/fuel); null if inherited.</summary>
        public int? AmmoQuantity { get; internal set; }

        public int? AmmoItemType { get; internal set; }

        /// <summary><c>OBJ_F_MATERIAL</c> (sound classes) / <c>OBJ_F_SOUND_EFFECT</c> (the object's sound-id
        /// base — critter voice set, portal creak, weapon swing); null if inherited.</summary>
        public int? Material { get; internal set; }

        public int? SoundEffect { get; internal set; }

        /// <summary><c>OBJ_F_ITEM_MAGIC_TECH_COMPLEXITY</c> (negative = tech, its magnitude is the expertise
        /// % crafting demands) / <c>OBJ_F_ITEM_DISCIPLINE</c> (which <c>TECH_*</c> the item belongs to).</summary>
        public int? ItemComplexity { get; internal set; }

        public int? ItemDiscipline { get; internal set; }

        /// <summary><c>OBJ_F_ITEM_DESCRIPTION_UNKNOWN</c>: the name of the item while it is not identified.</summary>
        public int? ItemDescriptionUnknown { get; internal set; }

        /// <summary><c>OBJ_F_ITEM_DESCRIPTION_EFFECTS</c>: the line of item_effect.mes that says what the item does.</summary>
        public int? ItemDescriptionEffects { get; internal set; }

        /// <summary>Spell a usable magic item casts (<c>OBJ_F_ITEM_SPELL_1</c>; 10000 = none) and its charge
        /// store (<c>OBJ_F_ITEM_SPELL_MANA_STORE</c>: one per use, negative = infinite); null if unset.</summary>
        public int? ItemSpell { get; internal set; }
        public int?[] AdditionalItemSpells { get; internal set; }
        public int? ItemAiAction { get; internal set; }

        public int? SpellMana { get; internal set; }

        public int? ManaStore { get; internal set; }

        public uint? SpellFlags { get; internal set; }

        /// <summary>Merchant/container stock generator — a <c>rules/InvenSource.mes</c> set id
        /// (<c>OBJ_F_CRITTER_INVENTORY_SOURCE</c> / <c>OBJ_F_CONTAINER_INVENTORY_SOURCE</c>); null/0 = none.</summary>
        public int? InventorySource { get; internal set; }

        /// <summary>For armour items, <c>OBJ_F_ARMOR_AC_ADJ</c> — the AC bonus the armour grants; null otherwise.</summary>
        public int? ArmorAc { get; internal set; }
        public int? ArmorMagicAc { get; internal set; }
        public int[] ArmorMagicResist { get; internal set; }
        public int? UnarmedBonusDamage { get; internal set; }

        /// <summary><c>OBJ_F_ARMOR_SILENT_MOVE_ADJ</c> (156) and <c>OBJ_F_ARMOR_MAGIC_SILENT_MOVE_ADJ</c> (157):
        /// how much a piece of armour changes its wearer's silent movement (negative: it is noisy).</summary>
        public int? ArmorSilentMove { get; internal set; }
        public int? ArmorMagicSilentMove { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_BASIC_SKILL_IDX</c> / <c>OBJ_F_CRITTER_TECH_SKILL_IDX</c> —
        /// skill ranks indexed by <c>BASIC_SKILL_*</c> (12) / <c>TECH_SKILL_*</c> (4); null if inherited.</summary>
        public int[] BasicSkills { get; internal set; }

        public int[] TechSkills { get; internal set; }

        /// <summary><c>OBJ_F_RESISTANCE_IDX</c> — base damage resistances (%), indexed by <c>RESISTANCE_TYPE_*</c>
        /// (NORMAL,FIRE,ELECTRICAL,POISON,MAGIC); null if unset. For armour, <c>OBJ_F_ARMOR_RESISTANCE_ADJ_IDX</c>.</summary>
        public int[] Resistances { get; internal set; }

        public int[] ArmorResist { get; internal set; }
        public int[] NaturalDamage { get; internal set; } // OBJ_F_NPC_DAMAGE_IDX: min/max pairs per damage type

        /// <summary>Base max HP (<c>OBJ_F_HP_PTS</c>): a critter is dead when <c>HP_PTS − <see cref="HpDamage"/> ≤ 0</c>.
        /// Usually authored on the prototype; null if not overridden here.</summary>
        public int? HpPoints { get; internal set; }
        public int? HpAdjustment { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_FATIGUE_PTS</c> / <c>_ADJ</c> — the bought and the flat part
        /// of max fatigue (<c>critter_fatigue_max</c>: 4·PTS + ADJ + 2·(level + CN) + WP + 4).</summary>
        public int? FatiguePoints { get; internal set; }
        public int? FatigueAdjustment { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_AUTO_LEVEL_SCHEME</c> — the scheme that spends its
        /// character points (see <c>AutoLevelSchemes</c>); 0 = none.</summary>
        public int? AutoLevelScheme { get; internal set; }
        public int? GenericFlags { get; internal set; }
        public int? GenericUsageBonus { get; internal set; }
        public int? GenericUsageCountRemaining { get; internal set; }
        public int? NpcWait { get; internal set; }
        public byte[] FleeingFrom { get; internal set; }
        public byte[] CombatFocus { get; internal set; }
        public byte[] LastAttacker { get; internal set; }
        public List<string> EnemyOids { get; internal set; }
        public byte[] NpcLeader { get; internal set; }
        /// <summary>Ordered OBJ_F_CRITTER_FOLLOWER_IDX identities. Null inherits the prototype;
        /// an explicitly empty array removes inherited followers.</summary>
        public List<string> FollowerOids { get; internal set; }

        /// <summary>For items, <c>OBJ_F_ITEM_FLAGS</c> (<c>OIF_*</c>: identified, no_pickup, no_display, …); null if unset.</summary>
        public int? ItemFlags { get; internal set; }

        /// <summary>For gold piles, <c>OBJ_F_GOLD_QUANTITY</c> — the number of coins; null otherwise.</summary>
        public int? GoldQuantity { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_FLAGS</c> / <c>FLAGS2</c> (<c>OCF_*</c>: dead, sleeping, concealed,
        /// animal, mechanical, …); null if unset.</summary>
        public int? CritterFlags { get; internal set; }

        public int? CritterFlags2 { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_CRIT_HIT_CHART</c> — the body the critical tables see.</summary>
        public int? CritHitChart { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_PORTRAIT</c> — the portrait id; null if unset.</summary>
        public int? Portrait { get; internal set; }
        public string PlayerName { get; internal set; }
        public int? Background { get; internal set; }
        public int? BackgroundText { get; internal set; }

        /// <summary>For critters, <c>OBJ_F_CRITTER_DESCRIPTION_UNKNOWN</c> — the description id shown while
        /// the observer hasn't met this critter (engine <c>critter_description_get</c>: unmet → this,
        /// met → <see cref="Description"/> — how "Half Elf Priest" becomes "Arbalah"); null if unset.</summary>
        public int? DescriptionUnknown { get; internal set; }

        /// <summary>For NPCs, <c>OBJ_F_NPC_FACTION</c> — the faction number (drives who's hostile to whom); null if unset.</summary>
        public int? Faction { get; internal set; }

        /// <summary><c>OBJ_F_WALL_FLAGS</c> (<c>OWAF_*</c>); null if unset.</summary>
        public int? WallFlags { get; internal set; }

        /// <summary>Lock state for a portal (<c>OPF_*</c>) or container (<c>OCOF_*</c>); null if unset.</summary>
        public int? PortalFlags { get; internal set; }

        public int? ContainerFlags { get; internal set; }

        /// <summary><c>OBJ_F_TRAP_FLAGS</c>; bit 0 is the native busted-state query.</summary>
        public int? TrapFlags { get; internal set; }

        /// <summary><c>OBJ_F_TRAP_DIFFICULTY</c>: what a trap on the ground adds to the skill of who disarms it.</summary>
        public int? TrapDifficulty { get; internal set; }
        public uint? DestroyedArtId { get; internal set; }
        public int? SceneryRespawnDelay { get; internal set; }

        /// <summary>Lock difficulty + key id for a locked portal/container, and a key item's own id
        /// (<c>OBJ_F_*_LOCK_DIFFICULTY</c> / <c>_KEY_ID</c>, <c>OBJ_F_KEY_KEY_ID</c>); null if unset.</summary>
        public int? LockDifficulty { get; internal set; }
        public int? NotifyNpc { get; internal set; } // OBJ_F_PORTAL_NOTIFY_NPC / OBJ_F_CONTAINER_NOTIFY_NPC

        public int? KeyId { get; internal set; }
        public int[] KeyRingIds { get; internal set; }

        /// <summary>For written items (books/signs), <c>OBJ_F_WRITTEN_SUBTYPE</c> and the text line range
        /// (<c>_TEXT_START_LINE</c> / <c>_TEXT_END_LINE</c>) into a <c>.mes</c>; null if unset.</summary>
        public int? WrittenSubtype { get; internal set; }

        public int? TextStartLine { get; internal set; }
        public int? TextEndLine { get; internal set; }

        /// <summary>How the picture is laid over what is behind it (<c>OBJ_F_BLIT_FLAGS</c>, <c>TIG_ART_BLT_*</c>), how much is
        /// left of one that is seen through (<c>OBJ_F_BLIT_ALPHA</c>, of 255) and its size in percent (<c>OBJ_F_BLIT_SCALE</c>).</summary>
        public uint? BlitFlags { get; internal set; }
        public int? BlitAlpha { get; internal set; }
        public int? BlitScale { get; internal set; }

        /// <summary>The picture of the shadow under a creature (<c>OBJ_F_SHADOW</c>); all ones for none.</summary>
        public uint? ShadowAid { get; internal set; }

        /// <summary>Light this object emits (<c>OBJ_F_LIGHT_AID</c>); null/0 if it isn't a light source.</summary>
        public uint? LightAid { get; internal set; }
        public uint? LightFlags { get; internal set; }

        /// <summary>The light's packed colour (<c>OBJ_F_LIGHT_COLOR</c>, 0x00RRGGBB); null if unset.</summary>
        public int? LightColor { get; internal set; }

        /// <summary><c>OBJ_F_SCENERY_FLAGS</c> (<c>OSCF_*</c>: nocturnal, is-fire, …); null if unset.</summary>
        public int? SceneryFlags { get; internal set; }

        /// <summary>This instance's own object id (24-byte <c>ObjectID</c>) — the key inventory/parent refs point at.</summary>
        public byte[] Oid { get; }

        /// <summary>For items, the holder's object id (<c>OBJ_F_ITEM_PARENT</c>); null if on the ground / not an item.</summary>
        public byte[] ParentOid { get; }

        /// <summary>True if this object lives inside a container/critter inventory (so it shouldn't render on the map).</summary>
        public bool IsInInventory => ParentOid != null;

        public ObjectInstance(ObjectType type, int prototypeNumber, long? location, uint? currentArtId,
                              int offsetX, int offsetY, int? description = null, byte[] oid = null, byte[] parentOid = null,
                              int? flags = null, int dialogNum = 0, int invLocation = -1, uint? invAid = null,
                              int? weight = null, int? worth = null)
        {
            Type = type;
            PrototypeNumber = prototypeNumber;
            Location = location;
            CurrentArtId = currentArtId;
            OffsetX = offsetX;
            OffsetY = offsetY;
            Description = description;
            Oid = oid;
            ParentOid = parentOid;
            Flags = flags;
            DialogNum = dialogNum;
            InvLocation = invLocation;
            InvAid = invAid;
            Weight = weight;
            Worth = worth;
        }

        /// <summary>Whether an <c>ObjectID</c> names an object: its type (the first 16-bit word) is not 0,
        /// the null id. The objects a sector file holds itself — walls, scenery, portals, traps — carry
        /// the null id; the ones from <c>.mob</c> files a GUID (type 2).</summary>
        public static bool HasObjectId(byte[] oid) => oid != null && oid.Length >= 2 && (oid[0] != 0 || oid[1] != 0);

        /// <summary>Stable dictionary key for an <c>ObjectID</c> (hex of its 24 bytes), or null.</summary>
        public static string OidKey(byte[] oid) => oid == null ? null : System.BitConverter.ToString(oid);
    }

    /// <summary>
    /// Decodes Arcanum object instances using the validated field engine. Instance layout
    /// (arcanum-ce obj.c <c>obj_read</c>/<c>obj_inst_read_file</c>):
    /// <code>
    /// version(4)=119  prototype_oid(24)  object_oid(24)  type(4)  num_fields(2)  field_48(4*dwords)  [overridden fields]
    /// </code>
    /// Only fields whose <c>field_48</c> bit is set are stored, in field-enum order, each via the
    /// "fast" reader (INT32 raw; INT64/HANDLE/STRING/ARRAY = presence byte + payload).
    /// </summary>
    public static class ObjectInstanceReader
    {
        public const int ObjectFileVersion = 119;
        private const int OidSize = 24;                      // sizeof(ObjectID)
        private const int OidNumberOffset = 8;               // ObjectID.d.a
        private const int F_SHADOW = 5;                      // OBJ_F_SHADOW (INT32 art id)
        private const int F_BLIT_FLAGS = 9;                  // OBJ_F_BLIT_FLAGS (INT32) → TIG_ART_BLT_*
        private const int F_BLIT_ALPHA = 11;                 // OBJ_F_BLIT_ALPHA (INT32, 0–255)
        private const int F_BLIT_SCALE = 12;                 // OBJ_F_BLIT_SCALE (INT32, percent)
        private const int F_LIGHT_FLAGS = 13;
        private const int F_LIGHT_AID = 14;                  // OBJ_F_LIGHT_AID (INT32 art id) → object emits a light
        private const int F_LIGHT_COLOR = 15;                // OBJ_F_LIGHT_COLOR (INT32 tig_color 0x00RRGGBB)
        private const int F_DESTROYED_AID = 25;
        private const int F_SCENERY_RESPAWN_DELAY = 71;
        private const int F_SCENERY_FLAGS = 69;              // OBJ_F_SCENERY_FLAGS (INT32) → OSCF_* (nocturnal, is_fire, …)
        private const int F_TRAP_FLAGS = 307;               // OBJ_F_TRAP_FLAGS (INT32) → OTF_*
        private const int F_TRAP_DIFFICULTY = 308;          // OBJ_F_TRAP_DIFFICULTY (INT32)
        private const int F_OFFSET_X = 3;                    // OBJ_F_OFFSET_X (common field)
        private const int F_OFFSET_Y = 4;                    // OBJ_F_OFFSET_Y
        private const int F_FLAGS = 19;                      // OBJ_F_FLAGS (common INT32) → OF_* bitset
        private const int F_SPELL_FLAGS = 20;
        private const int F_HP_DAMAGE = 29;                  // OBJ_F_HP_DAMAGE — critter is dead when this ≥ max HP (crash bodies = 32000)
        private const int F_DESCRIPTION = 23;                // OBJ_F_DESCRIPTION (common INT32) → description.mes id
        private const int F_SCRIPTS = 32;                    // OBJ_F_SCRIPTS_IDX (SCRIPT array, indexed by SAP_*)
        private const int F_ITEM_PARENT = 88;                // OBJ_F_ITEM_PARENT (HANDLE) → holder's ObjectID
        private const int F_ITEM_MAGIC_WEIGHT_ADJ = 90;
        private const int F_ITEM_WEIGHT = 89;                // OBJ_F_ITEM_WEIGHT (INT32)
        private const int F_ITEM_WORTH = 91;                 // OBJ_F_ITEM_WORTH (INT32) → base coin value
        private const int F_ITEM_MANA_STORE = 92;            // worn equipment's rechargeable casting reserve
        private const int F_ITEM_DISCIPLINE = 97;           // OBJ_F_ITEM_DISCIPLINE → TECH_* the item belongs to
        private const int F_ITEM_DESCRIPTION_UNKNOWN = 98;  // OBJ_F_ITEM_DESCRIPTION_UNKNOWN → description.mes id
        private const int F_ITEM_DESCRIPTION_EFFECTS = 99;  // OBJ_F_ITEM_DESCRIPTION_EFFECTS → item_effect.mes id
        private const int F_ITEM_SPELL_1 = 100;              // OBJ_F_ITEM_SPELL_1 → spell a usable item casts (10000 = none)
        private const int F_ITEM_SPELL_MANA_STORE = 105;     // OBJ_F_ITEM_SPELL_MANA_STORE → charges (neg = infinite)
        private const int F_ITEM_AI_ACTION = 106;
        private const int F_ITEM_INV_AID = 93;               // OBJ_F_ITEM_INV_AID (INT32 art id) → compact inventory icon
        private const int F_ITEM_INV_LOCATION = 94;          // OBJ_F_ITEM_INV_LOCATION (INT32) → worn slot 1000–1008 or loose cell
        private const int F_NPC_REACTION_BASE = 295;         // OBJ_F_NPC_REACTION_BASE (INT32) → authored starting reaction
        private const int F_NPC_RETAIL_PRICE_MULTIPLIER = 293; // OBJ_F_NPC_RETAIL_PRICE_MULTIPLIER (INT32) → barter markup %
        private const int F_NPC_SUBSTITUTE_INVENTORY = 294; // OBJ_F_NPC_SUBSTITUTE_INVENTORY (HANDLE) → merchant store container
        private const int F_NPC_FLAGS = 280;                // OBJ_F_NPC_FLAGS (INT32) → ONF_* (KOS, FENCE, …)
        private const int F_NPC_GENERATOR_DATA = 301;       // OBJ_F_NPC_GENERATOR_DATA (INT32) → packed monster generator orders
        private const int F_NPC_AI_DATA = 282;              // OBJ_F_NPC_AI_DATA (INT32) → rules/ai_params.mes row
        private const int F_NPC_SOCIAL_CLASS = 296;         // OBJ_F_NPC_SOCIAL_CLASS (INT32) → SOCIAL_CLASS_*
        private const int F_NPC_ORIGIN = 291;               // OBJ_F_NPC_ORIGIN (INT32) → home town/area id
        private const int F_CRITTER_TELEPORT_MAP = 243;     // OBJ_F_CRITTER_TELEPORT_MAP (INT32) → standpoint's map
        private const int F_NPC_WAYPOINTS_IDX = 287;        // OBJ_F_NPC_WAYPOINTS_IDX (INT64 array of packed tiles)
        private const int F_NPC_WAYPOINT_CURRENT = 288;     // OBJ_F_NPC_WAYPOINT_CURRENT (INT32)
        private const int F_NPC_STANDPOINT_DAY = 289;       // OBJ_F_NPC_STANDPOINT_DAY (INT64 packed tile)
        private const int F_NPC_STANDPOINT_NIGHT = 290;     // OBJ_F_NPC_STANDPOINT_NIGHT (INT64 packed tile)
        private const int F_CRITTER_FATIGUE_PTS = 224;      // OBJ_F_CRITTER_FATIGUE_PTS (INT32)
        private const int F_CRITTER_FATIGUE_ADJ = 225;      // OBJ_F_CRITTER_FATIGUE_ADJ (INT32)
        private const int F_CRITTER_AUTO_LEVEL_SCHEME = 245; // OBJ_F_CRITTER_AUTO_LEVEL_SCHEME (INT32)
        private const int F_NPC_EXPERIENCE_WORTH = 285;      // OBJ_F_NPC_EXPERIENCE_WORTH (INT32) → kill XP (engine ×20/100)
        private const int F_NPC_EXPERIENCE_POOL = 286;       // remaining damage XP; explicit zero must survive inheritance
        private const int F_NAME = 22;                       // OBJ_F_NAME (INT32) → name index (SCT_OBJ_IS_NAMED)
        private const int F_MATERIAL = 30;                   // OBJ_F_MATERIAL (INT32) → Material (sound classes)
        private const int F_SOUND_EFFECT = 33;               // OBJ_F_SOUND_EFFECT (INT32) → per-object sound id base
        private const int F_ITEM_MAGIC_TECH_COMPLEXITY = 96; // OBJ_F_ITEM_MAGIC_TECH_COMPLEXITY (INT32) → −tech / +magic

        private const int F_ARMOR_MAGIC_AC_ADJ = 153;
        private const int F_ARMOR_MAGIC_RESISTANCE_ADJ = 155;
        private const int F_ARMOR_AC_ADJ = 152; // OBJ_F_ARMOR_AC_ADJ (INT32) → AC bonus this armor grants

        // OBJ_F_CRITTER_STAT_BASE_IDX (INT32_ARRAY) — base stats keyed by STAT_*: STR..CHA = 0..7, LEVEL = 17,
        // ALIGNMENT = 19, GENDER = 26, RACE = 27. We read the whole STAT_COUNT-sized array (absent keys read 0).
        private const int F_CRITTER_STAT_BASE = 220;
        private const int StatCount = 28;               // STAT_COUNT
        private const int F_RESISTANCE = 31;            // OBJ_F_RESISTANCE_IDX (common INT32_ARRAY) — base damage resistances
        private const int F_ARMOR_RESISTANCE_ADJ = 154; // OBJ_F_ARMOR_RESISTANCE_ADJ_IDX (INT32_ARRAY) — armour resist bonus
        private const int ResistanceCount = 5;          // RESISTANCE_TYPE_COUNT (NORMAL,FIRE,ELECTRICAL,POISON,MAGIC)
        private const int F_CRITTER_BASIC_SKILL = 221;  // OBJ_F_CRITTER_BASIC_SKILL_IDX (INT32_ARRAY) by BASIC_SKILL_*
        private const int F_CRITTER_SPELL_TECH = 223;   // OBJ_F_CRITTER_SPELL_TECH_IDX (INT32_ARRAY): colleges 0–16, tech 17–24
        private const int F_CRITTER_EFFECTS = 228;      // OBJ_F_CRITTER_EFFECTS_IDX (INT32_ARRAY): effect.mes numbers
        private const int F_CRITTER_EFFECT_CAUSE = 229; // OBJ_F_CRITTER_EFFECT_CAUSE_IDX (INT32_ARRAY): EFFECT_CAUSE_* of each
        private const int F_CRITTER_FLEEING_FROM = 230; // OBJ_F_CRITTER_FLEEING_FROM (HANDLE)
        private const int F_CRITTER_FOLLOWERS = 241;   // OBJ_F_CRITTER_FOLLOWER_IDX (HANDLE_ARRAY), ordered direct membership
        private const int F_CRITTER_TECH_SKILL = 222;   // OBJ_F_CRITTER_TECH_SKILL_IDX (INT32_ARRAY) by TECH_SKILL_*
        private const int BasicSkillCount = 12;         // BASIC_SKILL_COUNT

        private const int TechSkillCount = 4; // TECH_SKILL_COUNT

        // Weapon group (OBJ_F_WEAPON_*): begins at ordinal 111.
        private const int F_WEAPON_FLAGS = 112;
        // OBJ_F_WEAPON_PAPER_DOLL_AID / OBJ_F_ARMOR_PAPER_DOLL_AID (INT32 art id): how the item is drawn
        // when worn on a doll of the inventory window — each the field after its group's flags.
        private const int F_WEAPON_PAPER_DOLL_AID = 113, F_ARMOR_PAPER_DOLL_AID = 151;
        private const int F_WEAPON_BONUS_TO_HIT = 114;
        private const int F_WEAPON_DAMAGE_LOWER = 116; // INT32_ARRAY, indexed by damage type (0..4)
        private const int F_WEAPON_DAMAGE_UPPER = 117; // INT32_ARRAY
        private const int F_WEAPON_SPEED_FACTOR = 119;
        private const int F_WEAPON_MAGIC_HIT_ADJ = 115;
        private const int F_WEAPON_MAGIC_CRIT_HIT_CHANCE = 130;
        private const int F_WEAPON_MAGIC_CRIT_MISS_CHANCE = 133;
        private const int F_WEAPON_CRIT_HIT_CHART = 129, F_WEAPON_MAGIC_CRIT_HIT_EFFECT = 131;
        private const int F_WEAPON_CRIT_MISS_CHART = 132, F_WEAPON_MAGIC_CRIT_MISS_EFFECT = 134;
        private const int F_WEAPON_MAGIC_SPEED_ADJ = 120;
        private const int F_WEAPON_MAGIC_DAMAGE_ADJ = 118;
        private const int F_WEAPON_MAGIC_RANGE_ADJ = 122;
        private const int F_ARMOR_FLAGS = 150;
        private const int F_ARMOR_UNARMED_BONUS_DAMAGE = 158, F_NPC_DAMAGE_IDX = 303;
        private const int F_ARMOR_SILENT_MOVE_ADJ = 156, F_ARMOR_MAGIC_SILENT_MOVE_ADJ = 157;
        private const int F_ITEM_USE_AID_FRAGMENT = 95;

        private const int F_WEAPON_RANGE = 121; // 1 = melee
        private const int F_WEAPON_MIN_STRENGTH = 123;
        private const int F_WEAPON_MAGIC_MIN_STRENGTH_ADJ = 124;
        private const int F_WEAPON_AMMO_TYPE = 125; // 10000 = none
        private const int F_WEAPON_AMMO_CONSUMPTION = 126;
        private const int F_AMMO_QUANTITY = 142;     // OBJ_F_AMMO_QUANTITY — shots in an ammo stack
        private const int F_AMMO_TYPE = 143;         // OBJ_F_AMMO_TYPE — arrow/bullet/charge/fuel
        private const int F_WEAPON_MISSILE_AID = 127; // OBJ_F_WEAPON_MISSILE_AID → projectile art id (−1 = none)

        // Additional in-scope fields surfaced (all INT32). Ordinals from obj.h, verified against ObjectFieldData.OdType.
        private const int F_HP_PTS = 27;       // base max HP — hp_current = HP_PTS − HP_DAMAGE (≤0 ⇒ dead)
        private const int F_HP_ADJ = 28;
        private const int F_GENERIC_FLAGS = 211;
        private const int F_GENERIC_USAGE_BONUS = 212;
        private const int F_GENERIC_USAGE_COUNT = 213;
        private const int F_NPC_LEADER = 281;
        private const int F_NPC_COMBAT_FOCUS = 283, F_NPC_WHO_HIT_ME_LAST = 284, F_NPC_SHIT_LIST_IDX = 304;
        private const int F_NPC_WAIT = 300;
        private const int F_WALL_FLAGS = 39; // OWAF_* (never see-through)
        private const int F_PORTAL_FLAGS = 46; // OPF_* (locked / jammed / magically-held)
        private const int F_PORTAL_LOCK_DIFFICULTY = 47;
        private const int F_PORTAL_KEY_ID = 48;
        private const int F_CONTAINER_FLAGS = 56; // OCOF_*
        private const int F_CONTAINER_INVENTORY_SOURCE = 61;  // rules/InvenSource.mes set id (0 = none)
        private const int F_CRITTER_INVENTORY_SOURCE = 239;   // rules/InvenSource.mes set id (merchant stock)
        private const int F_PORTAL_NOTIFY_NPC = 49, F_CONTAINER_NOTIFY_NPC = 62;
        private const int F_CONTAINER_LOCK_DIFFICULTY = 57;
        private const int F_CONTAINER_KEY_ID = 58;
        private const int F_ITEM_FLAGS = 87;               // OIF_* (identified / no_pickup / no_display / …)
        private const int F_GOLD_QUANTITY = 165;           // coins in a gold pile
        private const int F_KEY_KEY_ID = 186;              // a key item's id (matches a portal/container KEY_ID)
        private const int F_KEY_RING_LIST_IDX = 194;
        private const int F_WRITTEN_SUBTYPE = 202;         // book vs sign vs plaque
        private const int F_WRITTEN_TEXT_START_LINE = 203; // book/sign text range into a .mes
        private const int F_WRITTEN_TEXT_END_LINE = 204;
        private const int F_CRITTER_FLAGS = 218;    // OCF_* (is_dead / sleeping / concealed / animal / …)
        private const int F_CRITTER_FLAGS2 = 219;   // OCF2_*
        private const int F_PC_BACKGROUND = 257;
        private const int F_PC_BACKGROUND_TEXT = 258;
        private const int F_PC_PLAYER_NAME = 270;
        private const int F_CRITTER_CRIT_HIT_CHART = 227; // CRIT_BODY_TYPE_*
        private const int F_CRITTER_PORTRAIT = 231; // portrait id
        private const int F_CRITTER_DESCRIPTION_UNKNOWN = 240; // unmet display name (critter_description_get)
        private const int F_NPC_FACTION = 292;      // NPC faction number

        // Script attachment points (indices into the OBJ_F_SCRIPTS array). SAP_USE fires when an object is
        // used (clicked) — doors/teleporters carry their .scr there; SAP_DIALOG* carry the NPC dialog number.
        private const int SAP_EXAMINE = 0; // fires when the object is looked at (signs, examinable scenery)
        private const int SAP_USE = 1;
        private const int SAP_DIALOG = 9;
        private const int SAP_FIRST_HEARTBEAT = 10; // fires once when the object first ticks
        private const int SAP_BUY_OBJECT = 17;      // merchant veto: "will I buy this item?" (item_check_sell)
        private const int SAP_RESURRECT = 18;
        private const int SAP_DYING = 12;           // death script (story hooks, guard broadcasts)
        private const int SAP_ENTER_COMBAT = 13;    // fires when the critter enters combat (banter/story)
        private const int SAP_NEW_SECTOR = 27;      // fires when the critter walks into a new sector
        private const int SAP_WILL_KOS = 22;        // NPC veto: "will I kill this on sight?" (ai_check_kos)
        private const int SAP_HEARTBEAT = 19;       // periodic tick (AI, self-gating NPCs that toggle off/kill)
        private const int SAP_DIALOG_OVERRIDE = 31;
        private const int ScriptNumOffset = 8; // num is the 3rd dword of a 12-byte Script entry

        // The corrections of a patch (RecordPatchTarget). A weapon's fields come from the record only where its
        // bitmap says so.
        internal static void SetMagicHitAdjustment(ObjectInstance record, int value)
        {
            if (record.Type != ObjectType.Weapon) return;
            OwnWeaponField(record, F_WEAPON_MAGIC_HIT_ADJ).MagicHitAdjustment = value;
        }

        internal static void SetComplexity(ObjectInstance record, int value)
        {
            record.ItemComplexity = value;
            if (record.Type == ObjectType.Weapon) OwnWeaponField(record, F_ITEM_MAGIC_TECH_COMPLEXITY).MagicTechComplexity = value;
        }

        private static WeaponFields OwnWeaponField(ObjectInstance record, int field)
        {
            if (record.Weapon == null)
            {
                record.Weapon = new WeaponFields();
                record.WeaponFieldBitmap ??= new uint[ObjectFieldEngine.DwordCount[(int)record.Type]];
            }
            int index = ObjectFieldEngine.ChangeIdx[field];
            if (record.WeaponFieldBitmap != null) record.WeaponFieldBitmap[index] |= (uint)ObjectFieldEngine.Mask[field];
            return record.Weapon;
        }

        // The numbers kept beside the full list, as Read fills them.
        internal static void SetScriptNumber(ObjectInstance record, int point, int number)
        {
            switch (point)
            {
                case SAP_EXAMINE: record.ExamineScriptNum = number; break;
                case SAP_USE: record.UseScriptNum = number; break;
                case SAP_DIALOG: record.DialogNum = number; break;
                case SAP_FIRST_HEARTBEAT: record.FirstHeartbeatScriptNum = number; break;
                case SAP_DYING: record.DyingScriptNum = number; break;
                case SAP_ENTER_COMBAT: record.EnterCombatScriptNum = number; break;
                case SAP_BUY_OBJECT: record.BuyObjectScriptNum = number; break;
                case SAP_RESURRECT: record.ResurrectScriptNum = number; break;
                case SAP_HEARTBEAT: record.HeartbeatScriptNum = number; break;
                case SAP_WILL_KOS: record.WillKosScriptNum = number; break;
                case SAP_NEW_SECTOR: record.NewSectorScriptNum = number; break;
                case SAP_DIALOG_OVERRIDE:
                    if (record.DialogNum == record.DialogOverrideNum) record.DialogNum = number;
                    record.DialogOverrideNum = number;
                    break;
            }
        }

        /// <summary>Copies the effective weapon fields from a sparse mobile and its prototype.
        /// Changed fields may explicitly contain zero, including zero speed and empty damage arrays.</summary>
        public static WeaponFields ResolveWeapon(ObjectInstance instance, WeaponFields prototype)
        {
            WeaponFields mobile = instance?.Weapon;
            if (mobile == null && prototype == null) return null;
            WeaponFields Source(int field)
            {
                if (mobile == null) return prototype;
                uint[] bits = instance.WeaponFieldBitmap;
                if (prototype == null || bits == null) return mobile;
                int index = ObjectFieldEngine.ChangeIdx[field];
                return index >= 0 && index < bits.Length && (bits[index] & ObjectFieldEngine.Mask[field]) != 0 ? mobile : prototype;
            }
            var result = new WeaponFields
            {
                Flags = Source(F_WEAPON_FLAGS).Flags,
                BonusToHit = Source(F_WEAPON_BONUS_TO_HIT).BonusToHit,
                SpeedFactor = Source(F_WEAPON_SPEED_FACTOR).SpeedFactor,
                MagicHitAdjustment = Source(F_WEAPON_MAGIC_HIT_ADJ).MagicHitAdjustment,
                MagicCritHitChance = Source(F_WEAPON_MAGIC_CRIT_HIT_CHANCE).MagicCritHitChance,
                MagicCritMissChance = Source(F_WEAPON_MAGIC_CRIT_MISS_CHANCE).MagicCritMissChance,
                CritHitChart = Source(F_WEAPON_CRIT_HIT_CHART).CritHitChart,
                CritMissChart = Source(F_WEAPON_CRIT_MISS_CHART).CritMissChart,
                MagicCritHitEffect = Source(F_WEAPON_MAGIC_CRIT_HIT_EFFECT).MagicCritHitEffect,
                MagicCritMissEffect = Source(F_WEAPON_MAGIC_CRIT_MISS_EFFECT).MagicCritMissEffect,
                MagicSpeedAdjustment = Source(F_WEAPON_MAGIC_SPEED_ADJ).MagicSpeedAdjustment,
                Range = Source(F_WEAPON_RANGE).Range,
                MagicRangeAdjustment = Source(F_WEAPON_MAGIC_RANGE_ADJ).MagicRangeAdjustment,
                MinStrength = Source(F_WEAPON_MIN_STRENGTH).MinStrength,
                MagicMinStrengthAdjustment = Source(F_WEAPON_MAGIC_MIN_STRENGTH_ADJ).MagicMinStrengthAdjustment,
                AmmoType = Source(F_WEAPON_AMMO_TYPE).AmmoType,
                AmmoConsumption = Source(F_WEAPON_AMMO_CONSUMPTION).AmmoConsumption,
                MissileAid = Source(F_WEAPON_MISSILE_AID).MissileAid,
                MagicTechComplexity = Source(F_ITEM_MAGIC_TECH_COMPLEXITY).MagicTechComplexity,
            };
            System.Array.Copy(Source(F_WEAPON_DAMAGE_LOWER).DamageMin, result.DamageMin, WeaponFields.DamageTypeCount);
            System.Array.Copy(Source(F_WEAPON_MAGIC_DAMAGE_ADJ).MagicDamageAdjustment, result.MagicDamageAdjustment, WeaponFields.DamageTypeCount);
            System.Array.Copy(Source(F_WEAPON_DAMAGE_UPPER).DamageMax, result.DamageMax, WeaponFields.DamageTypeCount);
            return result;
        }

        /// <summary>
        /// Reads one object starting at <paramref name="offset"/>, advancing it past the record.
        /// Set <paramref name="hasNumFields"/> false for prototype (<c>.pro</c>) records, which omit
        /// the 2-byte num_fields that instances (<c>.sec</c>/<c>.mob</c>) carry.
        /// </summary>
        /// <summary>Debug hook: when set, <see cref="Read"/> logs every present field's offset/size/type/value
        /// (the Formats assembly has no UnityEngine ref, so wire this to Debug.Log from Runtime/Editor). Used
        /// to find the proto field-walk desync — see documentation/combat-and-characters.md TODO.</summary>
        public static System.Action<string> DebugSink;

        public static ObjectInstance Read(byte[] b, ref int offset, bool hasNumFields = true)
        {
            int o = offset;
            int version = I32(b, o);
            o += 4;
            if (version != ObjectFileVersion)
                throw new DatFormatException($"object has version {version}, expected {ObjectFileVersion} at offset {offset}");

            // prototype_oid (24): d.a at +8 is the prototype number for OID_TYPE_A references.
            int protoNumber = I32(b, o + OidNumberOffset);
            o += OidSize;

            byte[] oid = Slice(b, o, OidSize);
            o += OidSize; // object_oid (instance's own id)
            int typeRaw = I32(b, o);
            o += 4;
            if (hasNumFields) o += 2; // num_fields (int16) — instances only, not prototypes

            var type = (ObjectType)typeRaw;
            if (typeRaw < 0 || typeRaw >= ObjectFieldEngine.DwordCount.Length)
                throw new DatFormatException($"object has unknown type {typeRaw} at offset {offset}");

            int ndw = ObjectFieldEngine.DwordCount[typeRaw];
            uint[] field48 = new uint[ndw];
            for (int i = 0; i < ndw; i++)
            {
                field48[i] = U32(b, o);
                o += 4;
            }

            DebugSink?.Invoke($"obj type={typeRaw} ndw={ndw} dataStart={o} len={b.Length}");

            long? location = null;
            uint? currentArtId = null;
            int offsetX = 0, offsetY = 0;
            int? description = null;
            int? flags = null;
            uint? spellFlags = null;
            byte[] parentOid = null;
            byte[] fleeingFrom = null, npcLeader = null, combatFocus = null, lastAttacker = null;
            List<string> followerOids = null, enemyOids = null;
            int? hpAdjustment = null, genericFlags = null, genericUsageBonus = null, genericUsageCount = null, npcWait = null;
            int dialogNum = 0;
            int useScriptNum = 0;
            int examineScriptNum = 0;
            int heartbeatScriptNum = 0;
            int firstHeartbeatScriptNum = 0;
            int buyObjectScriptNum = 0;
            int dialogOverrideNum = 0;
            int willKosScriptNum = 0;
            int resurrectScriptNum = 0;
            int dyingScriptNum = 0, enterCombatScriptNum = 0, newSectorScriptNum = 0;
            List<KeyValuePair<int, int>> allScripts = null;
            List<ObjectScriptAttachment> scriptAttachments = null;
            int hpDamage = 0;
            int? reactionBase = null;
            int? retailPriceMultiplier = null;
            byte[] substituteInventoryOid = null;
            int? npcFlags = null, aiData = null, socialClass = null, npcOrigin = null, generatorData = null;
            int? teleportMap = null;
            long? standpointDay = null, standpointNight = null;
            long[] waypoints = null;
            int? waypointCurrent = null;
            int? experienceWorth = null;
            int? fatiguePoints = null, fatigueAdjustment = null, autoLevelScheme = null;
            int? experiencePool = null;
            int? nameIndex = null;
            int[] statBase = null, spellTech = null, effects = null, effectCauses = null;
            int? ammoQuantity = null, ammoItemType = null;
            int? material = null, soundEffect = null;
            int? itemComplexity = null, itemDiscipline = null, itemDescriptionUnknown = null, itemDescriptionEffects = null;
            int? itemSpell = null, spellMana = null, manaStore = null;
            int?[] additionalItemSpells = null;
            int? itemAiAction = null;
            int? inventorySource = null;
            int? armorAc = null, armorMagicAc = null, armorFlags = null, unarmedBonusDamage = null, armorSilentMove = null, armorMagicSilentMove = null;
            uint? useArtId = null, paperDollArtId = null;
            int[] basicSkills = null, techSkills = null;
            int[] resistances = null, armorResist = null, armorMagicResist = null, naturalDamage = null;
            int invLocation = -1;
            uint? invAid = null;
            int? weight = null, worth = null, magicWeight = null;
            uint? lightAid = null, lightFlags = null, shadowAid = null, blitFlags = null;
            int? blitAlpha = null, blitScale = null;
            int? lightColor = null;
            int? sceneryFlags = null, trapFlags = null, trapDifficulty = null, sceneryRespawnDelay = null;
            uint? destroyedArtId = null;
            int? hpPoints = null, itemFlags = null, goldQuantity = null, critterFlags = null, critterFlags2 = null;
            string playerName = null;
            int? background = null, backgroundText = null;
            int? critHitChart = null;
            int? portrait = null, faction = null, wallFlags = null, portalFlags = null, containerFlags = null;
            int? descriptionUnknown = null;
            int? lockDifficulty = null, keyId = null, notifyNpc = null;
            int[] keyRingIds = null;
            int? writtenSubtype = null, textStartLine = null, textEndLine = null;
            WeaponFields wf = typeRaw == (int)ObjectType.Weapon ? new WeaponFields() : null;

            // Prototypes (.pro) store EVERY field in order (engine object_proto_enumerate_fields reads
            // begin+1..end with no bitmap check); instances (.sec/.mob, hasNumFields) store only the
            // overridden fields gated by the field_48 change bitmap. Filtering a proto by the bitmap skips
            // most fields and desyncs the walk — the bug behind the weapon/weight/worth garbage.
            bool readAllFields = !hasNumFields;

            foreach (int fld in EnumerateFields(typeRaw))
            {
                if (!readAllFields)
                {
                    int ci = ObjectFieldEngine.ChangeIdx[fld];
                    if (ci < 0 || ci >= ndw) continue;
                    if ((field48[ci] & ObjectFieldEngine.Mask[fld]) == 0) continue;
                }

                var od = (OdType)ObjectFieldData.OdType[fld];
                int dbgBefore = o; // capture start offset for the field, for the desync trace

                switch (fld)
                {
                    case ObjectFieldData.F_LOCATION:
                    {
                        byte present = b[o++];
                        if (present != 0)
                        {
                            location = I64(b, o);
                            o += 8;
                        }

                        break;
                    }
                    case ObjectFieldData.F_CURRENT_AID:
                        currentArtId = U32(b, o);
                        o += 4;
                        break;
                    case F_SHADOW:
                        shadowAid = U32(b, o);
                        o += 4;
                        break;
                    case F_BLIT_FLAGS:
                        blitFlags = U32(b, o);
                        o += 4;
                        break;
                    case F_BLIT_ALPHA:
                        blitAlpha = I32(b, o);
                        o += 4;
                        break;
                    case F_BLIT_SCALE:
                        blitScale = I32(b, o);
                        o += 4;
                        break;
                    case F_LIGHT_FLAGS:
                        lightFlags = U32(b, o);
                        o += 4;
                        break;
                    case F_LIGHT_AID:
                        lightAid = U32(b, o);
                        o += 4;
                        break;
                    case F_LIGHT_COLOR:
                        lightColor = I32(b, o);
                        o += 4;
                        break;
                    case F_DESTROYED_AID:
                        destroyedArtId = (uint)I32(b, o);
                        o += 4;
                        break;
                    case F_SCENERY_RESPAWN_DELAY:
                        sceneryRespawnDelay = I32(b, o);
                        o += 4;
                        break;
                    case F_SCENERY_FLAGS:
                        sceneryFlags = I32(b, o);
                        o += 4;
                        break;
                    case F_TRAP_FLAGS:
                        trapFlags = I32(b, o);
                        o += 4;
                        break;
                    case F_TRAP_DIFFICULTY:
                        trapDifficulty = I32(b, o);
                        o += 4;
                        break;
                    case F_FLAGS:
                        flags = I32(b, o);
                        o += 4;
                        break;
                    case F_HP_DAMAGE:
                        hpDamage = I32(b, o);
                        o += 4;
                        break;
                    case F_OFFSET_X:
                        offsetX = I32(b, o);
                        o += 4;
                        break;
                    case F_OFFSET_Y:
                        offsetY = I32(b, o);
                        o += 4;
                        break;
                    case F_DESCRIPTION:
                        description = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_MAGIC_WEIGHT_ADJ:
                        magicWeight = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_WEIGHT:
                        weight = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_WORTH:
                        worth = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_DISCIPLINE:
                        itemDiscipline = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_DESCRIPTION_UNKNOWN:
                        itemDescriptionUnknown = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_DESCRIPTION_EFFECTS:
                        itemDescriptionEffects = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_SPELL_1:
                        itemSpell = I32(b, o);
                        o += 4;
                        break;
                    case > F_ITEM_SPELL_1 and < F_ITEM_SPELL_MANA_STORE:
                        additionalItemSpells ??= new int?[4];
                        additionalItemSpells[fld - F_ITEM_SPELL_1 - 1] = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_AI_ACTION:
                        itemAiAction = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_SPELL_MANA_STORE:
                        spellMana = I32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_MANA_STORE:
                        manaStore = I32(b, o);
                        o += 4;
                        break;
                    case F_SPELL_FLAGS:
                        spellFlags = U32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_USE_AID_FRAGMENT: useArtId = U32(b, o); o += 4; break;
                    case F_WEAPON_PAPER_DOLL_AID:
                    case F_ARMOR_PAPER_DOLL_AID:
                        paperDollArtId = U32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_INV_AID:
                        invAid = U32(b, o);
                        o += 4;
                        break;
                    case F_ITEM_INV_LOCATION:
                        invLocation = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_REACTION_BASE:
                        reactionBase = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_RETAIL_PRICE_MULTIPLIER:
                        retailPriceMultiplier = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_FLAGS:
                        npcFlags = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_GENERATOR_DATA:
                        generatorData = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_AI_DATA:
                        aiData = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_SOCIAL_CLASS:
                        socialClass = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_ORIGIN:
                        npcOrigin = I32(b, o);
                        o += 4;
                        break;
                    case F_CRITTER_TELEPORT_MAP:
                        teleportMap = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_WAYPOINTS_IDX:
                        waypoints = ReadInt64Array(b, o);
                        o += FieldSize(b, o, od);
                        break;
                    case F_NPC_WAYPOINT_CURRENT:
                        waypointCurrent = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_STANDPOINT_DAY:
                    {
                        byte present = b[o++]; // INT64: presence byte + packed tile location
                        if (present != 0)
                        {
                            standpointDay = I64(b, o);
                            o += 8;
                        }

                        break;
                    }
                    case F_NPC_STANDPOINT_NIGHT:
                    {
                        byte present = b[o++];
                        if (present != 0)
                        {
                            standpointNight = I64(b, o);
                            o += 8;
                        }

                        break;
                    }
                    case F_NPC_SUBSTITUTE_INVENTORY:
                    {
                        byte present = b[o++]; // HANDLE: presence byte + 24-byte OID
                        if (present != 0)
                        {
                            substituteInventoryOid = Slice(b, o, OidSize);
                            o += OidSize;
                        }

                        break;
                    }
                    case F_NPC_EXPERIENCE_WORTH:
                        experienceWorth = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_EXPERIENCE_POOL:
                        experiencePool = I32(b, o);
                        o += 4;
                        break;
                    case F_NAME:
                        nameIndex = I32(b, o);
                        o += 4;
                        break;
                    case F_MATERIAL:
                        material = I32(b, o);
                        o += 4;
                        break;
                    case F_SOUND_EFFECT:
                        soundEffect = I32(b, o);
                        o += 4;
                        break;
                    case F_ARMOR_UNARMED_BONUS_DAMAGE: unarmedBonusDamage = I32(b, o); o += 4; break;
                    case F_ARMOR_SILENT_MOVE_ADJ: armorSilentMove = I32(b, o); o += 4; break;
                    case F_ARMOR_MAGIC_SILENT_MOVE_ADJ: armorMagicSilentMove = I32(b, o); o += 4; break;
                    case F_ARMOR_FLAGS: armorFlags = I32(b, o); o += 4; break;
                    case F_ARMOR_MAGIC_AC_ADJ:
                        armorMagicAc = I32(b, o);
                        o += 4;
                        break;
                    case F_ARMOR_AC_ADJ:
                        armorAc = I32(b, o);
                        o += 4;
                        break;
                    case F_HP_PTS:
                        hpPoints = I32(b, o);
                        o += 4;
                        break;
                    case F_HP_ADJ: hpAdjustment = I32(b, o); o += 4; break;
                    case F_CRITTER_FATIGUE_PTS: fatiguePoints = I32(b, o); o += 4; break;
                    case F_CRITTER_FATIGUE_ADJ: fatigueAdjustment = I32(b, o); o += 4; break;
                    case F_CRITTER_AUTO_LEVEL_SCHEME: autoLevelScheme = I32(b, o); o += 4; break;
                    case F_GENERIC_FLAGS: genericFlags = I32(b, o); o += 4; break;
                    case F_GENERIC_USAGE_BONUS: genericUsageBonus = I32(b, o); o += 4; break;
                    case F_GENERIC_USAGE_COUNT: genericUsageCount = I32(b, o); o += 4; break;
                    case F_NPC_WAIT: npcWait = I32(b, o); o += 4; break;
                    case F_CRITTER_FLEEING_FROM:
                        if (b[o++] != 0) { fleeingFrom = Slice(b, o, OidSize); o += OidSize; }
                        break;
                    case F_NPC_COMBAT_FOCUS:
                        if (b[o++] != 0) { combatFocus = Slice(b, o, OidSize); o += OidSize; }
                        else combatFocus = System.Array.Empty<byte>();
                        break;
                    case F_NPC_WHO_HIT_ME_LAST:
                        if (b[o++] != 0) { lastAttacker = Slice(b, o, OidSize); o += OidSize; }
                        else lastAttacker = System.Array.Empty<byte>();
                        break;
                    case F_NPC_SHIT_LIST_IDX:
                        enemyOids = ReadHandleArray(b, o);
                        o += FieldSize(b, o, od);
                        break;
                    case F_NPC_LEADER:
                        if (b[o++] != 0) { npcLeader = Slice(b, o, OidSize); o += OidSize; }
                        break;
                    case F_ITEM_FLAGS:
                        itemFlags = I32(b, o);
                        o += 4;
                        break;
                    case F_GOLD_QUANTITY:
                        goldQuantity = I32(b, o);
                        o += 4;
                        break;
                    case F_CRITTER_FLAGS:
                        critterFlags = I32(b, o);
                        o += 4;
                        break;
                    case F_CRITTER_FLAGS2:
                        critterFlags2 = I32(b, o);
                        o += 4;
                        break;
                    case F_PC_BACKGROUND: background = I32(b, o); o += 4; break;
                    case F_PC_BACKGROUND_TEXT: backgroundText = I32(b, o); o += 4; break;
                    case F_PC_PLAYER_NAME:
                        if (b[o] != 0)
                        {
                            int length = I32(b, o + 1);
                            if (length < 0 || length > b.Length - o - 6)
                                throw new DatFormatException("Invalid player name length.");
                            var chars = new char[length];
                            for (int i = 0; i < length; i++) chars[i] = (char)b[o + 5 + i];
                            playerName = new string(chars);
                        }
                        o += FieldSize(b, o, od);
                        break;
                    case F_CRITTER_CRIT_HIT_CHART:
                        critHitChart = I32(b, o);
                        o += 4;
                        break;
                    case F_CRITTER_PORTRAIT:
                        portrait = I32(b, o);
                        o += 4;
                        break;
                    case F_CRITTER_DESCRIPTION_UNKNOWN:
                        descriptionUnknown = I32(b, o);
                        o += 4;
                        break;
                    case F_NPC_FACTION:
                        faction = I32(b, o);
                        o += 4;
                        break;
                    case F_WALL_FLAGS:
                        wallFlags = I32(b, o);
                        o += 4;
                        break;
                    case F_PORTAL_FLAGS:
                        portalFlags = I32(b, o);
                        o += 4;
                        break;
                    case F_CONTAINER_INVENTORY_SOURCE:
                    case F_CRITTER_INVENTORY_SOURCE:
                        inventorySource = I32(b, o);
                        o += 4;
                        break;
                    case F_CONTAINER_FLAGS:
                        containerFlags = I32(b, o);
                        o += 4;
                        break;
                    case F_PORTAL_NOTIFY_NPC:
                    case F_CONTAINER_NOTIFY_NPC: notifyNpc = I32(b, o); o += 4; break;
                    case F_PORTAL_LOCK_DIFFICULTY:
                    case F_CONTAINER_LOCK_DIFFICULTY:
                        lockDifficulty = I32(b, o);
                        o += 4;
                        break;
                    case F_PORTAL_KEY_ID:
                    case F_CONTAINER_KEY_ID:
                    case F_KEY_KEY_ID:
                        keyId = I32(b, o);
                        o += 4;
                        break;
                    case F_KEY_RING_LIST_IDX:
                        int keyCount = b[o] != 0 ? I32(b, o + 5) : 0;
                        keyRingIds = new int[keyCount];
                        for (int i = 0; i < keyCount; i++) keyRingIds[i] = I32(b, o + 13 + i * 4);
                        o += FieldSize(b, o, od);
                        break;
                    case F_WRITTEN_SUBTYPE:
                        writtenSubtype = I32(b, o);
                        o += 4;
                        break;
                    case F_WRITTEN_TEXT_START_LINE:
                        textStartLine = I32(b, o);
                        o += 4;
                        break;
                    case F_WRITTEN_TEXT_END_LINE:
                        textEndLine = I32(b, o);
                        o += 4;
                        break;
                    case F_CRITTER_STAT_BASE:
                        statBase = ReadIntArray(b, o, StatCount);
                        o += FieldSize(b, o, od);
                        break;
                    case F_CRITTER_SPELL_TECH:
                        spellTech = ReadIntArray(b, o, 25);
                        if (spellTech != null) spellTech[16] = ArrayInt32(b, o, 16, -1); // 0 is Conveyance mastery
                        o += FieldSize(b, o, od);
                        break;
                    case F_CRITTER_EFFECTS:
                        effects = ReadIntList(b, o);
                        o += FieldSize(b, o, od);
                        break;
                    case F_CRITTER_EFFECT_CAUSE:
                        effectCauses = ReadIntList(b, o);
                        o += FieldSize(b, o, od);
                        break;
                    case F_CRITTER_BASIC_SKILL:
                        basicSkills = ReadIntArray(b, o, BasicSkillCount);
                        o += FieldSize(b, o, od);
                        break;
                    case F_CRITTER_TECH_SKILL:
                        techSkills = ReadIntArray(b, o, TechSkillCount);
                        o += FieldSize(b, o, od);
                        break;
                    case F_RESISTANCE:
                        resistances = ReadIntArray(b, o, ResistanceCount);
                        o += FieldSize(b, o, od);
                        break;
                    case F_NPC_DAMAGE_IDX:
                        naturalDamage = ReadIntArray(b, o, 2 * WeaponFields.DamageTypeCount) ?? System.Array.Empty<int>();
                        o += FieldSize(b, o, od);
                        break;
                    case F_ARMOR_MAGIC_RESISTANCE_ADJ:
                        armorMagicResist = ReadIntArray(b, o, ResistanceCount);
                        o += FieldSize(b, o, od);
                        break;
                    case F_ARMOR_RESISTANCE_ADJ:
                        armorResist = ReadIntArray(b, o, ResistanceCount);
                        o += FieldSize(b, o, od);
                        break;

                    // Weapon fields only populate on a weapon record (wf != null); otherwise they fall to default.
                    case F_ITEM_MAGIC_TECH_COMPLEXITY: // any item: crafting expertise; weapons also keep it
                        itemComplexity = I32(b, o);
                        if (wf != null) wf.MagicTechComplexity = itemComplexity.Value;
                        o += 4;
                        break;
                    case F_WEAPON_FLAGS when wf != null:
                        wf.Flags = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_BONUS_TO_HIT when wf != null:
                        wf.BonusToHit = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_SPEED_FACTOR when wf != null:
                        wf.SpeedFactor = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_MAGIC_HIT_ADJ when wf != null: wf.MagicHitAdjustment = I32(b, o); o += 4; break;
                    case F_WEAPON_MAGIC_CRIT_HIT_CHANCE when wf != null: wf.MagicCritHitChance = I32(b, o); o += 4; break;
                    case F_WEAPON_MAGIC_CRIT_MISS_CHANCE when wf != null: wf.MagicCritMissChance = I32(b, o); o += 4; break;
                    case F_WEAPON_CRIT_HIT_CHART when wf != null: wf.CritHitChart = I32(b, o); o += 4; break;
                    case F_WEAPON_CRIT_MISS_CHART when wf != null: wf.CritMissChart = I32(b, o); o += 4; break;
                    case F_WEAPON_MAGIC_CRIT_HIT_EFFECT when wf != null: wf.MagicCritHitEffect = I32(b, o); o += 4; break;
                    case F_WEAPON_MAGIC_CRIT_MISS_EFFECT when wf != null: wf.MagicCritMissEffect = I32(b, o); o += 4; break;
                    case F_WEAPON_MAGIC_SPEED_ADJ when wf != null:
                        wf.MagicSpeedAdjustment = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_MAGIC_RANGE_ADJ when wf != null: wf.MagicRangeAdjustment = I32(b, o); o += 4; break;
                    case F_WEAPON_MAGIC_DAMAGE_ADJ when wf != null:
                        for (int k = 0; k < WeaponFields.DamageTypeCount; k++) wf.MagicDamageAdjustment[k] = ArrayInt32(b, o, k);
                        o += FieldSize(b, o, od);
                        break;
                    case F_WEAPON_RANGE when wf != null:
                        wf.Range = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_MIN_STRENGTH when wf != null:
                        wf.MinStrength = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_MAGIC_MIN_STRENGTH_ADJ when wf != null:
                        wf.MagicMinStrengthAdjustment = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_AMMO_TYPE when wf != null:
                        wf.AmmoType = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_AMMO_CONSUMPTION when wf != null:
                        wf.AmmoConsumption = I32(b, o);
                        o += 4;
                        break;
                    case F_AMMO_QUANTITY:
                        ammoQuantity = I32(b, o);
                        o += 4;
                        break;
                    case F_AMMO_TYPE:
                        ammoItemType = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_MISSILE_AID when wf != null:
                        wf.MissileAid = I32(b, o);
                        o += 4;
                        break;
                    case F_WEAPON_DAMAGE_LOWER when wf != null:
                        for (int k = 0; k < WeaponFields.DamageTypeCount; k++) wf.DamageMin[k] = ArrayInt32(b, o, k);
                        o += FieldSize(b, o, od);
                        break;
                    case F_WEAPON_DAMAGE_UPPER when wf != null:
                        for (int k = 0; k < WeaponFields.DamageTypeCount; k++) wf.DamageMax[k] = ArrayInt32(b, o, k);
                        o += FieldSize(b, o, od);
                        break;

                    case F_CRITTER_FOLLOWERS:
                        followerOids = ReadHandleArray(b, o);
                        o += FieldSize(b, o, od);
                        break;
                    case F_ITEM_PARENT:
                    {
                        byte present = b[o++]; // HANDLE: presence byte + 24-byte OID
                        if (present != 0)
                        {
                            parentOid = Slice(b, o, OidSize);
                            o += OidSize;
                        }

                        break;
                    }
                    case F_SCRIPTS when od == OdType.ScriptArray:
                        scriptAttachments = b[o] != 0 ? ReadScriptAttachments(b, o) : new List<ObjectScriptAttachment>();
                        if (b[o] != 0) // sparse array: the conversation is at SAP_DIALOG; SAP_DIALOG_OVERRIDE is a
                        {
                            // separate generated/state-line dialog (e.g. *override.dlg, no entry at line 1)
                            dialogNum = ScriptNum(b, o, SAP_DIALOG);
                            dialogOverrideNum = ScriptNum(b, o, SAP_DIALOG_OVERRIDE); // also barter chatter overrides
                            if (dialogNum == 0) dialogNum = dialogOverrideNum;
                            useScriptNum = ScriptNum(b, o, SAP_USE);             // the use/teleport script (doors, levers)
                            examineScriptNum = ScriptNum(b, o, SAP_EXAMINE);     // look-at script (signs, often floats text)
                            heartbeatScriptNum = ScriptNum(b, o, SAP_HEARTBEAT); // periodic tick (AI / self-gating NPCs)
                            firstHeartbeatScriptNum = ScriptNum(b, o, SAP_FIRST_HEARTBEAT);
                            buyObjectScriptNum = ScriptNum(b, o, SAP_BUY_OBJECT); // merchant "will I buy this?" veto
                            willKosScriptNum = ScriptNum(b, o, SAP_WILL_KOS);     // "will I kill this on sight?" veto
                            dyingScriptNum = ScriptNum(b, o, SAP_DYING);
                            resurrectScriptNum = ScriptNum(b, o, SAP_RESURRECT);
                            enterCombatScriptNum = ScriptNum(b, o, SAP_ENTER_COMBAT);
                            newSectorScriptNum = ScriptNum(b, o, SAP_NEW_SECTOR);
                            allScripts = AllScriptSlots(b, o); // full slot list (audit tooling)
                        }

                        o += FieldSize(b, o, od);
                        break;

                    default: o += FieldSize(b, o, od); break;
                }

                if (DebugSink != null)
                {
                    string detail = od == OdType.Int32 && dbgBefore + 4 <= b.Length
                        ? $"i32={I32(b, dbgBefore)}"
                        : (dbgBefore < b.Length ? $"present={b[dbgBefore]}" : "OOB");
                    DebugSink($"  fld {fld,3}  off {dbgBefore,4}  size {o - dbgBefore,3}  {od,-12} {detail}");
                }
            }

            offset = o;
            return new ObjectInstance(type, protoNumber, location, currentArtId, offsetX, offsetY, description, oid, parentOid, flags, dialogNum, invLocation, invAid, weight, worth)
            {
                Weapon = wf,
                WeaponFieldBitmap = wf != null && !readAllFields ? field48 : null,
                LightAid = lightAid,
                ShadowAid = shadowAid,
                BlitFlags = blitFlags,
                BlitAlpha = blitAlpha,
                BlitScale = blitScale,
                LightFlags = lightFlags,
                LightColor = lightColor,
                SceneryFlags = sceneryFlags,
                SceneryRespawnDelay = sceneryRespawnDelay,
                DestroyedArtId = destroyedArtId,
                UseScriptNum = useScriptNum,
                ExamineScriptNum = examineScriptNum,
                HeartbeatScriptNum = heartbeatScriptNum,
                FirstHeartbeatScriptNum = firstHeartbeatScriptNum,
                BuyObjectScriptNum = buyObjectScriptNum,
                DialogOverrideNum = dialogOverrideNum,
                HpDamage = hpDamage,
                ReactionBase = reactionBase,
                RetailPriceMultiplier = retailPriceMultiplier,
                SubstituteInventoryOid = substituteInventoryOid,
                NpcFlags = npcFlags,
                AiData = aiData,
                GeneratorData = generatorData,
                SocialClass = socialClass,
                Origin = npcOrigin,
                StandpointDay = standpointDay,
                StandpointNight = standpointNight,
                Waypoints = waypoints,
                WaypointCurrent = waypointCurrent,
                TeleportMap = teleportMap,
                WillKosScriptNum = willKosScriptNum,
                DyingScriptNum = dyingScriptNum,
                ResurrectScriptNum = resurrectScriptNum,
                EnterCombatScriptNum = enterCombatScriptNum,
                NewSectorScriptNum = newSectorScriptNum,
                ScriptSlots = allScripts,
                ScriptAttachments = scriptAttachments,
                ExperienceWorth = experienceWorth,
                ExperiencePool = experiencePool,
                NameIndex = nameIndex,
                StatBase = statBase,
                SpellTech = spellTech,
                Effects = effects,
                EffectCauses = effectCauses,
                AmmoQuantity = ammoQuantity,
                AmmoItemType = ammoItemType,
                Material = material,
                SoundEffect = soundEffect,
                MagicWeightAdjustment = magicWeight,
                ItemComplexity = itemComplexity,
                ItemDiscipline = itemDiscipline,
                ItemDescriptionUnknown = itemDescriptionUnknown,
                ItemDescriptionEffects = itemDescriptionEffects,
                ItemSpell = itemSpell,
                AdditionalItemSpells = additionalItemSpells,
                ItemAiAction = itemAiAction,
                SpellMana = spellMana,
                ManaStore = manaStore,
                SpellFlags = spellFlags,
                InventorySource = inventorySource,
                ArmorAc = armorAc,
                ArmorMagicAc = armorMagicAc,
                ArmorMagicResist = armorMagicResist,
                UnarmedBonusDamage = unarmedBonusDamage,
                ArmorSilentMove = armorSilentMove,
                ArmorMagicSilentMove = armorMagicSilentMove,
                NaturalDamage = naturalDamage,
                ArmorFlags = armorFlags,
                UseArtId = useArtId,
                PaperDollArtId = paperDollArtId,
                BasicSkills = basicSkills,
                TechSkills = techSkills,
                Resistances = resistances,
                ArmorResist = armorResist,
                HpPoints = hpPoints,
                HpAdjustment = hpAdjustment,
                FatiguePoints = fatiguePoints,
                FatigueAdjustment = fatigueAdjustment,
                AutoLevelScheme = autoLevelScheme,
                GenericFlags = genericFlags,
                GenericUsageBonus = genericUsageBonus,
                GenericUsageCountRemaining = genericUsageCount,
                NpcWait = npcWait,
                FleeingFrom = fleeingFrom,
                CombatFocus = combatFocus,
                LastAttacker = lastAttacker,
                EnemyOids = enemyOids,
                NpcLeader = npcLeader,
                FollowerOids = followerOids,
                ItemFlags = itemFlags,
                GoldQuantity = goldQuantity,
                CritterFlags = critterFlags,
                CritterFlags2 = critterFlags2,
                CritHitChart = critHitChart,
                Portrait = portrait,
                PlayerName = playerName,
                Background = background,
                BackgroundText = backgroundText,
                DescriptionUnknown = descriptionUnknown,
                Faction = faction,
                WallFlags = wallFlags,
                PortalFlags = portalFlags,
                ContainerFlags = containerFlags,
                TrapFlags = trapFlags,
                TrapDifficulty = trapDifficulty,
                LockDifficulty = lockDifficulty,
                NotifyNpc = notifyNpc,
                KeyId = keyId,
                KeyRingIds = keyRingIds,
                WrittenSubtype = writtenSubtype,
                TextStartLine = textStartLine,
                TextEndLine = textEndLine,
            };
        }

        /// <summary>Reads a full sector object list. The count lives in the last 4 bytes of the sector.</summary>
        public static List<ObjectInstance> ReadSectorObjects(byte[] sectorBytes, int listStart)
        {
            int count = I32(sectorBytes, sectorBytes.Length - 4);
            var result = new List<ObjectInstance>(count);
            int o = listStart;
            for (int i = 0; i < count; i++)
                result.Add(Read(sectorBytes, ref o));
            return result;
        }

        private static IEnumerable<int> EnumerateFields(int type)
        {
            // Common fields first.
            for (int f = ObjectFieldData.F_BEGIN + 1; f < ObjectFieldData.F_END; f++)
                if (!IsMarker(f))
                    yield return f;

            // Then this type's ranges.
            int start = ObjectFieldData.TypeRangeOffset[type];
            int end = ObjectFieldData.TypeRangeOffset[type + 1];
            for (int r = start; r < end; r++)
                for (int f = ObjectFieldData.TypeRangeBegin[r] + 1; f < ObjectFieldData.TypeRangeEnd[r]; f++)
                    if (!IsMarker(f))
                        yield return f;
        }

        private static bool IsMarker(int fld)
        {
            var od = (OdType)ObjectFieldData.OdType[fld];
            return od == OdType.Begin || od == OdType.End;
        }

        private static int FieldSize(byte[] b, int o, OdType od)
        {
            switch (od)
            {
                case OdType.Int32: return 4;
                case OdType.Int64: return 1 + (b[o] != 0 ? 8 : 0);
                case OdType.Handle: return 1 + (b[o] != 0 ? OidSize : 0);
                case OdType.String:
                    return b[o] == 0 ? 1 : 1 + 4 + I32(b, o + 1) + 1;
                case OdType.Int32Array:
                case OdType.Int64Array:
                case OdType.UInt32Array:
                case OdType.UInt64Array:
                case OdType.ScriptArray:
                case OdType.QuestArray:
                case OdType.HandleArray:
                    if (b[o] == 0) return 1;
                    int size = I32(b, o + 1), count = I32(b, o + 5);
                    int dataBytes = size * count;
                    int bitsetCnt = I32(b, o + 1 + 12 + dataBytes);
                    return 1 + 12 + dataBytes + 4 + bitsetCnt * 4;
                default: return 0; // PTR / transient — not serialized
            }
        }

        // A sparse array of 8-byte values: presence byte, element size, count, …, the values in rank
        // order, then the bitmap of the indexes they belong to. A patrol route is read in index order.
        private static long[] ReadInt64Array(byte[] b, int o)
        {
            if (b[o] == 0) return null;
            int size = I32(b, o + 1), count = I32(b, o + 5), start = o + 13;
            if (size != 8) throw new DatFormatException($"INT64 array has element size {size}, expected 8");
            var result = new long[count];
            for (int rank = 0; rank < count; rank++) result[rank] = I64(b, start + rank * size);
            return result;
        }

        private static List<string> ReadHandleArray(byte[] b, int o)
        {
            var result = new List<string>();
            if (b[o] == 0) return result;
            int size = I32(b, o + 1), count = I32(b, o + 5), start = o + 13;
            int bits = start + size * count, words = I32(b, bits), rank = 0;
            if (size != OidSize) throw new DatFormatException($"ObjectID array has element size {size}, expected {OidSize}");
            for (int word = 0; word < words && rank < count; word++)
            {
                uint mask = U32(b, bits + 4 + word * 4);
                for (int bit = 0; bit < 32 && rank < count; bit++)
                {
                    if ((mask & (1u << bit)) == 0) continue;
                    result.Add(ObjectInstance.OidKey(Slice(b, start + rank++ * size, OidSize)));
                }
            }
            return result;
        }

        private static List<ObjectScriptAttachment> ReadScriptAttachments(byte[] b, int o)
        {
            int size = I32(b, o + 1), count = I32(b, o + 5), start = o + 13;
            int bits = start + size * count, words = I32(b, bits), rank = 0;
            var result = new List<ObjectScriptAttachment>();
            for (int word = 0; word < words && rank < count; word++)
            {
                uint mask = U32(b, bits + 4 + word * 4);
                for (int bit = 0; bit < 32 && rank < count; bit++)
                {
                    if ((mask & (1u << bit)) == 0) continue;
                    int entry = start + rank++ * size;
                    result.Add(new ObjectScriptAttachment
                    {
                        AttachmentPoint = word * 32 + bit,
                        Number = I32(b, entry + ScriptNumOffset),
                        Flags = U32(b, entry),
                        Counters = U32(b, entry + 4),
                    });
                }
            }
            return result;
        }

        // Every populated (sap → script num) pair in the sparse OBJ_F_SCRIPTS array (audit surface).
        private static List<KeyValuePair<int, int>> AllScriptSlots(byte[] b, int o)
        {
            int size = I32(b, o + 1);
            int count = I32(b, o + 5);
            int dataStart = o + 13;
            int bitsetOff = dataStart + size * count;
            int bitsetCnt = I32(b, bitsetOff);
            int bitsetData = bitsetOff + 4;
            List<KeyValuePair<int, int>> found = null;
            int rank = 0;
            for (int w = 0; w < bitsetCnt && rank < count; w++)
            {
                uint storage = U32(b, bitsetData + w * 4);
                for (int bit = 0; bit < 32 && rank < count; bit++)
                {
                    if ((storage & (1u << bit)) == 0) continue;
                    int num = I32(b, dataStart + rank * size + ScriptNumOffset);
                    rank++;
                    if (num != 0) (found ??= new List<KeyValuePair<int, int>>()).Add(
                        new KeyValuePair<int, int>(w * 32 + bit, num));
                }
            }
            return found;
        }

        // The Script.num at attachment index sap (0 if absent). The OBJ_F_SCRIPTS array is a sparse
        // SizeableArray: presence(1) + header{size,count,bitset_id}(12) + compact data(size*count) +
        // bitset{ cnt(4) + cnt dwords }. The engine (sa_get) maps key→slot via bitset_rank, gated by
        // bitset_test, so element `sap` is data[rank(sap)] only if its bit is set.
        private static int ScriptNum(byte[] b, int o, int sap)
        {
            int size = I32(b, o + 1);
            int count = I32(b, o + 5);
            int dataStart = o + 13;
            int bitsetOff = dataStart + size * count;
            int bitsetCnt = I32(b, bitsetOff); // number of 32-bit storage words
            int bitsetData = bitsetOff + 4;

            int word = sap >> 5;             // bitset_index_of
            if (word >= bitsetCnt) return 0; // bitset_test: past the stored words
            uint storage = U32(b, bitsetData + word * 4);
            uint bit = 1u << (sap & 31);        // bitset_mask_of
            if ((storage & bit) == 0) return 0; // bitset_test: not present

            int rank = PopCount(storage & (bit - 1)); // bits before sap in its word
            for (int w = 0; w < word; w++) rank += PopCount(U32(b, bitsetData + w * 4));
            if (rank >= count) return 0;

            return I32(b, dataStart + rank * size + ScriptNumOffset);
        }

        /// <summary>Reads the first <paramref name="count"/> elements of a sparse INT32 SizeableArray into a
        /// dense array (absent keys = 0), or null if the field isn't present. Does NOT advance the cursor —
        /// the caller still skips the field via <see cref="FieldSize"/>.</summary>
        /// <summary>A list kept in a sparse INT32 SizeableArray — every element stored, in the order of
        /// its keys (the engine appends an effect at index <c>count</c>, effect.c <c>effect_add</c>); null
        /// when the field is absent, empty when it is present with nothing in it.</summary>
        private static int[] ReadIntList(byte[] b, int o)
        {
            if (b[o] == 0) return null;
            int size = I32(b, o + 1), count = I32(b, o + 5);
            if (size != 4 || count <= 0) return System.Array.Empty<int>();
            var list = new int[count];
            for (int rank = 0; rank < count; rank++) list[rank] = I32(b, o + 13 + rank * size);
            return list;
        }

        private static int[] ReadIntArray(byte[] b, int o, int count)
        {
            if (b[o] == 0) return null;
            var arr = new int[count];
            for (int k = 0; k < count; k++) arr[k] = ArrayInt32(b, o, k);
            return arr;
        }

        /// <summary>Element <paramref name="key"/> of a sparse INT32 SizeableArray at <paramref name="o"/>
        /// (presence byte + {size,count,bitset}), or the supplied default if absent. Same bitset rank/test as <see cref="ScriptNum"/>.</summary>
        private static int ArrayInt32(byte[] b, int o, int key, int missing = 0)
        {
            if (b[o] == 0) return missing; // not present
            int size = I32(b, o + 1), count = I32(b, o + 5);
            int dataStart = o + 13;
            int bitsetData = dataStart + size * count + 4;
            int bitsetCnt = I32(b, dataStart + size * count);

            int word = key >> 5;
            if (word >= bitsetCnt) return missing;
            uint storage = U32(b, bitsetData + word * 4);
            uint bit = 1u << (key & 31);
            if ((storage & bit) == 0) return missing;

            int rank = PopCount(storage & (bit - 1));
            for (int w = 0; w < word; w++) rank += PopCount(U32(b, bitsetData + w * 4));
            if (rank >= count) return missing;
            return I32(b, dataStart + rank * size);
        }

        private static int PopCount(uint v)
        {
            v -= (v >> 1) & 0x55555555u;
            v = (v & 0x33333333u) + ((v >> 2) & 0x33333333u);
            return (int)((((v + (v >> 4)) & 0x0F0F0F0Fu) * 0x01010101u) >> 24);
        }

        private static byte[] Slice(byte[] b, int o, int len)
        {
            var r = new byte[len];
            System.Array.Copy(b, o, r, 0, len);
            return r;
        }

        private static int I32(byte[] b, int o) => b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
        private static uint U32(byte[] b, int o) => (uint)I32(b, o);
        private static long I64(byte[] b, int o) => (uint)I32(b, o) | ((long)I32(b, o + 4) << 32);
    }
}
