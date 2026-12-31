using System.Collections.Generic;
using System.IO;
using Arcanum.Formats.Database;

namespace Arcanum.Formats.Objects
{
    /// <summary>Arcanum object types (the <c>OBJ_TYPE_*</c> enum). Validated against real .pro files.</summary>
    public enum ObjectType
    {
        Wall = 0,
        Portal = 1,
        Container = 2,
        Scenery = 3,
        Projectile = 4,
        Weapon = 5,
        Ammo = 6,
        Armor = 7,
        Gold = 8,
        Food = 9,
        Scroll = 10,
        Key = 11,
        KeyRing = 12,
        Written = 13,
        Generic = 14,
        Pc = 15,
        Npc = 16,
        Trap = 17,
    }

    /// <summary>What we extract from a prototype for rendering: its number, type, and base art ID.</summary>
    public sealed class ObjectProtoInfo
    {
        public int ProtoNumber { get; }
        public ObjectType Type { get; }

        /// <summary>The <c>OBJ_F_CURRENT_AID</c> value — the sprite art ID for this prototype.</summary>
        public uint CurrentArtId { get; }

        /// <summary>The <c>OBJ_F_DESCRIPTION</c> id (into description.mes), or null if unset.</summary>
        public int? Description { get; }

        /// <summary>The prototype's <c>OBJ_F_FLAGS</c> (<c>OF_*</c> bitset), or null if unset.</summary>
        public int? Flags { get; }

        /// <summary>The prototype's dialog number (<c>OBJ_F_SCRIPTS</c>); 0 = none. NPC dialog usually lives here.</summary>
        public int DialogNum { get; }

        public List<ObjectScriptAttachment> ScriptAttachments { get; internal set; }

        /// <summary>The prototype's <c>SAP_USE</c> script number (<c>OBJ_F_SCRIPTS</c>); 0 = none. Door
        /// teleporters often carry their script on the prototype.</summary>
        public int UseScriptNum { get; }

        /// <summary>The prototype's <c>SAP_EXAMINE</c> script number (<c>OBJ_F_SCRIPTS</c>); 0 = none. Signs and
        /// examinable scenery usually carry their look-at script on the prototype.</summary>
        public int ExamineScriptNum { get; }

        /// <summary>The prototype's heartbeat / first-heartbeat script numbers (<c>OBJ_F_SCRIPTS</c>); 0 = none.</summary>
        public int HeartbeatScriptNum { get; }

        public int FirstHeartbeatScriptNum { get; }

        /// <summary>The prototype's <c>OBJ_F_ITEM_INV_AID</c> — the compact inventory-icon art id, or null if unset.</summary>
        public uint? InvAid { get; }

        /// <summary>The prototype's item weight / worth (<c>OBJ_F_ITEM_WEIGHT</c> / <c>OBJ_F_ITEM_WORTH</c>); 0 if unset.</summary>
        public int Weight { get; }
        public int? MagicWeightAdjustment { get; internal set; }

        public int Worth { get; }

        /// <summary>Parsed <c>OBJ_F_WEAPON_*</c> combat stats; null unless this is a weapon prototype.</summary>
        public WeaponFields Weapon { get; }

        /// <summary>The light this prototype emits (<c>OBJ_F_LIGHT_AID</c> / <c>OBJ_F_LIGHT_COLOR</c>); null
        /// unless it's a light source (lamps, torches, braziers).</summary>
        public uint? LightAid { get; }
        public uint? LightFlags { get; internal set; }

        /// <summary>How the picture is laid over what is behind it, how much is left of it and its size, see
        /// <see cref="ObjectInstance.BlitFlags"/>.</summary>
        public uint? BlitFlags { get; internal set; }
        public int? BlitAlpha { get; internal set; }
        public int? BlitScale { get; internal set; }

        /// <summary>The picture of the shadow under a creature (<c>OBJ_F_SHADOW</c>).</summary>
        public uint? ShadowAid { get; internal set; }

        public int? LightColor { get; }

        /// <summary><c>OBJ_F_SCENERY_FLAGS</c> (<c>OSCF_*</c>); null unless a scenery prototype that sets it.</summary>
        public int? SceneryFlags { get; }

        /// <summary><c>OBJ_F_NPC_REACTION_BASE</c> — the prototype's authored starting reaction (default 50);
        /// null if unset on the prototype.</summary>
        public int? ReactionBase { get; internal set; }

        /// <summary><c>OBJ_F_NPC_RETAIL_PRICE_MULTIPLIER</c> — the merchant markup percentage barter pricing
        /// feeds into <c>item_cost</c>; null if unset on the prototype.</summary>
        public int? RetailPriceMultiplier { get; internal set; }

        /// <summary>The prototype's <c>SAP_BUY_OBJECT</c> (merchant sale-veto), <c>SAP_DIALOG_OVERRIDE</c> and
        /// <c>SAP_WILL_KOS</c> (kill-on-sight veto) script numbers; 0 = none.</summary>
        public int BuyObjectScriptNum { get; internal set; }

        public int DialogOverrideNum { get; internal set; }

        public int WillKosScriptNum { get; internal set; }

        /// <summary><c>SAP_DYING</c> / <c>SAP_ENTER_COMBAT</c> / <c>SAP_NEW_SECTOR</c> scripts (0 = none).</summary>
        public int DyingScriptNum { get; internal set; }
        public int ResurrectScriptNum { get; internal set; }

        public int EnterCombatScriptNum { get; internal set; }

        public int NewSectorScriptNum { get; internal set; }

        /// <summary><c>OBJ_F_NPC_FLAGS</c> (<c>ONF_*</c>: KOS, KOS_OVERRIDE, FENCE, …); null if unset.</summary>
        public int? NpcFlags { get; internal set; }

        /// <summary><c>OBJ_F_NPC_AI_DATA</c> — the <c>rules/ai_params.mes</c> row (flee/KOS/alignment
        /// thresholds); null if unset.</summary>
        public int? AiData { get; internal set; }

        /// <summary><c>OBJ_F_NPC_SOCIAL_CLASS</c> (<c>SOCIAL_CLASS_*</c> — 6 = guard); null if unset.</summary>
        public int? SocialClass { get; internal set; }

        /// <summary><c>OBJ_F_NPC_ORIGIN</c> — the home town/area id; null if unset.</summary>
        public int? Origin { get; internal set; }

        /// <summary><c>OBJ_F_NPC_STANDPOINT_DAY</c> — packed home tile 6:00–20:59; null if unset.</summary>
        public long? StandpointDay { get; internal set; }

        /// <summary><c>OBJ_F_NPC_STANDPOINT_NIGHT</c> — packed home tile 21:00–5:59; null if unset.</summary>
        public long? StandpointNight { get; internal set; }

        /// <summary><c>OBJ_F_CRITTER_TELEPORT_MAP</c> — the map the standpoints live on; null if unset.</summary>
        public int? TeleportMap { get; internal set; }

        /// <summary><c>OBJ_F_NPC_EXPERIENCE_WORTH</c> — the prototype's authored kill-XP worth (engine awards
        /// <c>20 × worth / 100</c>); null if unset.</summary>
        public int? ExperienceWorth { get; internal set; }
        public int? ExperiencePool { get; internal set; }

        /// <summary><c>OBJ_F_NAME</c> — the prototype's name index (engine <c>SCT_OBJ_IS_NAMED</c>); null if unset.</summary>
        public int? NameIndex { get; internal set; }

        /// <summary><c>OBJ_F_CRITTER_STAT_BASE_IDX</c> — the prototype's base stats keyed by <c>STAT_*</c>
        /// (STR..CHA = 0..7, LEVEL = 17); null for non-critters. This is where most NPCs get their real stats.</summary>
        public int[] StatBase { get; internal set; }

        /// <summary><c>OBJ_F_CRITTER_SPELL_TECH_IDX</c> — spell college levels (slots 0–16) + tech degrees
        /// (17–24); most spellcasting NPCs get theirs from the prototype.</summary>
        public int[] SpellTech { get; internal set; }

        /// <summary><c>OBJ_F_CRITTER_EFFECTS_IDX</c> and <c>OBJ_F_CRITTER_EFFECT_CAUSE_IDX</c> — the
        /// effects a critter of this prototype is made with (race, class, gender) and what caused each.</summary>
        public int[] Effects { get; internal set; }
        public int[] EffectCauses { get; internal set; }

        /// <summary><c>OBJ_F_AMMO_QUANTITY</c> / <c>OBJ_F_AMMO_TYPE</c> for ammo prototypes; null otherwise.</summary>
        public int? AmmoQuantity { get; internal set; }

        public int? AmmoItemType { get; internal set; }

        /// <summary><c>OBJ_F_MATERIAL</c> / <c>OBJ_F_SOUND_EFFECT</c>; null if unset.</summary>
        public int? Material { get; internal set; }

        public int? SoundEffect { get; internal set; }

        /// <summary><c>OBJ_F_ITEM_MAGIC_TECH_COMPLEXITY</c> / <c>OBJ_F_ITEM_DISCIPLINE</c> — crafting reads
        /// the component's discipline + |complexity| as the required expertise; null if unset.</summary>
        public int? ItemComplexity { get; internal set; }

        public int? ItemDiscipline { get; internal set; }

        /// <summary>The name of the item while it is not identified, and the line of item_effect.mes that says what
        /// it does (see the instance reader).</summary>
        public int? ItemDescriptionUnknown { get; internal set; }

        public int? ItemDescriptionEffects { get; internal set; }

        /// <summary>Spell a usable magic item casts + its charge store (<c>OBJ_F_ITEM_SPELL_1</c> /
        /// <c>OBJ_F_ITEM_SPELL_MANA_STORE</c>); null if unset.</summary>
        public int? ItemSpell { get; internal set; }
        public int?[] AdditionalItemSpells { get; internal set; }
        public int? ItemAiAction { get; internal set; }

        public int? SpellMana { get; internal set; }

        public int? ManaStore { get; internal set; }

        public uint? SpellFlags { get; internal set; }

        /// <summary>Merchant/container stock generator (<c>rules/InvenSource.mes</c> set id); null/0 = none.</summary>
        public int? InventorySource { get; internal set; }

        /// <summary><c>OBJ_F_ARMOR_AC_ADJ</c> — the AC bonus an armour prototype grants; null otherwise.</summary>
        public int? ArmorAc { get; internal set; }
        public int? ArmorMagicAc { get; internal set; }
        public int[] ArmorMagicResist { get; internal set; }
        public int? UnarmedBonusDamage { get; internal set; }
        public int? ArmorSilentMove { get; internal set; }
        public int? ArmorMagicSilentMove { get; internal set; }
        public int? ArmorFlags { get; internal set; }
        public uint? UseArtId { get; internal set; }
        /// <summary>The prototype's <c>OBJ_F_WEAPON_PAPER_DOLL_AID</c> / <c>OBJ_F_ARMOR_PAPER_DOLL_AID</c>.</summary>
        public uint? PaperDollArtId { get; internal set; }

        /// <summary><c>OBJ_F_CRITTER_BASIC_SKILL_IDX</c> / <c>_TECH_SKILL_IDX</c> — the prototype's skill ranks.</summary>
        public int[] BasicSkills { get; internal set; }

        public int[] TechSkills { get; internal set; }

        /// <summary><c>OBJ_F_RESISTANCE_IDX</c> base resistances; <c>OBJ_F_ARMOR_RESISTANCE_ADJ_IDX</c> armour bonus.</summary>
        public int[] Resistances { get; internal set; }

        public int[] ArmorResist { get; internal set; }
        public int[] NaturalDamage { get; internal set; } // OBJ_F_NPC_DAMAGE_IDX: min/max pairs per damage type

        /// <summary>Base max HP (<c>OBJ_F_HP_PTS</c>) — combined with an instance's <c>HpDamage</c> to tell if a
        /// critter is dead; null if unset on the prototype.</summary>
        public int? HpPoints { get; internal set; }
        public int? HpAdjustment { get; internal set; }

        /// <summary><c>OBJ_F_CRITTER_FATIGUE_PTS</c> / <c>_ADJ</c> and <c>OBJ_F_CRITTER_AUTO_LEVEL_SCHEME</c>
        /// (see the instance reader); null if unset on the prototype.</summary>
        public int? FatiguePoints { get; internal set; }
        public int? FatigueAdjustment { get; internal set; }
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
        public List<string> FollowerOids { get; internal set; }

        /// <summary><c>OBJ_F_ITEM_FLAGS</c> (<c>OIF_*</c>) / <c>OBJ_F_GOLD_QUANTITY</c>; null if not an item / gold.</summary>
        public int? ItemFlags { get; internal set; }

        public int? GoldQuantity { get; internal set; }

        /// <summary><c>OBJ_F_CRITTER_FLAGS</c> / <c>FLAGS2</c> (dead, sleeping, animal, …) and the portrait id; null
        /// for non-critters.</summary>
        public int? CritterFlags { get; internal set; }

        public int? CritterFlags2 { get; internal set; }
        public int? CritHitChart { get; internal set; }
        public int? Portrait { get; internal set; }
        public string PlayerName { get; internal set; }
        public int? Background { get; internal set; }
        public int? BackgroundText { get; internal set; }

        /// <summary><c>OBJ_F_CRITTER_DESCRIPTION_UNKNOWN</c> — the unmet display name (see the instance reader).</summary>
        public int? DescriptionUnknown { get; internal set; }

        /// <summary><c>OBJ_F_NPC_FACTION</c> — the prototype's faction; null for non-NPCs.</summary>
        public int? Faction { get; internal set; }

        /// <summary><c>OBJ_F_WALL_FLAGS</c> (<c>OWAF_*</c>) of a wall prototype; null if unset.</summary>
        public int? WallFlags { get; internal set; }

        /// <summary>Lock/key for a portal or container prototype, and a key prototype's id; null if unset.</summary>
        public int? PortalFlags { get; internal set; }

        public int? ContainerFlags { get; internal set; }

        /// <summary><c>OBJ_F_TRAP_FLAGS</c>; null when inherited/unavailable.</summary>
        public int? TrapFlags { get; internal set; }
        public int? TrapDifficulty { get; internal set; }
        public uint? DestroyedArtId { get; internal set; }
        public int? SceneryRespawnDelay { get; internal set; }
        public int? LockDifficulty { get; internal set; }
        public int? NotifyNpc { get; internal set; } // OBJ_F_PORTAL_NOTIFY_NPC / OBJ_F_CONTAINER_NOTIFY_NPC
        public int? KeyId { get; internal set; }
        public int[] KeyRingIds { get; internal set; }

        /// <summary>Written-item (book/sign) subtype + text line range (<c>OBJ_F_WRITTEN_*</c>); null otherwise.</summary>
        public int? WrittenSubtype { get; internal set; }

        public int? TextStartLine { get; internal set; }
        public int? TextEndLine { get; internal set; }

        public ObjectProtoInfo(int protoNumber, ObjectType type, uint currentArtId, int? description = null,
                               int? flags = null, int dialogNum = 0, uint? invAid = null, int weight = 0, int worth = 0,
                               WeaponFields weapon = null, uint? lightAid = null, int? lightColor = null, int? sceneryFlags = null,
                               int useScriptNum = 0, int examineScriptNum = 0, int heartbeatScriptNum = 0, int firstHeartbeatScriptNum = 0)
        {
            HeartbeatScriptNum = heartbeatScriptNum;
            FirstHeartbeatScriptNum = firstHeartbeatScriptNum;
            SceneryFlags = sceneryFlags;
            ProtoNumber = protoNumber;
            Type = type;
            CurrentArtId = currentArtId;
            Description = description;
            Flags = flags;
            DialogNum = dialogNum;
            UseScriptNum = useScriptNum;
            ExamineScriptNum = examineScriptNum;
            InvAid = invAid;
            Weight = weight;
            Worth = worth;
            Weapon = weapon;
            LightAid = lightAid;
            LightColor = lightColor;
        }
    }

    /// <summary>
    /// Reads the leading fields of an Arcanum <c>.pro</c> prototype file. The full
    /// object field engine is large; for rendering we only need the prototype's
    /// number, type, and base art ID (<c>OBJ_F_CURRENT_AID</c>, the very first
    /// serialized field). Layout validated against the shipped <c>data/proto/*.pro</c>:
    /// <code>
    /// version(4)=119  prototype_oid(24)  object_oid(24)  type(4)  fieldBitmap(4*N)  CURRENT_AID(4) ...
    /// </code>
    /// where the proto number is <c>object_oid.d.a</c> (offset 0x24) and N is the
    /// per-type change-bitmap dword count.
    /// </summary>
    public static class ObjectProtoReader
    {
        private const int ObjectFileVersion = 119;
        private const int ObjectOidNumberOffset = 0x24; // object_oid.d.a (OID_TYPE_A)

        public static bool TryReadInfo(byte[] proto, out ObjectProtoInfo info) => TryReadInfo(proto, out info, out _);

        /// <param name="error">Why it cannot be read, or null.</param>
        public static bool TryReadInfo(byte[] proto, out ObjectProtoInfo info, out System.Exception error)
        {
            info = null;
            error = null;
            if (proto == null || proto.Length < 0x40)
            {
                error = new InvalidDataException($"a prototype has at least 64 bytes, not {proto?.Length ?? 0}");
                return false;
            }

            if (ReadInt(proto, 0) != ObjectFileVersion)
            {
                error = new InvalidDataException($"version {ReadInt(proto, 0)} instead of {ObjectFileVersion}");
                return false;
            }

            // A .pro is an object record without the instance-only num_fields; the field engine
            // walks it for every type (gives art id + description id), where the old fixed-offset
            // reader only handled a few static types.
            try
            {
                int off = 0;
                var p = ObjectInstanceReader.Read(proto, ref off, hasNumFields: false);
                int protoNumber = ReadInt(proto, ObjectOidNumberOffset);
                info =
                    new ObjectProtoInfo(protoNumber, p.Type, p.CurrentArtId ?? 0u, p.Description, p.Flags, p.DialogNum, p.InvAid, p.Weight ?? 0, p.Worth ?? 0, p.Weapon, p.LightAid, p.LightColor,
                        p.SceneryFlags, p.UseScriptNum, p.ExamineScriptNum, p.HeartbeatScriptNum, p.FirstHeartbeatScriptNum)
                    {
                        ScriptAttachments = p.ScriptAttachments,
                        LightFlags = p.LightFlags,
                        ShadowAid = p.ShadowAid,
                        BlitFlags = p.BlitFlags,
                        BlitAlpha = p.BlitAlpha,
                        BlitScale = p.BlitScale,
                        ReactionBase = p.ReactionBase,
                        RetailPriceMultiplier = p.RetailPriceMultiplier,
                        BuyObjectScriptNum = p.BuyObjectScriptNum,
                        DialogOverrideNum = p.DialogOverrideNum,
                        WillKosScriptNum = p.WillKosScriptNum,
                        DyingScriptNum = p.DyingScriptNum,
                        ResurrectScriptNum = p.ResurrectScriptNum,
                        EnterCombatScriptNum = p.EnterCombatScriptNum,
                        NewSectorScriptNum = p.NewSectorScriptNum,
                        NpcFlags = p.NpcFlags,
                        AiData = p.AiData,
                        SocialClass = p.SocialClass,
                        Origin = p.Origin,
                        ExperienceWorth = p.ExperienceWorth,
                        ExperiencePool = p.ExperiencePool,
                        NameIndex = p.NameIndex,
                        StatBase = p.StatBase,
                        SpellTech = p.SpellTech,
                        Effects = p.Effects,
                        EffectCauses = p.EffectCauses,
                        AmmoQuantity = p.AmmoQuantity,
                        AmmoItemType = p.AmmoItemType,
                        Material = p.Material,
                        SoundEffect = p.SoundEffect,
                        MagicWeightAdjustment = p.MagicWeightAdjustment,
                        ItemComplexity = p.ItemComplexity,
                        ItemDiscipline = p.ItemDiscipline,
                        ItemDescriptionUnknown = p.ItemDescriptionUnknown,
                        ItemDescriptionEffects = p.ItemDescriptionEffects,
                        ItemSpell = p.ItemSpell,
                        AdditionalItemSpells = p.AdditionalItemSpells,
                        ItemAiAction = p.ItemAiAction,
                        SpellMana = p.SpellMana,
                        ManaStore = p.ManaStore,
                        SpellFlags = p.SpellFlags,
                        InventorySource = p.InventorySource,
                        ArmorAc = p.ArmorAc,
                        ArmorMagicAc = p.ArmorMagicAc,
                        ArmorMagicResist = p.ArmorMagicResist,
                        UnarmedBonusDamage = p.UnarmedBonusDamage,
                        ArmorSilentMove = p.ArmorSilentMove,
                        ArmorMagicSilentMove = p.ArmorMagicSilentMove,
                        NaturalDamage = p.NaturalDamage,
                        ArmorFlags = p.ArmorFlags,
                        UseArtId = p.UseArtId,
                        PaperDollArtId = p.PaperDollArtId,
                        BasicSkills = p.BasicSkills,
                        TechSkills = p.TechSkills,
                        Resistances = p.Resistances,
                        ArmorResist = p.ArmorResist,
                        HpPoints = p.HpPoints,
                        HpAdjustment = p.HpAdjustment,
                        FatiguePoints = p.FatiguePoints,
                        FatigueAdjustment = p.FatigueAdjustment,
                        AutoLevelScheme = p.AutoLevelScheme,
                        GenericFlags = p.GenericFlags,
                        GenericUsageBonus = p.GenericUsageBonus,
                        GenericUsageCountRemaining = p.GenericUsageCountRemaining,
                        NpcWait = p.NpcWait,
                        FleeingFrom = p.FleeingFrom,
                        CombatFocus = p.CombatFocus,
                        LastAttacker = p.LastAttacker,
                        EnemyOids = p.EnemyOids,
                        NpcLeader = p.NpcLeader,
                        FollowerOids = p.FollowerOids,
                        ItemFlags = p.ItemFlags,
                        GoldQuantity = p.GoldQuantity,
                        CritterFlags = p.CritterFlags,
                        CritterFlags2 = p.CritterFlags2,
                        CritHitChart = p.CritHitChart,
                        Portrait = p.Portrait,
                        PlayerName = p.PlayerName,
                        Background = p.Background,
                        BackgroundText = p.BackgroundText,
                        DescriptionUnknown = p.DescriptionUnknown,
                        Faction = p.Faction,
                        WallFlags = p.WallFlags,
                        PortalFlags = p.PortalFlags,
                        ContainerFlags = p.ContainerFlags,
                        TrapFlags = p.TrapFlags,
                        TrapDifficulty = p.TrapDifficulty,
                        DestroyedArtId = p.DestroyedArtId,
                        SceneryRespawnDelay = p.SceneryRespawnDelay,
                        LockDifficulty = p.LockDifficulty,
                        NotifyNpc = p.NotifyNpc,
                        KeyId = p.KeyId,
                        KeyRingIds = p.KeyRingIds,
                        WrittenSubtype = p.WrittenSubtype,
                        TextStartLine = p.TextStartLine,
                        TextEndLine = p.TextEndLine,
                        StandpointDay = p.StandpointDay,
                        StandpointNight = p.StandpointNight,
                        TeleportMap = p.TeleportMap,
                    };
                return true;
            }
            catch (System.Exception e)
            {
                error = e;
                return false;
            }
        }

        private static int ReadInt(byte[] b, int o) =>
            b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
    }

    /// <summary>
    /// Loads prototypes by number from <c>proto/NNNNNN - Name.pro</c>, caching parsed results. The original has them
    /// loose in <c>data/</c>, a mod may bring its own in an archive. Used to resolve the art
    /// of placed scenery/walls/portals whose instances inherit it from their proto.
    /// </summary>
    public sealed class ProtoLibrary
    {
        private readonly DatVirtualFileSystem _vfs;
        private readonly Dictionary<int, string> _pathByNumber;
        private readonly Dictionary<int, ObjectProtoInfo> _cache = new Dictionary<int, ObjectProtoInfo>();

        private readonly System.Action<string, System.Exception> _onUnreadable;

        /// <param name="onUnreadable">Told once of each prototype that cannot be read: its file and what is wrong.</param>
        public ProtoLibrary(DatVirtualFileSystem vfs, System.Action<string, System.Exception> onUnreadable = null)
        {
            _vfs = vfs;
            _onUnreadable = onUnreadable;
            _pathByNumber = vfs != null ? FilesOf(vfs) : new Dictionary<int, string>();
        }

        /// <summary>The files of the prototypes by their numbers.</summary>
        public static Dictionary<int, string> FilesOf(DatVirtualFileSystem vfs) => vfs.FilesByNumber("proto/", ".pro", NumberOf);

        // "006103 - weapon.pro" → 6103. The names differ from one language to the next.
        private static int NumberOf(string name)
        {
            int digits = 0;
            while (digits < name.Length && char.IsDigit(name[digits])) digits++;
            return int.TryParse(name.Substring(0, digits), out int number) ? number : 0;
        }

        public int Count => _pathByNumber.Count;

        /// <summary>All known prototype numbers (unparsed). Use with <see cref="Get"/> to scan for protos of a
        /// given type — e.g. to pick starting items.</summary>
        public IEnumerable<int> Numbers => _pathByNumber.Keys;

        public ObjectProtoInfo Get(int protoNumber)
        {
            if (_cache.TryGetValue(protoNumber, out var cached)) return cached;
            ObjectProtoInfo info = null;
            if (_pathByNumber.TryGetValue(protoNumber, out string path))
            {
                if (!ObjectProtoReader.TryReadInfo(_vfs.ReadAllBytes(path), out info, out System.Exception error)) _onUnreadable?.Invoke(path, error);
                else info.PlayerName = _vfs.CodePageOf(path).Decode(info.PlayerName);
            }

            _cache[protoNumber] = info;
            return info;
        }
    }
}
