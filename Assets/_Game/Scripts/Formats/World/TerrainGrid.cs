using System.IO;
using Arcanum.Formats.IO;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// A map's per-sector terrain ids — <c>terrain.tdf</c> (engine <c>terrain.c</c>). Header is 0x20
    /// bytes: <c>float version</c> (1.2), <c>uint flags</c> (bit 0 = compressed), <c>int64 width</c> /
    /// <c>int64 height</c> in sectors, <c>int base_terrain_type</c> (+ padding). Compressed data is one
    /// independent zlib stream per row, each prefixed by an <c>int32</c> byte length; rows are inflated
    /// on demand through the engine's 4-row cache (<c>sub_4E9410</c>). A terrain id packs the base
    /// terrain type at bits 11–15 and the composite type at bits 6–10 (<c>sub_4E8DC0/sub_4E8DD0</c>).
    /// </summary>
    public sealed class TerrainGrid
    {
        private const int HeaderSize = 0x20;
        private const int RowCacheSize = 4;

        public readonly int Width;   // sectors
        public readonly int Height;  // sectors
        public readonly int BaseTerrainType;

        private readonly byte[] _data;          // whole file (compressed rows referenced by _rowOffset)
        private readonly int[] _rowOffset;      // per-row payload offset into _data (compressed only)
        private readonly int[] _rowSize;        // per-row compressed byte count
        private readonly ushort[] _raw;         // uncompressed grid (flags bit 0 clear)

        private readonly ushort[][] _cacheRows = new ushort[RowCacheSize][];
        private readonly int[] _cacheY = { -1, -1, -1, -1 };
        private int _cacheNext;

        private TerrainGrid(int width, int height, int baseTerrainType, byte[] data, int[] rowOffset, int[] rowSize, ushort[] raw)
        {
            Width = width;
            Height = height;
            BaseTerrainType = baseTerrainType;
            _data = data;
            _rowOffset = rowOffset;
            _rowSize = rowSize;
            _raw = raw;
        }

        /// <summary>The engine's base-terrain extraction (<c>sub_4E8DC0</c>).</summary>
        public static int BaseType(ushort tid) => (tid >> 11) & 0x1F;

        /// <summary>The engine's composite-terrain extraction (<c>sub_4E8DD0</c>).</summary>
        public static int CompositeType(ushort tid) => (tid >> 6) & 0x1F;

        /// <summary>The terrain id of sector (<paramref name="sectorX"/>, <paramref name="sectorY"/>);
        /// 0xFFFF out of bounds (engine <c>sub_4E87F0</c> returns −1).</summary>
        public ushort TerrainId(int sectorX, int sectorY)
        {
            if (sectorX < 0 || sectorX >= Width || sectorY < 0 || sectorY >= Height) return 0xFFFF;
            if (_raw != null) return _raw[sectorX + sectorY * Width];
            return Row(sectorY)[sectorX];
        }

        public static TerrainGrid Read(byte[] tdf)
        {
            if (tdf == null || tdf.Length < HeaderSize)
                throw new DatFormatException("terrain.tdf is too small for its header.");

            using var reader = new BinaryReader(new MemoryStream(tdf, writable: false));
            float version = reader.ReadSingle();
            uint flags = reader.ReadUInt32();
            long width = reader.ReadInt64();
            long height = reader.ReadInt64();
            int baseTerrain = reader.ReadInt32();
            if (version < 1.19f || version > 1.21f)
                throw new DatFormatException($"terrain.tdf version {version} is not the expected 1.2.");

            int w = (int)width, h = (int)height;
            if ((flags & 0x1) == 0)
            {
                var raw = new ushort[w * h];
                var span = new MemoryStream(tdf, HeaderSize, tdf.Length - HeaderSize);
                using var r2 = new BinaryReader(span);
                for (int i = 0; i < raw.Length; i++) raw[i] = r2.ReadUInt16();
                return new TerrainGrid(w, h, baseTerrain, null, null, null, raw);
            }

            // Compressed: walk the [int32 size][zlib row] runs once so rows can be inflated on demand.
            var offsets = new int[h];
            var sizes = new int[h];
            int off = HeaderSize;
            for (int y = 0; y < h; y++)
            {
                if (off + 4 > tdf.Length) throw new DatFormatException($"terrain.tdf truncated at row {y}.");
                int size = tdf[off] | (tdf[off + 1] << 8) | (tdf[off + 2] << 16) | (tdf[off + 3] << 24);
                off += 4;
                if (size < 0 || off + size > tdf.Length)
                    throw new DatFormatException($"terrain.tdf row {y} has a bad size ({size}).");
                offsets[y] = off;
                sizes[y] = size;
                off += size;
            }

            return new TerrainGrid(w, h, baseTerrain, tdf, offsets, sizes, null);
        }

        private ushort[] Row(int y)
        {
            for (int i = 0; i < RowCacheSize; i++)
                if (_cacheY[i] == y)
                    return _cacheRows[i];

            byte[] bytes = ZlibInflate.Inflate(_data, _rowOffset[y], _rowSize[y], Width * 2);
            var row = new ushort[Width];
            for (int x = 0; x < Width; x++) row[x] = (ushort)(bytes[x * 2] | (bytes[x * 2 + 1] << 8));

            int slot = _cacheNext;
            _cacheRows[slot] = row;
            _cacheY[slot] = y;
            _cacheNext = (slot + 1) % RowCacheSize;
            return row;
        }
    }
}
