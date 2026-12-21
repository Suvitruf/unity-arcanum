using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// The terrain types of <c>terrain/terrain.mes</c> (engine <c>terrain_init_types</c>, terrain.c:644):
    /// entries 0…31 name a base terrain — the name is also the folder of its template sectors — and a
    /// trailing <c>/b</c> marks it as blocking (water, the mountains). The run ends at the first missing
    /// number.
    /// <para>A sector of a map that has no <c>.sec</c> file of its own is loaded from a template chosen by
    /// the sector's terrain id (<see cref="SectorTemplatePath"/>); a blocking terrain with no file of its
    /// own cannot be crossed on the world map (<see cref="IsBlocking"/>).</para>
    /// </summary>
    public sealed class TerrainTypes
    {
        public const int MaxTypes = 32; // TERRAIN_TYPE_MAX

        // qword_5B9968 (terrain.c:50): the template sector of a transition, by the terrain id's 4-bit
        // edge pattern; −1 = that pattern is stored the other way round (pattern 15 − n of "to → from").
        private static readonly long[] TransitionSector =
        {
            -1, 1, (2L << 26) | 1, (1L << 26) | 1, (2L << 26) | 3, 0, (2L << 26) | 2, -1,
            3, 2, -1, -1, (1L << 26) | 3, -1, -1, -1,
        };

        private readonly List<string> _names = new List<string>();
        private readonly List<bool> _blocking = new List<bool>();

        public int Count => _names.Count;

        public static TerrainTypes FromMes(MesFile mes)
        {
            var types = new TerrainTypes();
            for (int i = 0; i < MaxTypes; i++)
            {
                string text = mes?.Get(i);
                if (text == null) break;
                int flag = text.IndexOf("/b", System.StringComparison.Ordinal);
                types._blocking.Add(flag >= 0);
                types._names.Add((flag >= 0 ? text.Substring(0, flag) : text).TrimEnd());
            }
            return types;
        }

        /// <summary>The folder name of a base terrain (<c>terrain_base_name</c>), or null.</summary>
        public string Name(int type) => type >= 0 && type < _names.Count ? _names[type] : null;

        /// <summary>Engine <c>terrain_is_blocked</c> (terrain.c:629, retail 0x4E8E00) for a terrain id: no
        /// terrain at all (0xFFFF — outside the map), or its base type or its second type is flagged
        /// <c>/b</c>.</summary>
        public bool IsBlocking(ushort terrainId)
        {
            if (terrainId == 0xFFFF) return true;
            return Flagged(TerrainGrid.BaseType(terrainId)) || Flagged(TerrainGrid.CompositeType(terrainId));
        }

        private bool Flagged(int type) => type >= 0 && type < _blocking.Count && _blocking[type];

        /// <summary>Engine <c>terrain_sector_path</c> (terrain.c:367): the template <c>.sec</c> a sector
        /// with this terrain id is loaded from when the map has no file for it — lower case, forward
        /// slashes. A plain terrain has four variants (<c>terrain/forest/0.sec</c>, <c>1</c>,
        /// <c>67108864</c>, <c>67108865</c>); a border between two terrains is one of the nine pieces of
        /// <c>terrain/&lt;from&gt; to &lt;to&gt;/</c>. Null when the id names no known terrain.</summary>
        public string SectorTemplatePath(ushort terrainId)
        {
            if (terrainId == 0xFFFF) return null;
            int baseType = TerrainGrid.BaseType(terrainId);
            int second = TerrainGrid.CompositeType(terrainId);
            int pattern = (terrainId >> 2) & 0xF; // sub_4E8DE0
            int variant = terrainId & 3;          // sub_4E8DF0
            string baseName = Name(baseType);
            if (baseName == null) return null;

            if (baseType == second || pattern == 0)
            {
                long sector = (uint)(variant % 2) | ((long)(variant / 2) << 26); // sub_4E8E60
                return $"terrain/{baseName}/{sector}.sec".ToLowerInvariant();
            }

            string secondName = Name(second);
            if (secondName == null) return null;
            long piece = TransitionSector[pattern];
            string from = baseName, to = secondName;
            if (piece == -1)
            {
                from = secondName;
                to = baseName;
                piece = TransitionSector[15 - pattern];
                if (piece == -1) return null;
            }
            return $"terrain/{from} to {to}/{piece}.sec".ToLowerInvariant();
        }
    }
}
