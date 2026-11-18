using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>One reaction effect of a reputation (reputation.c <c>ReputationEffectInfo</c>): the
    /// adjustment applies to NPCs matching the origin AND faction filters (0 = any).</summary>
    public sealed class ReputationEffect
    {
        public int ReactionAdj;
        public int Origin;
        public int Faction;
    }

    /// <summary>One reputation from <c>rules/gamerep.mes</c> — up to 3 factions that treat the holder as
    /// one of their own, and up to 5 reaction effects.</summary>
    public sealed class ReputationInfo
    {
        public int Num;
        public readonly int[] Factions = new int[3];
        public readonly List<ReputationEffect> Effects = new List<ReputationEffect>(5);
    }

    /// <summary>
    /// Reads <c>rules/gamerep.mes</c> (keys 1000–1999; ports reputation.c <c>reputation_parse</c>
    /// 0x4C1750). Entry format, per the file's own comment: <c>"f1 f2 f3, adj origin faction, …"</c> —
    /// three member-faction numbers (0 = none), then up to five space-separated reaction-effect triples
    /// (origin/faction 0 = matches any). Values may carry a leading '+'.
    /// </summary>
    public sealed class ReputationTable
    {
        private readonly Dictionary<int, ReputationInfo> _byNum = new Dictionary<int, ReputationInfo>();

        public static ReputationTable Read(MesFile mes)
        {
            var table = new ReputationTable();
            foreach (KeyValuePair<int, string> e in mes.Entries)
            {
                if (e.Key < 1000 || e.Key > 1999) continue;
                var info = new ReputationInfo { Num = e.Key };

                string[] parts = e.Value.Split(',');
                int[] factions = Ints(parts[0]);
                for (int i = 0; i < 3 && i < factions.Length; i++) info.Factions[i] = factions[i];

                for (int p = 1; p < parts.Length && info.Effects.Count < 5; p++)
                {
                    int[] v = Ints(parts[p]);
                    if (v.Length == 0) continue; // engine warns on short effects but keeps what parsed
                    info.Effects.Add(new ReputationEffect
                    {
                        ReactionAdj = v[0],
                        Origin = v.Length > 1 ? v[1] : 0,
                        Faction = v.Length > 2 ? v[2] : 0,
                    });
                }
                table._byNum[e.Key] = info;
            }
            return table;
        }

        public ReputationInfo Get(int num) => _byNum.TryGetValue(num, out ReputationInfo info) ? info : null;

        public IReadOnlyCollection<ReputationInfo> All => _byNum.Values;

        private static int[] Ints(string s)
        {
            string[] toks = s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var values = new List<int>(toks.Length);
            foreach (string tok in toks)
                if (int.TryParse(tok, System.Globalization.NumberStyles.AllowLeadingSign, null, out int v))
                    values.Add(v);
            return values.ToArray();
        }
    }
}
