using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// World-map random encounters — parses <c>rules/wmap_rnd.mes</c> and ports the engine's roll
    /// (<c>wmap_rnd.c</c>). Three spatial charts (frequency %, power tier, table override) are runs of
    /// consecutive keys at 10000/20000/30000, each entry <c>{x, y, radiusTiles, value}</c>, sorted by
    /// radius so a lookup returns the smallest circle containing the point (Chebyshev tile distance);
    /// circles of equal radius stand in the order of the engine's own sort (<see cref="Vc6Sort"/>).
    /// Encounter tables sit at <c>50000 + 100·t</c>; the 54 fixed tables are 9 terrain types × 3 power
    /// tiers × 2 times-of-day, plus <c>{49999}</c> extra chart-override-only tables. A malformed file
    /// disables encounters (the engine's behaviour) — <see cref="FromMes"/> throws
    /// <see cref="DatFormatException"/>, callers treat that as "no encounters".
    /// </summary>
    public sealed class WmapRndData
    {
        public const int FixedTableCount = 54; // 9 terrains × 3 powers × night/day

        public readonly IReadOnlyList<WmapRndChartEntry> FrequencyChart; // 10000+: percent
        public readonly IReadOnlyList<WmapRndChartEntry> PowerChart;     // 20000+: 0 none…3 powerful
        public readonly IReadOnlyList<WmapRndChartEntry> TableChart;     // 30000+: absolute table index
        public readonly IReadOnlyList<IReadOnlyList<WmapRndEntry>> Tables;

        private WmapRndData(List<WmapRndChartEntry> freq, List<WmapRndChartEntry> power,
            List<WmapRndChartEntry> table, List<IReadOnlyList<WmapRndEntry>> tables)
        {
            FrequencyChart = freq;
            PowerChart = power;
            TableChart = table;
            Tables = tables;
        }

        public static WmapRndData FromMes(MesFile mes)
        {
            List<WmapRndChartEntry> freq = ParseChart(mes, 10000, ParsePercent);
            List<WmapRndChartEntry> power = ParseChart(mes, 20000, ParsePowerName);
            List<WmapRndChartEntry> table = ParseChart(mes, 30000, MesFile.Atoi);

            int extra = mes.Get(49999) is string s ? MesFile.Atoi(s) : 0;
            var tables = new List<IReadOnlyList<WmapRndEntry>>();
            for (int t = 0; t < FixedTableCount + extra; t++)
            {
                var entries = new List<WmapRndEntry>();
                for (int k = 50000 + 100 * t; k < 50000 + 100 * t + 100; k++) // a table holds 100 entries
                {
                    string raw = mes.Get(k);
                    if (raw == null) break; // run-scan: the first gap ends the table
                    entries.Add(WmapRndEntry.Parse(k, raw));
                }
                tables.Add(entries);
            }

            return new WmapRndData(freq, power, table, tables);
        }

        /// <summary>Smallest chart circle containing the tile (charts are radius-sorted;
        /// <c>wmap_rnd_encounter_chart_lookup</c>): Chebyshev <c>dist ≤ radius</c>.</summary>
        public static bool ChartLookup(IReadOnlyList<WmapRndChartEntry> chart, long x, long y, out int value)
        {
            for (int i = 0; i < chart.Count; i++)
            {
                WmapRndChartEntry e = chart[i];
                long dist = Math.Max(Math.Abs(e.X - x), Math.Abs(e.Y - y));
                if (dist <= e.RadiusTiles) { value = e.Value; return true; }
            }
            value = 0;
            return false;
        }

        private static List<WmapRndChartEntry> ParseChart(MesFile mes, int baseKey, Func<string, int> parseValue)
        {
            var entries = new List<WmapRndChartEntry>();
            for (int k = baseKey; k < baseKey + 10000; k++)
            {
                string raw = mes.Get(k);
                if (raw == null) break;
                string[] f = raw.Split(',');
                if (f.Length < 4) throw new DatFormatException($"wmap_rnd.mes {{{k}}}: chart entry needs 4 fields.");
                entries.Add(new WmapRndChartEntry(MesFile.Atoi(f[0]), MesFile.Atoi(f[1]), MesFile.Atoi(f[2]), parseValue(f[3])));
            }
            // wmap_rnd_mod_load: a chart with no entries leaves the whole system switched off.
            if (entries.Count == 0) throw new DatFormatException($"wmap_rnd.mes: the chart at {{{baseKey}}} is empty.");
            // Smallest circle first. Circles of EQUAL radius keep the order the game's own C runtime sort
            // leaves them in (wmap_rnd_encounter_chart_sort, retail 0x558D00 → qsort 0x58A548): the
            // lookup takes the first circle that holds the point, so where two of them overlap that
            // order decides the value.
            WmapRndChartEntry[] sorted = entries.ToArray();
            Vc6Sort.Sort(sorted, (a, b) => a.RadiusTiles.CompareTo(b.RadiusTiles));
            return new List<WmapRndChartEntry>(sorted);
        }

        private static int ParsePercent(string s) => MesFile.Atoi(s);

        private static readonly string[] PowerNames = { "none", "easy", "average", "powerful" };

        private static int ParsePowerName(string s)
        {
            string name = s.Trim();
            for (int i = 0; i < PowerNames.Length; i++)
                if (string.Equals(name, PowerNames[i], StringComparison.OrdinalIgnoreCase))
                    return i;
            throw new DatFormatException($"wmap_rnd.mes: unknown power name '{name}'.");
        }
    }

    /// <summary>One chart circle: center world tile, radius in tiles, payload value.</summary>
    public readonly struct WmapRndChartEntry
    {
        public readonly long X, Y;
        public readonly int RadiusTiles;
        public readonly int Value;

        public WmapRndChartEntry(long x, long y, int radiusTiles, int value)
        {
            X = x; Y = y; RadiusTiles = radiusTiles; Value = value;
        }
    }

    /// <summary>
    /// One encounter-table entry:
    /// <c>{weight%, First: proto, min[-max], … Fifth:, MinLevel: v, MaxLevel: v, GlobalFlag: v, TriggerCount: v}</c>.
    /// Retail parses <b>MaxLevel:</b> (the arcanum-ce copy reads MinLevel twice — a decomp typo).
    /// <para>The engine reads an entry strictly left to right and stops the list of creatures at the
    /// first word that is not the next slot's name. Four shipped entries misspell <c>Third:</c> as
    /// <c>Thrid:</c> (50606, 50607, 50805, 50806), so retail gives them two creatures and never reads
    /// the level and flag limits written after the misspelt word. This reader finds the keywords
    /// wherever they stand: the same two creatures, WITH the limits their authors wrote — a fix of an
    /// original data bug, recorded in documentation_unity/gameplay-options.md.</para>
    /// </summary>
    public sealed class WmapRndEntry
    {
        private static readonly string[] SlotNames = { "first:", "second:", "third:", "fourth:", "fifth:" };

        public int MessageNum;   // the mes key — the save-file matching key for trigger counts
        public int Weight;       // relative pick weight (need not sum to 100)
        public int MinLevel;     // PC level gate (default 0)
        public int MaxLevel = 32000;
        public int GlobalFlag = -1;   // script global flag that must be SET (−1 = none)
        public int TriggerCount = -1; // lifetime fire cap (−1 = unlimited)
        public readonly List<(int Proto, int Min, int Max)> Slots = new List<(int, int, int)>();

        public static WmapRndEntry Parse(int messageNum, string raw)
        {
            string[] tokens = raw.Split(',');
            var e = new WmapRndEntry { MessageNum = messageNum, Weight = MesFile.Atoi(tokens[0]) };

            for (int i = 1; i < tokens.Length; i++)
            {
                string tok = tokens[i].Trim();
                int colon = tok.IndexOf(':');
                if (colon < 0) continue;
                string key = tok.Substring(0, colon + 1).ToLowerInvariant();
                string val = tok.Substring(colon + 1);

                if (Array.IndexOf(SlotNames, key) >= 0)
                {
                    // The count range is the NEXT comma field: "First: 28427, 1-4".
                    int proto = MesFile.Atoi(val);
                    (int min, int max) = i + 1 < tokens.Length ? ParseRange(tokens[++i]) : (1, 1);
                    e.Slots.Add((proto, min, max));
                }
                else if (key == "minlevel:") e.MinLevel = MesFile.Atoi(val);
                else if (key == "maxlevel:") e.MaxLevel = MesFile.Atoi(val);
                else if (key == "globalflag:") e.GlobalFlag = MesFile.Atoi(val);
                else if (key == "triggercount:") e.TriggerCount = MesFile.Atoi(val);
            }

            if (e.Slots.Count == 0)
                throw new DatFormatException($"wmap_rnd.mes {{{messageNum}}}: entry has no critter slots.");
            if (e.MinLevel < 0 || e.MinLevel > 32000 || e.MaxLevel < 0 || e.MaxLevel > 32000)
                throw new DatFormatException($"wmap_rnd.mes {{{messageNum}}}: level gate out of range.");
            if (e.GlobalFlag > 3200)
                throw new DatFormatException($"wmap_rnd.mes {{{messageNum}}}: global flag {e.GlobalFlag} out of range.");
            return e;
        }

        // tig_str_parse_range: "1" → (1,1); "1-4" → (1,4).
        private static (int, int) ParseRange(string s)
        {
            int dash = s.IndexOf('-');
            if (dash < 0) { int v = MesFile.Atoi(s); return (v, v); }
            return (MesFile.Atoi(s.Substring(0, dash)), MesFile.Atoi(s.Substring(dash + 1)));
        }
    }

    /// <summary>External state/services the roll needs — the host supplies these.</summary>
    public struct WmapRndContext
    {
        public long TileX, TileY;      // where the check happens (interpolated travel position)
        public bool Sleeping;          // resting multiplies the frequency ×5
        public int Hour;               // game hour 0–23 (night = before 6 / from 18 picks the night table)
        public int PcLevel;
        public bool InTown;            // engine: townmap_get(sector) != NONE suppresses encounters
        public Func<int, bool> GlobalFlagSet;
        public Func<long, long, int> WmapTerrainAt; // 1–9 per WmapTerrain.FromTile, 0 = no encounters
        public Func<int, int, int> RandomBetween;   // inclusive, the engine's random_between
        public IDictionary<int, int> TriggerCounts; // messageNum → lifetime fires (persisted in the save)
    }

    /// <summary>What spawns: the chosen entry's per-slot rolled counts.</summary>
    public sealed class WmapRndEncounter
    {
        public int TableIndex;
        public int MessageNum;
        public readonly List<(int Proto, int Count)> Spawns = new List<(int, int)>();
    }

    /// <summary>The encounter roll — a straight port of <c>wmap_rnd_check</c> +
    /// <c>wmap_rnd_encounter_check</c> (wmap_rnd.c 0x558B60), in the engine's exact order.</summary>
    public static class WmapRndCheck
    {
        public const int DefaultFrequency = 5;
        public const int DefaultPower = 2; // average

        public static bool TryRoll(WmapRndData data, in WmapRndContext ctx, out WmapRndEncounter result)
        {
            result = null;
            if (data == null) return false;

            int frequency = WmapRndData.ChartLookup(data.FrequencyChart, ctx.TileX, ctx.TileY, out int f)
                ? f : DefaultFrequency;
            if (ctx.Sleeping) frequency *= 5;
            if (ctx.RandomBetween(1, 100) > frequency) return false;

            int power = WmapRndData.ChartLookup(data.PowerChart, ctx.TileX, ctx.TileY, out int p)
                ? p : DefaultPower;
            if (power == 0) return false;

            bool night = ctx.Hour < 6 || ctx.Hour >= 18;
            if (ctx.InTown) return false;

            int terrain = ctx.WmapTerrainAt(ctx.TileX, ctx.TileY);
            if (terrain == 0) return false;

            // index = night + 2·power + 6·terrain − 8  ⇔  (terrain−1)·6 + (power−1)·2 + night.
            int tableIdx = WmapRndData.ChartLookup(data.TableChart, ctx.TileX, ctx.TileY, out int forced)
                ? forced : (night ? 1 : 0) + 2 * power + 6 * terrain - 8;
            if (tableIdx < 0 || tableIdx >= data.Tables.Count) return false;
            IReadOnlyList<WmapRndEntry> table = data.Tables[tableIdx];

            int total = 0;
            for (int i = 0; i < table.Count; i++)
                if (Eligible(table[i], ctx))
                    total += table[i].Weight;
            if (total <= 0) return false;

            // Weighted pick: strict `<`, skipping ineligible entries; exhausting falls back to the
            // LAST eligible entry (wmap_rnd.c:1136-1162).
            int roll = ctx.RandomBetween(1, total);
            WmapRndEntry chosen = null;
            for (int i = 0; i < table.Count; i++)
            {
                WmapRndEntry e = table[i];
                if (!Eligible(e, ctx)) continue;
                chosen = e;
                if (roll < e.Weight) break;
                roll -= e.Weight;
            }
            if (chosen == null) return false;

            ctx.TriggerCounts.TryGetValue(chosen.MessageNum, out int fired);
            ctx.TriggerCounts[chosen.MessageNum] = fired + 1; // counted even if the spawn then fails

            var encounter = new WmapRndEncounter { TableIndex = tableIdx, MessageNum = chosen.MessageNum };
            int totalMonsters = 0;
            foreach ((int proto, int min, int max) in chosen.Slots)
            {
                int count = min == max ? min : ctx.RandomBetween(min, max);
                totalMonsters += count;
                if (count > 0) encounter.Spawns.Add((proto, count));
            }
            if (totalMonsters == 0) return false;

            result = encounter;
            return true;
        }

        private static bool Eligible(WmapRndEntry e, in WmapRndContext ctx)
        {
            if (ctx.PcLevel < e.MinLevel || ctx.PcLevel > e.MaxLevel) return false;
            if (e.GlobalFlag != -1 && !ctx.GlobalFlagSet(e.GlobalFlag)) return false;
            if (e.TriggerCount != -1)
            {
                ctx.TriggerCounts.TryGetValue(e.MessageNum, out int fired);
                if (fired >= e.TriggerCount) return false;
            }
            return true;
        }
    }

    /// <summary>The terrain-type → encounter-terrain map (<c>wmap_rnd_terrain_type_tbl</c>) + the
    /// "terrain clear" rule (<c>wmap_rnd_terrain_clear</c>): both the base and composite types of the
    /// sector's terrain id must map to a valid encounter terrain; the BASE type picks the table.</summary>
    public static class WmapTerrain
    {
        public const int Invalid = 0;

        // TERRAIN_TYPE 0..18 → WmapTerrainType (0 = INVALID): grasslands, swamps, water, plains,
        // forest, desert isle, void plains, broadleaf, desert, mountains, elven forest, deforested,
        // snow plains, jungle, void mtns, scorched, desert mtns, snowy mtns, tropical mtns.
        private static readonly int[] Map = { 1, 3, 0, 2, 7, 6, 9, 2, 6, 0, 4, 2, 8, 5, 0, 0, 0, 0, 0 };

        /// <summary>Encounter terrain (1–9) for a sector's terrain id, or <see cref="Invalid"/>.</summary>
        public static int FromTerrainId(ushort tid)
        {
            int baseType = TerrainGrid.BaseType(tid);
            int compType = TerrainGrid.CompositeType(tid);
            if (baseType >= Map.Length || compType >= Map.Length) return Invalid;
            if (Map[baseType] == Invalid || Map[compType] == Invalid) return Invalid;
            return Map[baseType];
        }
    }
}
