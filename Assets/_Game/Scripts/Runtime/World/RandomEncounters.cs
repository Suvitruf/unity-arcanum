using System;
using System.Collections.Generic;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// World-map random-encounter state — the runtime half of the <c>wmap_rnd.c</c> port (the data and
    /// the roll itself live in <see cref="WmapRndData"/>/<see cref="WmapRndCheck"/>). Holds the repeating
    /// game-time deadline (the engine's <c>TIMEEVENT_TYPE_RANDOM_ENCOUNTER</c>, re-armed 300–700 game
    /// minutes out), the per-entry lifetime trigger counts (the only state <c>wmap_rnd_save</c> keeps),
    /// and the spawn-shape math (retail 0x5594E0).
    /// </summary>
    public sealed class RandomEncounters
    {
        public WmapRndData Data;      // null = disabled (missing or malformed rules/wmap_rnd.mes)
        public TerrainGrid Terrain;   // the overland's terrain.tdf (null = no encounter terrain anywhere)
        public long NextFireMs = -1;  // absolute GameCalendar.TotalMs deadline; −1 = unscheduled
        public readonly Dictionary<int, int> TriggerCounts = new Dictionary<int, int>();

        /// <summary>Re-arm 300–700 game minutes out (<c>wmap_rnd_schedule</c>: 60000 ms × 300–700).</summary>
        public void Schedule(long nowMs, Func<int, int, int> randomBetween)
            => NextFireMs = nowMs + 60000L * randomBetween(300, 700);

        public bool Due(long nowMs) => Data != null && NextFireMs >= 0 && nowMs >= NextFireMs;

        /// <summary>Encounter terrain (1–9, 0 = none) at a global tile: the tile's sector terrain id
        /// through the <see cref="WmapTerrain"/> mapping.</summary>
        public int WmapTerrainAt(long tileX, long tileY)
            => Terrain == null
                ? WmapTerrain.Invalid
                : WmapTerrain.FromTerrainId(Terrain.TerrainId((int)(tileX >> 6), (int)(tileY >> 6)));

        /// <summary>The k-th monster's tile offset from the spawn origin (retail 0x5594E0 — arcanum-ce's
        /// copy is garbled; k restarts at 0 for every critter slot, so slots overlap):
        /// (0,1), (1,1), (1,2), (1,0), (2,1), (2,2), (2,0), (3,1)…</summary>
        public static Vector2Int SpawnOffset(int k)
            => k == 0 ? new Vector2Int(0, 1) : new Vector2Int((k - 1) / 3 + 1, k % 3);
    }
}
