using System.Collections.Generic;
using System.IO;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// A map's blocked sectors — <c>map.sbf</c> (engine <c>sector_block_load_internal</c>, sector.c:2333):
    /// an <c>int32</c> count, then that many <c>int64</c> sector ids (<c>x | y &lt;&lt; 26</c>). A blocked sector
    /// stops the world-map path through it, refuses to open the map from inside it, and answers the
    /// script condition <c>SCT_SECTOR_IS_BLOCKED</c>; it never stops walking. Scripts switch a sector with
    /// <c>SAT_TOGGLE_SECTOR_BLOCKED</c> and the engine keeps the changed list in the save.
    /// </summary>
    public static class SectorBlockList
    {
        /// <summary>The engine's sector id of sector (<paramref name="x"/>, <paramref name="y"/>).</summary>
        public static long Id(int x, int y) => (uint)x | ((long)y << 26);

        public static int X(long id) => (int)(id & 0x3FFFFFF);

        public static int Y(long id) => (int)((id >> 26) & 0x3FFFFFF);

        public static HashSet<long> Read(byte[] sbf)
        {
            var blocked = new HashSet<long>();
            if (sbf == null) return blocked;
            if (sbf.Length < 4) throw new DatFormatException("map.sbf is too small for its count.");
            using var reader = new BinaryReader(new MemoryStream(sbf, writable: false));
            int count = reader.ReadInt32();
            if (count < 0 || 4 + (long)count * 8 > sbf.Length)
                throw new DatFormatException($"map.sbf names {count} sectors but holds {(sbf.Length - 4) / 8}.");
            for (int i = 0; i < count; i++) blocked.Add(reader.ReadInt64());
            return blocked;
        }

        public static byte[] Write(IEnumerable<long> blocked)
        {
            var ids = new List<long>(blocked);
            using var stream = new MemoryStream(4 + ids.Count * 8);
            using var writer = new BinaryWriter(stream);
            writer.Write(ids.Count);
            foreach (long id in ids) writer.Write(id);
            writer.Flush();
            return stream.ToArray();
        }
    }
}
