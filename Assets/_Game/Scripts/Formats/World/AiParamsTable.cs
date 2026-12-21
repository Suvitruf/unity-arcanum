using System;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// One row of <c>rules/ai_params.mes</c> — an NPC's AI tuning block, selected by its
    /// <c>OBJ_F_NPC_AI_DATA</c> field (engine <c>ai_copy_params</c>, ai.c 0x4AAA60).
    /// Each row contains seventeen whitespace-separated integers in native field order.
    /// </summary>
    public sealed class AiParams
    {
        public const int Count = 17;

        public AiParams(int[] values) => Values = values;

        public int[] Values { get; }

        /// <summary>Flee at or below this percentage of the actor's maximum HP.</summary>
        public int FleeHpPercent => Values[0];
        public int FleePartySizeDifference => Values[1];
        public int FleePartyLevelDifference => Values[2];
        public int NeverFleeBelowTargetHpPercent => Values[3];

        /// <summary>An NPC attacks a PC whose reaction toward them is BELOW this (field 10 — the KOS
        /// reaction threshold; hostile stock rows use 0 = never by reaction, wary ones 20–50).</summary>
        public int KosReactionBelow => Values[10];

        /// <summary>A non-follower NPC attacks when alignments differ by at least this much (field 11;
        /// alignment spans −1000…1000, so stock rows use large values like 2001 = never).</summary>
        public int KosAlignmentDiff => Values[11];

        /// <summary>Column 13 — threshold for a DEFENSIVE cast: defensive is tried when this is BELOW the
        /// d100 (higher value ⇒ more offensive; ai.c sub_4ABC70:2195).</summary>
        public int DefensiveSpellChance => Values.Length > 13 ? Values[13] : 0;

        /// <summary>Column 14 — % chance a combat tick forces a healing cast (ai.c ai_heal:458).</summary>
        public int HealSpellChance => Values.Length > 14 ? Values[14] : 0;

        /// <summary>Column 15 — preferred minimum combat distance; &gt;1 marks a ranged/caster temperament
        /// (drives the 50%-vs-25% cast chance and backing off, ai.c:2235/2488).</summary>
        public int MinCombatDistance => Values.Length > 15 ? Values[15] : 1;
        public bool CanOpenPortals => Values.Length > 16 && Values[16] != 0;
    }

    /// <summary>Reads <c>rules/ai_params.mes</c>: entry key = the AI packet number, value = 17 ints.
    /// Missing keys return a shared all-zero row.</summary>
    public sealed class AiParamsTable
    {
        private readonly AiParams[] _rows;

        /// <summary>An all-zero row — what a missing packet (or an unloaded table) resolves to.</summary>
        public static AiParams DefaultRow { get; } = new AiParams(new int[AiParams.Count]);

        private AiParamsTable(AiParams[] rows) => _rows = rows;

        public static AiParamsTable Read(MesFile mes)
        {
            int max = 0;
            foreach (var e in mes.Entries)
                if (e.Key > max) max = e.Key;

            var rows = new AiParams[max + 1];
            foreach (var e in mes.Entries)
            {
                string[] toks = e.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                var values = new int[AiParams.Count];
                for (int i = 0; i < values.Length && i < toks.Length; i++)
                    int.TryParse(toks[i], out values[i]);
                rows[e.Key] = new AiParams(values);
            }
            return new AiParamsTable(rows);
        }

        /// <summary>The row for an NPC's <c>OBJ_F_NPC_AI_DATA</c> packet (safe on any index).</summary>
        public AiParams For(int packet)
            => packet >= 0 && packet < _rows.Length && _rows[packet] != null ? _rows[packet] : DefaultRow;
    }
}
