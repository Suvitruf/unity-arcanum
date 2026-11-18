using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// Who is talking — the attributes the engine reads off the PC and the NPC to pick a generated-dialog
    /// table and a key range in it.
    /// </summary>
    public readonly struct DialogSpeakers
    {
        public readonly bool PcMale;
        public readonly bool NpcMale;
        /// <summary>Engine <c>critter_is_dumb</c> on the PC — selects the low-intelligence PC tables.</summary>
        public readonly bool PcDumb;
        public readonly bool NpcDumb;
        /// <summary>The NPC's social class (<c>OBJ_F_NPC_SOCIAL_CLASS</c>) — a 50-key block per class.</summary>
        public readonly int NpcSocialClass;
        public readonly int PcRace;
        public readonly int NpcRace;

        public DialogSpeakers(bool pcMale, bool npcMale, bool pcDumb = false, bool npcDumb = false,
            int npcSocialClass = 0, int pcRace = 0, int npcRace = 0)
        {
            PcMale = pcMale;
            NpcMale = npcMale;
            PcDumb = pcDumb;
            NpcDumb = npcDumb;
            NpcSocialClass = npcSocialClass;
            PcRace = pcRace;
            NpcRace = npcRace;
        }
    }

    /// <summary>
    /// The engine's 32 generated-dialog tables (<c>mes/gd_*.mes</c>) and the rules that pick a line from them
    /// — ports the <c>dialog_copy_*_msg</c> family in dialog.c (0x4182D0–0x418780, 0x41A440). Generated
    /// lines are the canned sentences behind dialog tokens and sub-dialogs: the PC's "yes" / "goodbye" /
    /// "thank you", the NPC's greeting, "it will cost you %d coins", directions, story remarks…
    /// <list type="bullet">
    /// <item><b>PC generic</b> — <c>gd_pc2m/f</c> by the NPC's gender, <c>gd_dumb_pc2m/f</c> for a dumb PC;
    /// a random line from a key range.</item>
    /// <item><b>PC class-specific</b> — <c>gd_cls_pc2m/f</c> (<c>gd_cls_dumb_pc2m/f</c>); block
    /// <c>num + 50 × the NPC's social class</c>, 50 keys wide.</item>
    /// <item><b>NPC class-specific</b> — <c>gd_cls_{m2m,m2f,f2m,f2f}</c> by NPC gender → PC gender; same
    /// 50-key class blocks. A dumb NPC uses <c>gd_cls_dumb_*</c> with no class offset.</item>
    /// <item><b>NPC race-specific</b> — <c>gd_rce_*</c>; block <c>num + 50 × (PC race + 1)</c> when the
    /// races differ, <c>num</c> when they match. A dumb NPC uses <c>gd_rce_dumb_*</c> with no offset.</item>
    /// <item><b>NPC generic</b> — <c>gd_npc_*</c>; a random line from a key range.</item>
    /// <item><b>NPC story</b> — <c>gd_sto_*</c>; the single key <c>NPC race + 100 × story state</c>.</item>
    /// </list>
    /// Every NPC line can be replaced by the NPC's own <c>SAP_DIALOG_OVERRIDE</c> dialog; the override line
    /// numbers are exposed here, the lookup itself belongs to the host.
    /// </summary>
    public sealed class GeneratedDialog
    {
        /// <summary>The 32 table names in engine order (<c>dialog_gd_mes_file_names</c>, 0x5A063C), without
        /// the <c>mes/</c> folder or the <c>.mes</c> extension.</summary>
        public static readonly IReadOnlyList<string> TableNames = new[]
        {
            "gd_pc2m", "gd_pc2f",
            "gd_cls_m2m", "gd_cls_m2f", "gd_cls_f2f", "gd_cls_f2m",
            "gd_cls_pc2m", "gd_cls_pc2f",
            "gd_rce_m2m", "gd_rce_m2f", "gd_rce_f2f", "gd_rce_f2m",
            "gd_npc_m2m", "gd_npc_m2f", "gd_npc_f2f", "gd_npc_f2m",
            "gd_dumb_pc2m", "gd_dumb_pc2f",
            "gd_cls_dumb_pc2m", "gd_cls_dumb_pc2f",
            "gd_cls_dumb_m2m", "gd_cls_dumb_m2f", "gd_cls_dumb_f2f", "gd_cls_dumb_f2m",
            "gd_rce_dumb_m2m", "gd_rce_dumb_m2f", "gd_rce_dumb_f2f", "gd_rce_dumb_f2m",
            "gd_sto_m2m", "gd_sto_m2f", "gd_sto_f2f", "gd_sto_f2m",
        };

        private const int ClassBlock = 50;

        private readonly Func<string, MesFile> _load;
        private readonly Dictionary<string, MesFile> _tables = new Dictionary<string, MesFile>();
        private readonly Random _rng;

        /// <param name="load">Loads one table by name (e.g. <c>"gd_cls_m2f"</c>); null when it is missing.
        /// Called at most once per table, on first use (the engine loads them lazily too).</param>
        public GeneratedDialog(Func<string, MesFile> load, Random rng = null)
        {
            _load = load ?? throw new ArgumentNullException(nameof(load));
            _rng = rng ?? new Random();
        }

        /// <summary>The virtual path of a table: <c>mes/&lt;name&gt;.mes</c>.</summary>
        public static string TablePath(string name) => "mes/" + name + ".mes";

        /// <summary>Override-dialog line replacing an NPC class-specific line (dialog.c:3115).</summary>
        public static int ClassOverrideLine(int num) => num / 1000 + 9999;

        /// <summary>Override-dialog line replacing an NPC race-specific line (dialog.c:3161).</summary>
        public static int RaceOverrideLine(int num) => num / 1000 + 10999;

        /// <summary>Override-dialog line replacing an NPC generic line (dialog.c:3209).</summary>
        public static int GenericOverrideLine(int start) => start / 100 + 11999;

        /// <summary>Override-dialog line replacing the NPC story line (dialog.c:4161).</summary>
        public static int StoryOverrideLine(int storyState) => storyState + 10000;

        /// <summary>A random PC line from a key range (<c>dialog_copy_pc_generic_msg</c>).</summary>
        public string PcGeneric(in DialogSpeakers s, int start, int end)
            => Pick(s.PcDumb ? (s.NpcMale ? "gd_dumb_pc2m" : "gd_dumb_pc2f") : (s.NpcMale ? "gd_pc2m" : "gd_pc2f"),
                start, end);

        /// <summary>A random PC line from the NPC's social-class block (<c>dialog_copy_pc_class_specific_msg</c>)
        /// — e.g. 1000 "Thank you, sir", 2000 the rumor request, 3000 the insult.</summary>
        public string PcClassSpecific(in DialogSpeakers s, int num)
        {
            string table = s.PcDumb
                ? (s.NpcMale ? "gd_cls_dumb_pc2m" : "gd_cls_dumb_pc2f")
                : (s.NpcMale ? "gd_cls_pc2m" : "gd_cls_pc2f");
            num += ClassBlock * s.NpcSocialClass;
            return Pick(table, num, num + ClassBlock - 1);
        }

        /// <summary>The PC's "what's the news?" line for the current story state
        /// (<c>dialog_copy_pc_story_msg</c>): PC generic key <c>1700 + story state</c>.</summary>
        public string PcStory(in DialogSpeakers s, int storyState)
            => PcGeneric(s, storyState + 1700, storyState + 1700);

        /// <summary>A random NPC line from its social-class block (<c>dialog_copy_npc_class_specific_msg</c>).</summary>
        public string NpcClassSpecific(in DialogSpeakers s, int num)
        {
            string table;
            if (s.NpcDumb)
            {
                table = "gd_cls_dumb_" + Direction(s);
            }
            else
            {
                table = "gd_cls_" + Direction(s);
                num += ClassBlock * s.NpcSocialClass;
            }

            return Pick(table, num, num + ClassBlock - 1);
        }

        /// <summary>A random NPC line addressed to the PC's race (<c>dialog_copy_npc_race_specific_msg</c>).</summary>
        public string NpcRaceSpecific(in DialogSpeakers s, int num)
        {
            string table;
            if (s.NpcDumb)
            {
                table = "gd_rce_dumb_" + Direction(s);
            }
            else
            {
                table = "gd_rce_" + Direction(s);
                if (s.PcRace != s.NpcRace) num += ClassBlock * (s.PcRace + 1);
            }

            return Pick(table, num, num + ClassBlock - 1);
        }

        /// <summary>A random NPC line from a key range (<c>dialog_copy_npc_generic_msg</c>).</summary>
        public string NpcGeneric(in DialogSpeakers s, int start, int end)
            => Pick("gd_npc_" + Direction(s), start, end);

        /// <summary>The NPC's remark on the current story state (<c>dialog_copy_npc_story_msg</c>): key
        /// <c>NPC race + 100 × story state</c> of <c>gd_sto_*</c>. Table choice follows retail
        /// (0x41A440 — male NPC to male PC reads <c>gd_sto_m2m</c>); arcanum-ce has the two male tables
        /// swapped.</summary>
        public string NpcStory(in DialogSpeakers s, int storyState)
        {
            MesFile mes = Table("gd_sto_" + Direction(s));
            string text = mes?.Get(s.NpcRace + 100 * storyState);
            return text ?? "";
        }

        // "<npc gender>2<pc gender>": who speaks to whom.
        private static string Direction(in DialogSpeakers s)
            => s.NpcMale ? (s.PcMale ? "m2m" : "m2f") : (s.PcMale ? "f2m" : "f2f");

        // The engine takes key start + random(0, count − 1), which assumes the keys in the range are
        // contiguous from its start; picking among the keys that exist is identical on such data and cannot
        // land on a hole. An empty range yields "".
        private string Pick(string tableName, int start, int end)
        {
            MesFile mes = Table(tableName);
            if (mes == null) return "";
            int count = mes.CountInRange(start, end);
            if (count <= 0) return "";

            int skip = _rng.Next(count);
            for (int key = start; key <= end; key++)
            {
                if (!mes.TryGet(key, out string value)) continue;
                if (skip-- == 0) return value;
            }

            return "";
        }

        private MesFile Table(string name)
        {
            if (!_tables.TryGetValue(name, out MesFile mes))
            {
                mes = _load(name);
                _tables[name] = mes;
            }

            return mes;
        }
    }
}
