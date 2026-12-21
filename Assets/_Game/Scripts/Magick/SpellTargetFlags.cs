using System;
using System.Collections.Generic;

namespace Arcanum.Magick
{
    /// <summary>Native target and object flag values, shared by all spell component selectors.</summary>
    public static class SpellTargetFlags
    {
        public const ulong None = 0x0000000000000000UL;
        public const ulong Self = 0x0000000000000001UL;
        public const ulong Source = 0x0000000000000002UL;
        public const ulong Object = 0x0000000000000004UL;
        public const ulong ObjSelf = 0x0000000000000008UL;
        public const ulong ObjRadius = 0x0000000000000010UL;
        public const ulong ObjTPc = 0x0000000000000020UL;
        public const ulong ObjTCritter = 0x0000000000000040UL;
        public const ulong ObjStCritterAnimal = 0x0000000000000080UL;
        public const ulong ObjStCritterDead = 0x0000000000000100UL;
        public const ulong ObjStCritterUndead = 0x0000000000000200UL;
        public const ulong ObjStCritterDemon = 0x0000000000000400UL;
        public const ulong ObjStCritterMechanical = 0x0000000000000800UL;
        public const ulong ObjStCritterGood = 0x0000000000001000UL;
        public const ulong ObjStCritterEvil = 0x0000000000002000UL;
        public const ulong ObjStCritterUnrevivifiable = 0x0000000000004000UL;
        public const ulong ObjStCritterUnresurrectable = 0x0000000000008000UL;
        public const ulong ObjTPortal = 0x0000000000010000UL;
        public const ulong ObjTContainer = 0x0000000000020000UL;
        public const ulong ObjStOpenableLocked = 0x0000000000040000UL;
        public const ulong ObjTWall = 0x0000000000080000UL;
        public const ulong ObjDamaged = 0x0000000000100000UL;
        public const ulong ObjDamagedPoisoned = 0x0000000000200000UL;
        public const ulong ObjPoisoned = 0x0000000000400000UL;
        public const ulong ObjMStone = 0x0000000000800000UL;
        public const ulong ObjMFlesh = 0x0000000001000000UL;
        public const ulong ObjInven = 0x0000000002000000UL;
        public const ulong ObjWeightBelow5 = 0x0000000004000000UL;
        public const ulong ObjInWall = 0x0000000008000000UL;
        public const ulong ObjNoSelf = 0x0000000010000000UL;
        public const ulong ObjNoTPc = 0x0000000020000000UL;
        public const ulong ObjNoStCritterAnimal = 0x0000000040000000UL;
        public const ulong ObjNoStCritterDead = 0x0000000080000000UL;
        public const ulong ObjNoStCritterUndead = 0x0000000100000000UL;
        public const ulong ObjNoStCritterDemon = 0x0000000200000000UL;
        public const ulong ObjNoStCritterMechanical = 0x0000000400000000UL;
        public const ulong ObjNoStCritterGood = 0x0000000800000000UL;
        public const ulong ObjNoStCritterEvil = 0x0000001000000000UL;
        public const ulong ObjNoStCritterUnrevivifiable = 0x0000002000000000UL;
        public const ulong ObjNoStCritterUnresurrectable = 0x0000004000000000UL;
        public const ulong ObjNoStOpenableLocked = 0x0000008000000000UL;
        public const ulong ObjNoStMagicallyHeld = 0x0000010000000000UL;
        public const ulong ObjNoTWall = 0x0000020000000000UL;
        public const ulong ObjNoDamaged = 0x0000040000000000UL;
        public const ulong ObjNoMStone = 0x0000080000000000UL;
        public const ulong ObjNoInven = 0x0000100000000000UL;
        public const ulong ObjNoInvulnerable = 0x0000200000000000UL;
        public const ulong Summoned = 0x0000400000000000UL;
        public const ulong Tile = 0x0000800000000000UL;
        public const ulong TileSelf = 0x0001000000000000UL;
        public const ulong TilePathableTo = 0x0002000000000000UL;
        public const ulong TileEmpty = 0x0004000000000000UL;
        public const ulong TileEmptyImmobiles = 0x0008000000000000UL;
        public const ulong TileNoEmpty = 0x0010000000000000UL;
        public const ulong TileRadius = 0x0020000000000000UL;
        public const ulong TileRadiusWall = 0x0040000000000000UL;
        public const ulong TileOffscreen = 0x0080000000000000UL;
        public const ulong TileIndoorOrOutdoorMatch = 0x0100000000000000UL;
        public const ulong Cone = 0x0200000000000000UL;
        public const ulong AllPartyCritters = 0x0400000000000000UL;
        public const ulong PartyCritter = 0x0800000000000000UL;
        public const ulong NonPartyCritters = 0x1000000000000000UL;
        public const ulong ParentObj = 0x2000000000000000UL;
        public const ulong AttackerObj = 0x4000000000000000UL;
        public const ulong List = 0x8000000000000000UL;
    }

    internal static class SpellFlagLookup
    {
        private static readonly Dictionary<string, ulong> Targets = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase)
        {
            { "Tgt_None", 0x0000000000000000UL },
            { "Tgt_Self", 0x0000000000000001UL },
            { "Tgt_Source", 0x0000000000000002UL },
            { "Tgt_Object", 0x0000000000000004UL },
            { "Tgt_Obj_Self", 0x000000000000000CUL },
            { "Tgt_Obj_Radius", 0x0000000000000010UL },
            { "Tgt_Obj_T_PC", 0x0000000000000024UL },
            { "Tgt_Obj_T_Critter", 0x0000000000000044UL },
            { "Tgt_Obj_ST_Critter_Animal", 0x00000000000000C4UL },
            { "Tgt_Obj_ST_Critter_Dead", 0x0000000000000144UL },
            { "Tgt_Obj_ST_Critter_Undead", 0x0000000000000244UL },
            { "Tgt_Obj_ST_Critter_Demon", 0x0000000000000444UL },
            { "Tgt_Obj_ST_Critter_Mechanical", 0x0000000000000844UL },
            { "Tgt_Obj_ST_Critter_Good", 0x0000000000001044UL },
            { "Tgt_Obj_ST_Critter_Evil", 0x0000000000002044UL },
            { "Tgt_Obj_ST_Critter_Unrevivifiable", 0x0000000000004044UL },
            { "Tgt_Obj_ST_Critter_Unresurrectable", 0x0000000000008044UL },
            { "Tgt_Obj_T_Portal", 0x0000000000010004UL },
            { "Tgt_Obj_T_Container", 0x0000000000020004UL },
            { "Tgt_Obj_ST_Openable_Locked", 0x0000000000040004UL },
            { "Tgt_Obj_T_Wall", 0x0000000000080004UL },
            { "Tgt_Obj_Damaged", 0x0000000000100004UL },
            { "Tgt_Obj_Damaged_Poisoned", 0x0000000000200004UL },
            { "Tgt_Obj_Poisoned", 0x0000000000400004UL },
            { "Tgt_Obj_M_Stone", 0x0000000000800004UL },
            { "Tgt_Obj_M_Flesh", 0x0000000001000004UL },
            { "Tgt_Obj_Inven", 0x0000000002000004UL },
            { "Tgt_Obj_Weight_Below_5", 0x0000000004000004UL },
            { "Tgt_Obj_In_Wall", 0x0000000008000004UL },
            { "Tgt_Obj_No_Self", 0x0000000010000004UL },
            { "Tgt_Obj_No_T_PC", 0x0000000020000004UL },
            { "Tgt_Obj_No_ST_Critter_Animal", 0x0000000040000044UL },
            { "Tgt_Obj_No_ST_Critter_Dead", 0x0000000080000004UL },
            { "Tgt_Obj_No_ST_Critter_Undead", 0x0000000100000044UL },
            { "Tgt_Obj_No_ST_Critter_Demon", 0x0000000200000044UL },
            { "Tgt_Obj_No_ST_Critter_Mechanical", 0x0000000400000044UL },
            { "Tgt_Obj_No_ST_Critter_Good", 0x0000000800000044UL },
            { "Tgt_Obj_No_ST_Critter_Evil", 0x0000001000000044UL },
            { "Tgt_Obj_No_ST_Critter_Unrevivifiable", 0x0000002000000044UL },
            { "Tgt_Obj_No_ST_Critter_Unresurrectable", 0x0000004000000044UL },
            { "Tgt_Obj_No_ST_Openable_Locked", 0x0000008000000004UL },
            { "Tgt_Obj_No_ST_Magically_Held", 0x0000010000000004UL },
            { "Tgt_Obj_No_T_Wall", 0x0000020000000004UL },
            { "Tgt_Obj_No_Damaged", 0x0000040000000004UL },
            { "Tgt_Obj_No_M_Stone", 0x0000080000000004UL },
            { "Tgt_Obj_No_Inven", 0x0000100000000004UL },
            { "Tgt_Obj_No_Invulnerable", 0x0000200000000004UL },
            { "Tgt_Summoned", 0x0000400000000004UL },
            { "Tgt_Tile", 0x0000800000000000UL },
            { "Tgt_Tile_Self", 0x0001000000000000UL },
            { "Tgt_Tile_Pathable_To", 0x0002800000000000UL },
            { "Tgt_Tile_Empty", 0x0004800000000000UL },
            { "Tgt_Tile_Empty_Immobiles", 0x0008800000000000UL },
            { "Tgt_Tile_No_Empty", 0x0010800000000000UL },
            { "Tgt_Tile_Radius", 0x0020800000000000UL },
            { "Tgt_Tile_Radius_Wall", 0x0040800000000000UL },
            { "Tgt_Tile_Offscreen", 0x0080800000000000UL },
            { "Tgt_Tile_Indoor_Or_Outdoor_Match", 0x0100800000000000UL },
            { "Tgt_Cone", 0x0200000000000000UL },
            { "Tgt_All_Party_Critters", 0x0400000000000044UL },
            { "Tgt_Party_Critter", 0x0800000000000044UL },
            { "Tgt_Non_Party_Critters", 0x1000000000000004UL },
            { "Tgt_Parent_Obj", 0x2000000000000004UL },
            { "Tgt_Attacker_Obj", 0x4000000000000004UL },
            { "Tgt_List", 0x8000000000000000UL },
        };

        private static readonly Dictionary<string, uint> ObjectFlags = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            { "OF_DESTROYED", 0x00000001u },
            { "OF_OFF", 0x00000002u },
            { "OF_FLAT", 0x00000004u },
            { "OF_TEXT", 0x00000008u },
            { "OF_SEE_THROUGH", 0x00000010u },
            { "OF_SHOOT_THROUGH", 0x00000020u },
            { "OF_TRANSLUCENT", 0x00000040u },
            { "OF_SHRUNK", 0x00000080u },
            { "OF_DONTDRAW", 0x00000100u },
            { "OF_INVISIBLE", 0x00000200u },
            { "OF_NO_BLOCK", 0x00000400u },
            { "OF_CLICK_THROUGH", 0x00000800u },
            { "OF_INVENTORY", 0x00001000u },
            { "OF_DYNAMIC", 0x00002000u },
            { "OF_PROVIDES_COVER", 0x00004000u },
            { "OF_HAS_OVERLAYS", 0x00008000u },
            { "OF_HAS_UNDERLAYS", 0x00010000u },
            { "OF_WADING", 0x00020000u },
            { "OF_WATER_WALKING", 0x00040000u },
            { "OF_STONED", 0x00080000u },
            { "OF_DONTLIGHT", 0x00100000u },
            { "OF_TEXT_FLOATER", 0x00200000u },
            { "OF_INVULNERABLE", 0x00400000u },
            { "OF_EXTINCT", 0x00800000u },
            { "OF_TRAP_PC", 0x01000000u },
            { "OF_TRAP_SPOTTED", 0x02000000u },
            { "OF_DISALLOW_WADING", 0x04000000u },
            { "OF_MULTIPLAYER_LOCK", 0x08000000u },
            { "OF_FROZEN", 0x10000000u },
            { "OF_ANIMATED_DEAD", 0x20000000u },
            { "OF_TELEPORTED", 0x40000000u },
            { "OSF_INVISIBLE", 0x00000001u },
            { "OSF_FLOATING", 0x00000002u },
            { "OSF_BODY_OF_AIR", 0x00000004u },
            { "OSF_BODY_OF_EARTH", 0x00000008u },
            { "OSF_BODY_OF_FIRE", 0x00000010u },
            { "OSF_BODY_OF_WATER", 0x00000020u },
            { "OSF_DETECTING_MAGIC", 0x00000040u },
            { "OSF_DETECTING_ALIGNMENT", 0x00000080u },
            { "OSF_DETECTING_TRAPS", 0x00000100u },
            { "OSF_DETECTING_INVISIBLE", 0x00000200u },
            { "OSF_SHIELDED", 0x00000400u },
            { "OSF_ANTI_MAGIC_SHELL", 0x00000800u },
            { "OSF_BONDS_OF_MAGIC", 0x00001000u },
            { "OSF_FULL_REFLECTION", 0x00002000u },
            { "OSF_SUMMONED", 0x00004000u },
            { "OSF_ILLUSION", 0x00008000u },
            { "OSF_STONED", 0x00010000u },
            { "OSF_POLYMORPHED", 0x00020000u },
            { "OSF_MIRRORED", 0x00040000u },
            { "OSF_SHRUNK", 0x00080000u },
            { "OSF_PASSWALLED", 0x00100000u },
            { "OSF_WATER_WALKING", 0x00200000u },
            { "OSF_MAGNETIC_INVERSION", 0x00400000u },
            { "OSF_CHARMED", 0x00800000u },
            { "OSF_ENTANGLED", 0x01000000u },
            { "OSF_SPOKEN_WITH_DEAD", 0x02000000u },
            { "OSF_TEMPUS_FUGIT", 0x04000000u },
            { "OSF_MIND_CONTROLLED", 0x08000000u },
            { "OSF_DRUNK", 0x10000000u },
            { "OSF_ENSHROUDED", 0x20000000u },
            { "OSF_FAMILIAR", 0x40000000u },
            { "OSF_HARDENED_HANDS", 0x80000000u },
            { "OWAF_TRANS_DISALLOW", 0x00000001u },
            { "OWAF_TRANS_LEFT", 0x00000002u },
            { "OWAF_TRANS_RIGHT", 0x00000004u },
            { "OWAF_TRANS_ALL", 0x00000008u },
            { "OPF_LOCKED", 0x00000001u },
            { "OPF_JAMMED", 0x00000002u },
            { "OPF_MAGICALLY_HELD", 0x00000004u },
            { "OPF_NEVER_LOCKED", 0x00000008u },
            { "OPF_ALWAYS_LOCKED", 0x00000010u },
            { "OPF_LOCKED_DAY", 0x00000020u },
            { "OPF_LOCKED_NIGHT", 0x00000040u },
            { "OPF_BUSTED", 0x00000080u },
            { "OPF_STICKY", 0x00000100u },
            { "OCOF_LOCKED", 0x00000001u },
            { "OCOF_JAMMED", 0x00000002u },
            { "OCOF_MAGICALLY_HELD", 0x00000004u },
            { "OCOF_NEVER_LOCKED", 0x00000008u },
            { "OCOF_ALWAYS_LOCKED", 0x00000010u },
            { "OCOF_LOCKED_DAY", 0x00000020u },
            { "OCOF_LOCKED_NIGHT", 0x00000040u },
            { "OCOF_BUSTED", 0x00000080u },
            { "OCOF_STICKY", 0x00000100u },
            { "OSCF_NO_AUTO_ANIMATE", 0x00000001u },
            { "OSCF_BUSTED", 0x00000002u },
            { "OSCF_NOCTURNAL", 0x00000004u },
            { "OSCF_MARKS_TOWNMAP", 0x00000008u },
            { "OSCF_IS_FIRE", 0x00000010u },
            { "OSCF_RESPAWNABLE", 0x00000020u },
            { "OSCF_SOUND_SMALL", 0x00000040u },
            { "OSCF_SOUND_MEDIUM", 0x00000080u },
            { "OSCF_SOUND_EXTRA_LARGE", 0x00000100u },
            { "OIF_IDENTIFIED", 0x00000001u },
            { "OIF_WONT_SELL", 0x00000002u },
            { "OIF_IS_MAGICAL", 0x00000004u },
            { "OIF_TRANSFER_LIGHT", 0x00000008u },
            { "OIF_NO_DISPLAY", 0x00000010u },
            { "OIF_NO_DROP", 0x00000020u },
            { "OIF_HEXED", 0x00000040u },
            { "OIF_CAN_USE_BOX", 0x00000080u },
            { "OIF_NEEDS_TARGET", 0x00000100u },
            { "OIF_LIGHT_SMALL", 0x00000200u },
            { "OIF_LIGHT_MEDIUM", 0x00000400u },
            { "OIF_LIGHT_LARGE", 0x00000800u },
            { "OIF_LIGHT_XLARGE", 0x00001000u },
            { "OIF_PERSISTENT", 0x00002000u },
            { "OIF_MT_TRIGGERED", 0x00004000u },
            { "OIF_STOLEN", 0x00008000u },
            { "OIF_USE_IS_THROW", 0x00010000u },
            { "OIF_NO_DECAY", 0x00020000u },
            { "OIF_UBER", 0x00040000u },
            { "OIF_NO_NPC_PICKUP", 0x00080000u },
            { "OIF_NO_RANGED_USE", 0x00100000u },
            { "OIF_VALID_AI_ACTION", 0x00200000u },
            { "OIF_MP_INSERTED", 0x00400000u },
            { "OWF_LOUD", 0x00000001u },
            { "OWF_SILENT", 0x00000002u },
            { "OWF_TWO_HANDED", 0x00000004u },
            { "OWF_HAND_COUNT_FIXED", 0x00000008u },
            { "OWF_THROWABLE", 0x00000010u },
            { "OWF_TRANS_PROJECTILE", 0x00000020u },
            { "OWF_BOOMERANGS", 0x00000040u },
            { "OWF_IGNORE_RESISTANCE", 0x00000080u },
            { "OWF_DAMAGE_ARMOR", 0x00000100u },
            { "OWF_DEFAULT_THROWS", 0x00000200u },
            { "OAF_NONE", 0x00000001u },
            { "OARF_SIZE_SMALL", 0x00000001u },
            { "OARF_SIZE_MEDIUM", 0x00000002u },
            { "OARF_SIZE_LARGE", 0x00000004u },
            { "OARF_MALE_ONLY", 0x00000008u },
            { "OARF_FEMALE_ONLY", 0x00000010u },
            { "OGOF_NONE", 0x00000001u },
            { "OFF_NONE", 0x00000001u },
            { "OSRF_NONE", 0x00000001u },
            { "OKRF_PRIMARY_RING", 0x00000001u },
            { "OWRF_NONE", 0x00000001u },
            { "OGF_USES_TORCH_SHIELD_LOCATION", 0x00000001u },
            { "OGF_IS_LOCKPICK", 0x00000002u },
            { "OGF_IS_TRAP_DEVICE", 0x00000004u },
            { "OCF_IS_CONCEALED", 0x00000001u },
            { "OCF_MOVING_SILENTLY", 0x00000002u },
            { "OCF_UNDEAD", 0x00000004u },
            { "OCF_ANIMAL", 0x00000008u },
            { "OCF_FLEEING", 0x00000010u },
            { "OCF_STUNNED", 0x00000020u },
            { "OCF_PARALYZED", 0x00000040u },
            { "OCF_BLINDED", 0x00000080u },
            { "OCF_CRIPPLED_ARMS_ONE", 0x00000100u },
            { "OCF_CRIPPLED_ARMS_BOTH", 0x00000200u },
            { "OCF_CRIPPLED_LEGS_BOTH", 0x00000400u },
            { "OCF_UNUSED", 0x00000800u },
            { "OCF_SLEEPING", 0x00001000u },
            { "OCF_MUTE", 0x00002000u },
            { "OCF_SURRENDERED", 0x00004000u },
            { "OCF_MONSTER", 0x00008000u },
            { "OCF_SPELL_FLEE", 0x00010000u },
            { "OCF_ENCOUNTER", 0x00020000u },
            { "OCF_COMBAT_MODE_ACTIVE", 0x00040000u },
            { "OCF_LIGHT_SMALL", 0x00080000u },
            { "OCF_LIGHT_MEDIUM", 0x00100000u },
            { "OCF_LIGHT_LARGE", 0x00200000u },
            { "OCF_LIGHT_XLARGE", 0x00400000u },
            { "OCF_UNREVIVIFIABLE", 0x00800000u },
            { "OCF_UNRESSURECTABLE", 0x01000000u },
            { "OCF_DEMON", 0x02000000u },
            { "OCF_FATIGUE_IMMUNE", 0x04000000u },
            { "OCF_NO_FLEE", 0x08000000u },
            { "OCF_NON_LETHAL_COMBAT", 0x10000000u },
            { "OCF_MECHANICAL", 0x20000000u },
            { "OCF_ANIMAL_ENSHROUD", 0x40000000u },
            { "OCF_FATIGUE_LIMITING", 0x80000000u },
            { "OCF2_ITEM_STOLEN", 0x00000001u },
            { "OCF2_AUTO_ANIMATES", 0x00000002u },
            { "OCF2_USING_BOOMERANG", 0x00000004u },
            { "OCF2_FATIGUE_DRAINING", 0x00000008u },
            { "OCF2_SLOW_PARTY", 0x00000010u },
            { "OCF2_COMBAT_TOGGLE_FX", 0x00000020u },
            { "OCF2_NO_DECAY", 0x00000040u },
            { "OCF2_NO_PICKPOCKET", 0x00000080u },
            { "OCF2_NO_BLOOD_SPLOTCHES", 0x00000100u },
            { "OCF2_NIGH_INVULNERABLE", 0x00000200u },
            { "OCF2_ELEMENTAL", 0x00000400u },
            { "OCF2_DARK_SIGHT", 0x00000800u },
            { "OCF2_NO_SLIP", 0x00001000u },
            { "OCF2_NO_DISINTEGRATE", 0x00002000u },
            { "OCF2_REACTION_0", 0x00004000u },
            { "OCF2_REACTION_1", 0x00008000u },
            { "OCF2_REACTION_2", 0x00010000u },
            { "OCF2_REACTION_3", 0x00020000u },
            { "OCF2_REACTION_4", 0x00040000u },
            { "OCF2_REACTION_5", 0x00080000u },
            { "OCF2_REACTION_6", 0x00100000u },
            { "OCF2_TARGET_LOCK", 0x00200000u },
            { "OCF2_PERMA_POLYMORPH", 0x00400000u },
            { "OCF2_SAFE_OFF", 0x00800000u },
            { "OCF2_CHECK_REACTION_BAD", 0x01000000u },
            { "OCF2_CHECK_ALIGN_GOOD", 0x02000000u },
            { "OCF2_CHECK_ALIGN_BAD", 0x04000000u },
            { "OPCF_unused_1", 0x00000001u },
            { "OPCF_unused_2", 0x00000002u },
            { "OPCF_USE_ALT_DATA", 0x00000004u },
            { "OPCF_unused_4", 0x00000008u },
            { "OPCF_unused_5", 0x00000010u },
            { "OPCF_FOLLOWER_SKILLS_ON", 0x00000020u },
            { "ONF_FIGHTING", 0x00000001u },
            { "ONF_WAYPOINTS_DAY", 0x00000002u },
            { "ONF_WAYPOINTS_NIGHT", 0x00000004u },
            { "ONF_AI_WAIT_HERE", 0x00000008u },
            { "ONF_AI_SPREAD_OUT", 0x00000010u },
            { "ONF_JILTED", 0x00000020u },
            { "ONF_CHECK_WIELD", 0x00000040u },
            { "ONF_CHECK_WEAPON", 0x00000080u },
            { "ONF_KOS", 0x00000100u },
            { "ONF_WAYPOINTS_BED", 0x00000200u },
            { "ONF_FORCED_FOLLOWER", 0x00000400u },
            { "ONF_KOS_OVERRIDE", 0x00000800u },
            { "ONF_WANDERS", 0x00001000u },
            { "ONF_WANDERS_IN_DARK", 0x00002000u },
            { "ONF_FENCE", 0x00004000u },
            { "ONF_FAMILIAR", 0x00008000u },
            { "ONF_CHECK_LEADER", 0x00010000u },
            { "ONF_ALOOF", 0x00020000u },
            { "ONF_CAST_HIGHEST", 0x00040000u },
            { "ONF_GENERATOR", 0x00080000u },
            { "ONF_GENERATED", 0x00100000u },
            { "ONF_GENERATOR_RATE1", 0x00200000u },
            { "ONF_GENERATOR_RATE2", 0x00400000u },
            { "ONF_GENERATOR_RATE3", 0x00800000u },
            { "ONF_DEMAINTAIN_SPELLS", 0x01000000u },
            { "ONF_LOOK_FOR_WEAPON", 0x02000000u },
            { "ONF_LOOK_FOR_ARMOR", 0x04000000u },
            { "ONF_LOOK_FOR_AMMO", 0x08000000u },
            { "ONF_BACKING_OFF", 0x10000000u },
            { "ONF_NO_ATTACK", 0x20000000u },
            { "OTF_BUSTED", 0x00000001u },
        };

        private static readonly Dictionary<string, uint> ItemTriggers = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            { "None", 0x00000000u },
            { "User_Activate", 0x10000000u },
            { "Wear", 0x20000000u },
            { "Unwear", 0x40000000u },
            { "Pickup", 0x80000000u },
            { "Drop", 0x01000000u },
            { "Parent_Hit", 0x02000000u },
            { "Parent_Stunned", 0x04000000u },
            { "Parent_Going_Unconscious", 0x08000000u },
            { "Parent_Dying", 0x00100000u },
            { "Parent_Hit_By_Atk_Spell", 0x00200000u },
            { "Parent_Atks_Opponent", 0x00400000u },
            { "Parent_Atks_Location", 0x00800000u },
            { "Parent_Dmgs_Opponent", 0x00010000u },
            { "Parent_Dmgs_Opponent_W_Item", 0x00020000u },
            { "Target_Hit", 0x00040000u },
            { "Target_Going_Unconscious", 0x00080000u },
            { "Item_Used", 0x00003000u },
            { "Target_Attacker", 0x00002000u },
            { "Target_Attacker_Weapon", 0x00004000u },
            { "Target_Attacker_Armor", 0x00008000u },
            { "Target_Attacker_Weapon_Melee", 0x00000100u },
            { "Random_Chance_Rare", 0x00000200u },
            { "Random_Chance_Uncommon", 0x00000400u },
            { "Random_Chance_Common", 0x00000800u },
            { "Random_Chance_Frequent", 0x00000010u },
        };

        public static ulong Target(string value)
        {
            ulong result = 0;
            if (value != null)
                foreach (string token in value.Split('|'))
                    if (Targets.TryGetValue(token.Trim(), out ulong flag)) result |= flag;
            return result;
        }

        public static uint Object(string value) => Parse(value, ObjectFlags);
        public static uint Item(string value) => Parse(value, ItemTriggers);

        private static uint Parse(string value, Dictionary<string, uint> names)
        {
            uint result = 0;
            if (value != null)
                foreach (string token in value.Split('|'))
                    if (names.TryGetValue(token.Trim(), out uint flag)) result |= flag;
            return result;
        }
    }
}
