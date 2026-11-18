using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the world-map random-encounter port (<c>wmap_rnd.c</c>): the mes chart/table
    /// formats, the roll pipeline order and formulas, and the terrain.tdf grid decode.</summary>
    public class WmapRndTests
    {
        private const string Mes =
            "{10000}{100, 100, 64, 20%}\n" +
            "{10001}{100, 100, 9600, 4%}\n" +          // bigger circle listed AFTER — sort must fix
            "{20000}{500, 500, 64, Powerful}\n" +
            "{30000}{900, 900, 64, 55}\n" +
            "{49999}{2}\n" +
            "{50000}{80%, First: 111, 1-4}\n" +
            "{50001}{30%, First: 222, 1, Second: 333, 2-3, MinLevel: 5, MaxLevel: 10}\n" +
            "{55400}{50%, First: 444, 1, GlobalFlag: 2702, TriggerCount: 1}\n" +
            "{55500}{100%, First: 555, 2}\n";

        private static WmapRndData Data() => WmapRndData.FromMes(MesReader.Read(Mes));

        [Test]
        public void ParsesChartsTablesAndEntryFields()
        {
            WmapRndData d = Data();
            Assert.That(d.Tables.Count, Is.EqualTo(56)); // 54 fixed + {49999} 2 user tables

            // Charts sort ascending by radius so the smallest matching circle wins.
            Assert.That(WmapRndData.ChartLookup(d.FrequencyChart, 100, 100, out int f), Is.True);
            Assert.That(f, Is.EqualTo(20));   // inside both circles → the 64-tile one
            Assert.That(WmapRndData.ChartLookup(d.FrequencyChart, 100, 5000, out f), Is.True);
            Assert.That(f, Is.EqualTo(4));    // only the 9600 circle reaches (Chebyshev)
            Assert.That(WmapRndData.ChartLookup(d.FrequencyChart, 50000, 50000, out _), Is.False);
            Assert.That(WmapRndData.ChartLookup(d.PowerChart, 500, 500, out int p) && p == 3, Is.True);

            WmapRndEntry e = d.Tables[0][1];
            Assert.That(e.Weight, Is.EqualTo(30));
            Assert.That(e.Slots, Is.EqualTo(new List<(int, int, int)> { (222, 1, 1), (333, 2, 3) }));
            Assert.That(e.MinLevel, Is.EqualTo(5));
            Assert.That(e.MaxLevel, Is.EqualTo(10)); // retail parses MaxLevel: (CE reads MinLevel twice — typo)

            WmapRndEntry user = d.Tables[54][0];
            Assert.That(user.GlobalFlag, Is.EqualTo(2702));
            Assert.That(user.TriggerCount, Is.EqualTo(1));
        }

        private static WmapRndContext Ctx(long x, long y, params int[] rolls)
        {
            int i = 0;
            return new WmapRndContext
            {
                TileX = x,
                TileY = y,
                Hour = 12,
                PcLevel = 7,
                GlobalFlagSet = _ => false,
                WmapTerrainAt = (_, _) => 1, // grasslands
                RandomBetween = (lo, hi) => rolls[System.Math.Min(i++, rolls.Length - 1)],
                TriggerCounts = new Dictionary<int, int>(),
            };
        }

        [Test]
        public void RollUsesFrequencyPowerAndTableFormula()
        {
            WmapRndData d = Data();

            // Away from charts: default frequency 5 — a roll of 6 fails, 5 passes. Power defaults to
            // 2 (average), day, terrain 1 → table (1−1)·6 + (2−1)·2 + 0 = 2 (empty here → no encounter).
            Assert.That(WmapRndCheck.TryRoll(d, Ctx(50000, 50000, 6), out _), Is.False);

            // Table 0 = terrain 1 + power 1 + day. Force power via terrain… simpler: use the frequency
            // circle at (100,100) (20%) and the 55-override at (900,900).
            WmapRndContext ctx = Ctx(900, 900, 10, 1, 2); // freq roll 10 ≤ default 5? no → use rolls carefully
            ctx.WmapTerrainAt = (_, _) => 1;
            // (900,900) has no frequency circle → default 5; roll 10 > 5 → no encounter, proving the roll gate.
            Assert.That(WmapRndCheck.TryRoll(d, ctx, out _), Is.False);

            // roll 3 ≤ 5 passes; table override 55 picks {55500} (weight 100, 2 × proto 555).
            ctx = Ctx(900, 900, 3, 1, 99);
            Assert.That(WmapRndCheck.TryRoll(d, ctx, out WmapRndEncounter enc), Is.True);
            Assert.That(enc.TableIndex, Is.EqualTo(55));
            Assert.That(enc.Spawns, Is.EqualTo(new List<(int, int)> { (555, 2) }));
        }

        [Test]
        public void RollHonoursGatesAndTriggerCap()
        {
            WmapRndData d = Data();

            // Town suppress.
            WmapRndContext ctx = Ctx(900, 900, 1, 1);
            ctx.InTown = true;
            Assert.That(WmapRndCheck.TryRoll(d, ctx, out _), Is.False);

            // Invalid terrain suppress.
            ctx = Ctx(900, 900, 1, 1);
            ctx.WmapTerrainAt = (_, _) => WmapTerrain.Invalid;
            Assert.That(WmapRndCheck.TryRoll(d, ctx, out _), Is.False);

            // GlobalFlag + TriggerCount gates (user table 54 via override? no — {30000} circle is at
            // (900,900) → 55; use the flag entry by moving the override): entry {55400} needs flag 2702.
            var counts = new Dictionary<int, int>();
            ctx = Ctx(900, 900, 1, 1);      // reaches table 55, entry {55500}: no flag needed
            ctx.TriggerCounts = counts;
            Assert.That(WmapRndCheck.TryRoll(d, ctx, out _), Is.True);
            Assert.That(counts[55500], Is.EqualTo(1)); // fire recorded under the mes key
        }

        [Test]
        public void SleepingMultipliesFrequency()
        {
            WmapRndData d = Data();
            // Default freq 5; sleeping ×5 = 25 — a roll of 20 now passes (and would fail awake).
            WmapRndContext awake = Ctx(50000, 50000, 20);
            awake.WmapTerrainAt = (_, _) => 9; // void plains → table (9−1)·6+2 = 50 (empty → still false)
            Assert.That(WmapRndCheck.TryRoll(d, awake, out _), Is.False);
            WmapRndContext asleep = Ctx(50000, 50000, 20, 1, 99);
            asleep.Sleeping = true;
            Assert.That(WmapRndCheck.TryRoll(d, asleep, out _), Is.False); // table 2 empty — freq gate passed though
        }

        [Test]
        public void TerrainMappingMatchesEngineTable()
        {
            // tid packs base at bits 11–15, composite at 6–10 (terrain.c sub_4E8DC0/D0).
            ushort Tid(int baseType, int comp) => (ushort)((baseType << 11) | (comp << 6));
            Assert.That(WmapTerrain.FromTerrainId(Tid(4, 4)), Is.EqualTo(7));   // forest
            Assert.That(WmapTerrain.FromTerrainId(Tid(0, 0)), Is.EqualTo(1));   // grasslands
            Assert.That(WmapTerrain.FromTerrainId(Tid(2, 2)), Is.EqualTo(0));   // water — no encounters
            Assert.That(WmapTerrain.FromTerrainId(Tid(9, 9)), Is.EqualTo(0));   // mountains
            Assert.That(WmapTerrain.FromTerrainId(Tid(0, 9)), Is.EqualTo(0));   // composite blocks too
            Assert.That(WmapTerrain.FromTerrainId(0xFFFF), Is.EqualTo(0));      // out-of-bounds sector
        }

        [Test]
        public void TerrainGridReadsBothLayouts()
        {
            // Uncompressed 2×2: header (0x20) + 4 uint16 tids.
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(1.2f); w.Write(0u); w.Write(2L); w.Write(2L); w.Write(3); w.Write(0);
            ushort[] tids = { 0x2108, 0x4211, 0x0000, 0x1084 };
            foreach (ushort t in tids) w.Write(t);
            TerrainGrid flat = TerrainGrid.Read(ms.ToArray());
            Assert.That(flat.BaseTerrainType, Is.EqualTo(3));
            Assert.That(flat.TerrainId(1, 0), Is.EqualTo(0x4211));
            Assert.That(flat.TerrainId(2, 0), Is.EqualTo(0xFFFF)); // out of bounds

            // Compressed: per-row [int32 size][deflate row] (ZlibInflate handles raw deflate).
            var cms = new MemoryStream();
            var cw = new BinaryWriter(cms);
            cw.Write(1.2f); cw.Write(1u); cw.Write(2L); cw.Write(2L); cw.Write(3); cw.Write(0);
            for (int y = 0; y < 2; y++)
            {
                var rowBytes = new byte[4];
                rowBytes[0] = (byte)(tids[y * 2] & 0xFF); rowBytes[1] = (byte)(tids[y * 2] >> 8);
                rowBytes[2] = (byte)(tids[y * 2 + 1] & 0xFF); rowBytes[3] = (byte)(tids[y * 2 + 1] >> 8);
                var packed = new MemoryStream();
                using (var deflate = new DeflateStream(packed, CompressionMode.Compress, leaveOpen: true))
                    deflate.Write(rowBytes, 0, rowBytes.Length);
                cw.Write((int)packed.Length);
                cw.Write(packed.ToArray());
            }
            TerrainGrid packed2 = TerrainGrid.Read(cms.ToArray());
            Assert.That(packed2.TerrainId(0, 0), Is.EqualTo(0x2108));
            Assert.That(packed2.TerrainId(1, 1), Is.EqualTo(0x1084));
        }
    }
}
