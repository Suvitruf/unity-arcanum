using System;
using System.Collections.Generic;
using System.Globalization;
using Arcanum.Formats.Script;

namespace Arcanum.Formats.Objects
{
    /// <summary>What an attribute of a patch sets (<see cref="ObjectPatch"/>).</summary>
    public enum PatchField
    {
        Name,
        Description,
        Alignment,
        Origin,
        NotifyNpc,
        MagicHitAdjustment,
        ObjectFlags,
        PortalFlags,
        ItemFlags,
        CritterFlags,
        NpcFlags,
        StandpointDay,
        StandpointNight,
        Complexity,
        LevelScheme,
        Faction,
    }

    /// <summary>Something a patch can be laid over: the record of an object, what a save has changed in it, or
    /// the living object. A target ignores what it does not hold.</summary>
    public interface IPatchTarget
    {
        void Set(PatchField field, long value);

        /// <summary>Raises or lowers some bits of a flags field and leaves the others.</summary>
        void ChangeFlags(PatchField field, uint mask, bool raise);

        /// <summary>A skill as the object stores it, points with the training above them (bits 6-7); null when
        /// the target has none.</summary>
        int? GetSkill(bool isTech, int skill);

        void SetSkill(bool isTech, int skill, int value);

        void SetScript(int point, int number, uint flags, uint counters);
    }

    /// <summary>
    /// <c>Rules\map.patch</c>: corrections of single objects of the module's maps, one object a line —
    /// <c>G_&lt;guid&gt;: attribute value attribute value …</c>. The original reads it whenever a map is loaded,
    /// after the objects and what the save changed in them, and so it always has the last word
    /// (<c>map_load_mobile</c> and <c>map_apply_obj_patch</c>, map.c, retail 0x410D10 and 0x411940). Shipped in
    /// <c>modules/Arcanum.PATCH0</c>.
    /// </summary>
    public sealed class ObjectPatch
    {
        private const int GuidStart = 8 * 3; // an OidKey is "02-00-…": the type and its padding take 8 bytes
        private const int ExpertLevel = 9, MasterLevel = 18; // skill_level_training_tbl, skill.c:69

        private static readonly Dictionary<string, PatchField> Numbers = new Dictionary<string, PatchField>(StringComparer.OrdinalIgnoreCase)
        {
            { "internal_name", PatchField.Name },
            { "known_name", PatchField.Description },
            { "alignment", PatchField.Alignment },
            { "origin", PatchField.Origin },
            { "notify_npc", PatchField.NotifyNpc },
            { "magic_hit_adjust", PatchField.MagicHitAdjustment },
            { "magic_tech_complexity", PatchField.Complexity },
            { "level_scheme", PatchField.LevelScheme },
            { "faction", PatchField.Faction },
        };

        private static readonly Dictionary<string, PatchField> Flags = new Dictionary<string, PatchField>(StringComparer.OrdinalIgnoreCase)
        {
            { "obj_flag", PatchField.ObjectFlags },
            { "portal_flag", PatchField.PortalFlags },
            { "item_flag", PatchField.ItemFlags },
            { "critter_flag", PatchField.CritterFlags },
            { "npc_flag", PatchField.NpcFlags },
        };

        // The names of the bits from bit 0 up (obj_flags.c:106-422).
        private static readonly Dictionary<PatchField, string[]> FlagNames = new Dictionary<PatchField, string[]>
        {
            {
                PatchField.ObjectFlags, Names("OF_", "DESTROYED OFF FLAT TEXT SEE_THROUGH SHOOT_THROUGH TRANSLUCENT SHRUNK DONTDRAW "
                    + "INVISIBLE NO_BLOCK CLICK_THROUGH INVENTORY DYNAMIC PROVIDES_COVER HAS_OVERLAYS HAS_UNDERLAYS WADING "
                    + "WATER_WALKING STONED DONTLIGHT TEXT_FLOATER INVULNERABLE EXTINCT TRAP_PC TRAP_SPOTTED DISALLOW_WADING "
                    + "MULTIPLAYER_LOCK FROZEN ANIMATED_DEAD TELEPORTED")
            },
            {
                PatchField.PortalFlags, Names("OPF_", "LOCKED JAMMED MAGICALLY_HELD NEVER_LOCKED ALWAYS_LOCKED LOCKED_DAY LOCKED_NIGHT "
                    + "BUSTED STICKY")
            },
            {
                PatchField.ItemFlags, Names("OIF_", "IDENTIFIED WONT_SELL IS_MAGICAL TRANSFER_LIGHT NO_DISPLAY NO_DROP HEXED CAN_USE_BOX "
                    + "NEEDS_TARGET LIGHT_SMALL LIGHT_MEDIUM LIGHT_LARGE LIGHT_XLARGE PERSISTENT MT_TRIGGERED STOLEN USE_IS_THROW "
                    + "NO_DECAY UBER NO_NPC_PICKUP NO_RANGED_USE VALID_AI_ACTION MP_INSERTED")
            },
            {
                PatchField.CritterFlags, Names("OCF_", "IS_CONCEALED MOVING_SILENTLY UNDEAD ANIMAL FLEEING STUNNED PARALYZED BLINDED "
                    + "CRIPPLED_ARMS_ONE CRIPPLED_ARMS_BOTH CRIPPLED_LEGS_BOTH UNUSED SLEEPING MUTE SURRENDERED MONSTER SPELL_FLEE "
                    + "ENCOUNTER COMBAT_MODE_ACTIVE LIGHT_SMALL LIGHT_MEDIUM LIGHT_LARGE LIGHT_XLARGE UNREVIVIFIABLE UNRESSURECTABLE "
                    + "DEMON FATIGUE_IMMUNE NO_FLEE NON_LETHAL_COMBAT MECHANICAL ANIMAL_ENSHROUD FATIGUE_LIMITING")
            },
            {
                PatchField.NpcFlags, Names("ONF_", "FIGHTING WAYPOINTS_DAY WAYPOINTS_NIGHT AI_WAIT_HERE AI_SPREAD_OUT JILTED CHECK_WIELD "
                    + "CHECK_WEAPON KOS WAYPOINTS_BED FORCED_FOLLOWER KOS_OVERRIDE WANDERS WANDERS_IN_DARK FENCE FAMILIAR CHECK_LEADER "
                    + "ALOOF CAST_HIGHEST GENERATOR GENERATED GENERATOR_RATE1 GENERATOR_RATE2 GENERATOR_RATE3 DEMAINTAIN_SPELLS "
                    + "LOOK_FOR_WEAPON LOOK_FOR_ARMOR LOOK_FOR_AMMO BACKING_OFF NO_ATTACK")
            },
        };

        // skill.c:173-210.
        private static readonly string[] Trainings = { "st_untrained", "st_beginner", "st_expert", "st_master" };
        private static readonly string[] BasicSkills =
        {
            "bs_bow", "bs_dodge", "bs_melee", "bs_throwing", "bs_backstab", "bs_pick_pocket", "bs_prowling", "bs_spot_trap",
            "bs_gambling", "bs_haggle", "bs_heal", "bs_persuasion",
        };
        private static readonly string[] TechSkills = { "ts_repair", "ts_firearms", "ts_pick_lock", "ts_disarm_trap" };

        private readonly Dictionary<string, List<string[]>> _lines = new Dictionary<string, List<string[]>>(StringComparer.Ordinal);

        /// <summary>How many objects have a line.</summary>
        public int Count => _lines.Count;

        /// <summary>The objects with a line, as the GUID part of their key (<see cref="ObjectInstance.OidKey"/>).</summary>
        public IEnumerable<string> Guids => _lines.Keys;

        public static ObjectPatch Read(byte[] file)
        {
            var patch = new ObjectPatch();
            foreach (string raw in System.Text.Encoding.ASCII.GetString(file).Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#') continue;
                int colon = line.IndexOf(':');
                string guid = colon > 0 ? GuidOf(line.Substring(0, colon)) : null;
                if (guid == null) continue; // "Malformed line": the engine goes on with the next one
                if (!patch._lines.TryGetValue(guid, out List<string[]> lines)) patch._lines[guid] = lines = new List<string[]>();
                lines.Add(line.Substring(colon + 1).Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            }
            return patch;
        }

        /// <summary>Whether an object (<see cref="ObjectInstance.OidKey"/>) has a line.</summary>
        public bool Has(string oidKey) => TryGetLines(oidKey, out _);

        /// <summary>Lays the lines of an object over a target. <paramref name="script"/> finds a script by its
        /// number: one that does not exist, number 0 among them, is not attached, as in the original — its five
        /// lines "changed to no dialogue script" change nothing.</summary>
        public bool Apply(string oidKey, IPatchTarget target, Func<int, ScriptFile> script)
        {
            if (!TryGetLines(oidKey, out List<string[]> lines)) return false;
            foreach (string[] words in lines) Apply(words, target, script);
            return true;
        }

        /// <summary>Lays the lines of an object over its record. What the record leaves to its prototype is
        /// taken from there before it is changed.</summary>
        public bool Apply(ObjectInstance record, ObjectProtoInfo prototype, Func<int, ScriptFile> script)
            => record?.Oid != null && Apply(ObjectInstance.OidKey(record.Oid), new RecordPatchTarget(record, prototype), script);

        private bool TryGetLines(string oidKey, out List<string[]> lines)
        {
            lines = null;
            return oidKey != null && oidKey.Length > GuidStart && oidKey.StartsWith("02-", StringComparison.Ordinal)
                && _lines.TryGetValue(oidKey.Substring(GuidStart), out lines);
        }

        private static void Apply(string[] words, IPatchTarget target, Func<int, ScriptFile> script)
        {
            int at = 0;
            string Next() => at < words.Length ? words[at++] : "";
            while (at < words.Length)
            {
                string key = Next();
                if (Numbers.TryGetValue(key, out PatchField number)) target.Set(number, Number(Next()));
                else if (Flags.TryGetValue(key, out PatchField flags)) ApplyFlag(flags, Next(), target);
                else if (Is(key, "training"))
                {
                    string tier = Next();
                    int training = Array.FindIndex(Trainings, name => Is(name, tier));
                    if (training >= 0) ApplyTraining(training, Next(), target);
                }
                else if (Is(key, "script"))
                {
                    int point = (int)Number(Next()), num = (int)Number(Next());
                    ScriptFile file = num != 0 ? script?.Invoke(num) : null;
                    if (file != null) target.SetScript(point, num, file.HeaderFlags, file.HeaderCounters);
                }
                else if (Is(key, "daystand") || Is(key, "nightstand"))
                {
                    long x = Number(Next()), y = Number(Next());
                    target.Set(Is(key, "daystand") ? PatchField.StandpointDay : PatchField.StandpointNight, x | (y << 32)); // LOCATION_MAKE
                }
                else return; // "Unknown attribute": the engine drops the rest of the line
            }
        }

        // An unknown name changes nothing.
        private static void ApplyFlag(PatchField field, string name, IPatchTarget target)
        {
            bool raise = name.Length == 0 || name[0] != '!';
            int bit = Array.FindIndex(FlagNames[field], known => Is(known, raise ? name : name.Substring(1)));
            if (bit >= 0) target.ChangeFlags(field, 1u << bit, raise);
        }

        // basic_skill_training_set and tech_skill_training_set (skill.c:683, 1168): one step up at the most, and
        // only for a skill that is good enough. The level is the one of the points alone; what effects add
        // and a low statistic takes away is not counted here. The shipped line (Donn Throgg, expert at
        // firearms) fails at the first of the two: he has no training to begin with.
        private static void ApplyTraining(int training, string skill, IPatchTarget target)
        {
            bool isTech = Array.FindIndex(TechSkills, name => Is(name, skill)) >= 0;
            int index = Array.FindIndex(isTech ? TechSkills : BasicSkills, name => Is(name, skill));
            int? stored = index >= 0 ? target.GetSkill(isTech, index) : null;
            if (stored == null) return;
            int current = (stored.Value >> 6) & 3, level = 4 * (stored.Value & 63);
            int needed = training == 3 ? MasterLevel : training == 2 ? ExpertLevel : training;
            if ((training > current && current != training - 1) || level < needed) return;
            target.SetSkill(isTech, index, (stored.Value & ~(3 << 6)) | (training << 6));
        }

        private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string[] Names(string prefix, string names) => Array.ConvertAll(names.Split(' '), name => prefix + name);

        // atoi: the leading number, 0 without one.
        private static long Number(string text)
            => long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value) ? value : 0;

        // "G_49794656_F91D_4271_8EF8_8A697F9EA583" as the bytes of the id are written in an OidKey: the first
        // three groups are numbers and stand with their low byte first.
        private static string GuidOf(string id)
        {
            string[] parts = id.Trim().Split('_');
            if (parts.Length != 6 || parts[0] != "G") return null;
            string text = Reversed(parts[1], 8) + Reversed(parts[2], 4) + Reversed(parts[3], 4) + parts[4] + parts[5];
            if (text.Length != 32) return null;
            var bytes = new byte[16];
            for (int i = 0; i < 16; i++)
                if (!byte.TryParse(text.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i])) return null;
            return BitConverter.ToString(bytes);
        }

        private static string Reversed(string hex, int length)
        {
            if (hex.Length != length) return "";
            string result = "";
            for (int i = length - 2; i >= 0; i -= 2) result += hex.Substring(i, 2);
            return result;
        }
    }
}
