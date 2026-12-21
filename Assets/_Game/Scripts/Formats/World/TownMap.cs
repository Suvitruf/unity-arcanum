using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>
    /// The town-map index — <c>rules/townmap.mes</c> (engine <c>townmap_mod_load</c>, townmap.c 0x4BE1C0).
    /// Each entry is <c>{id}{Name [w:1]}</c>: the name is both the display name and the folder / file stem
    /// under <c>townmap/</c>; the optional <c>[w:1]</c> suffix marks a town where waiting is allowed
    /// (<c>townmap_is_waitable</c>). Id 0 is <c>TOWNMAP_NONE</c>.
    /// </summary>
    public sealed class TownMapTable
    {
        public const int None = 0;

        private readonly Dictionary<int, string> _names = new Dictionary<int, string>();
        private readonly HashSet<int> _waitable = new HashSet<int>();

        public int Count => _names.Count;
        public IEnumerable<int> Ids => _names.Keys;

        public static TownMapTable FromMes(MesFile mes)
        {
            var table = new TownMapTable();
            if (mes == null) return table;
            foreach (KeyValuePair<int, string> entry in mes.Entries)
            {
                string name = entry.Value ?? "";
                int flag = name.IndexOf("[w:", StringComparison.OrdinalIgnoreCase);
                if (flag >= 0)
                {
                    string value = name.Substring(flag + 3).TrimStart();
                    if (value.Length > 0 && value[0] == '1') table._waitable.Add(entry.Key);
                    name = name.Substring(0, flag).TrimEnd();
                }
                table._names[entry.Key] = name;
            }
            return table;
        }

        /// <summary>The town map's name, or null when the id is not listed.</summary>
        public string Name(int map) => _names.TryGetValue(map, out string name) ? name : null;

        public bool IsWaitable(int map) => _waitable.Contains(map);

        /// <summary><c>townmap\&lt;name&gt;\&lt;name&gt;.tmi</c> — the layout header.</summary>
        public static string InfoPath(string name) => $"townmap/{name}/{name}.tmi";

        /// <summary><c>townmap\&lt;name&gt;\&lt;name&gt;NNNNNN.bmp</c> — one tile of the pre-rendered map. Tiles
        /// of empty ground are simply absent.</summary>
        public static string TilePath(string name, int index) => $"townmap/{name}/{name}{index:D6}.bmp";
    }

    /// <summary>
    /// A town map's layout — the 48-byte <c>.tmi</c> file (engine <c>TownMapInfo</c>, version 2). The map is
    /// a pre-rendered, scaled-down picture of the area cut into <see cref="NumHorTiles"/> ×
    /// <see cref="NumVertTiles"/> bitmaps. <see cref="Width"/> / <see cref="Height"/> are the size of the
    /// pictured area in full-size isometric screen pixels, centred on tile <see cref="CenterX"/>,
    /// <see cref="CenterY"/>; <see cref="Scale"/> (0.25 in every shipped map) converts them to map pixels.
    /// </summary>
    public sealed class TownMapInfo
    {
        public const int FileSize = 0x30;
        public const int SupportedVersion = 2;

        public int Version;
        public int Map;          // not reliable in shipped data (0 in several files) — use the townmap.mes id
        public int Width;
        public int Height;
        public int NumHorTiles;
        public int NumVertTiles;
        public long CenterX;
        public long CenterY;
        public float Scale;

        /// <summary>Size of one tile bitmap in map pixels (engine <c>townmap_tile_bounds</c>).</summary>
        public int TileWidth => (int)(Width / NumHorTiles * Scale);
        public int TileHeight => (int)(Height / NumVertTiles * Scale);

        /// <summary>Size of the whole map in map pixels.</summary>
        public int PixelWidth => TileWidth * NumHorTiles;
        public int PixelHeight => TileHeight * NumVertTiles;

        public int TileCount => NumHorTiles * NumVertTiles;

        /// <summary>Parses a <c>.tmi</c>; null when the data is short or not version 2 (the engine refuses
        /// both).</summary>
        public static TownMapInfo Read(byte[] data)
        {
            if (data == null || data.Length < FileSize) return null;
            int version = BitConverter.ToInt32(data, 0x00);
            if (version != SupportedVersion) return null;
            var info = new TownMapInfo
            {
                Version = version,
                Map = BitConverter.ToInt32(data, 0x08),
                Width = BitConverter.ToInt32(data, 0x0C),
                Height = BitConverter.ToInt32(data, 0x10),
                NumHorTiles = BitConverter.ToInt32(data, 0x14),
                NumVertTiles = BitConverter.ToInt32(data, 0x18),
                CenterX = BitConverter.ToUInt32(data, 0x20), // int64 location: low dword = x, high = y
                CenterY = BitConverter.ToUInt32(data, 0x24),
                Scale = BitConverter.ToSingle(data, 0x28),
            };
            return info.NumHorTiles > 0 && info.NumVertTiles > 0 ? info : null;
        }

        /// <summary>Tile → map pixel (engine <c>townmap_loc_to_coords</c>, 0x4BE670). False when the tile
        /// lies outside the pictured area (the engine then reports 0,0).</summary>
        public bool TryLocToCoords(long tileX, long tileY, out int x, out int y)
        {
            x = 0;
            y = 0;
            if (!TryCanvas(tileX, tileY, out long cx, out long cy)) return false;
            x = (int)(cx * Scale);
            y = (int)(cy * Scale);
            return true;
        }

        /// <summary>Map pixel → tile (engine <c>townmap_coords_to_loc</c>, 0x4BE780).</summary>
        public void CoordsToLoc(int x, int y, out long tileX, out long tileY)
        {
            long offsetX = (int)(x / Scale) - Width / 2;
            long offsetY = (int)(y / Scale) - Height / 2;
            ScreenXy(CenterX, CenterY, out long centerX, out long centerY);
            LocationAt(centerX + offsetX, centerY + offsetY, out tileX, out tileY);
        }

        /// <summary>The index of the map tile that pictures a world tile (the one
        /// <c>townmap_mark_visited</c> reveals), or −1 when the tile is outside the map.</summary>
        public int TileIndexAt(long tileX, long tileY)
        {
            if (!TryCanvas(tileX, tileY, out long x, out long y)) return -1;
            int col = (int)(NumHorTiles * x / Width);
            int row = (int)(NumVertTiles * y / Height);
            return col + NumHorTiles * row;
        }

        // The tile's position on the full-size canvas (0,0 = top-left), false when outside it.
        private bool TryCanvas(long tileX, long tileY, out long x, out long y)
        {
            ScreenXy(CenterX, CenterY, out long centerX, out long centerY);
            ScreenXy(tileX, tileY, out x, out y);
            x += Width / 2 - centerX;
            y += Height / 2 - centerY;
            return x >= 0 && x < Width && y >= 0 && y < Height;
        }

        // Engine location_xy (isometric view, origin 0): the screen position of a tile's top-left corner.
        private static void ScreenXy(long tileX, long tileY, out long sx, out long sy)
        {
            sx = 40 * (tileY - tileX - 1);
            sy = 20 * (tileY + tileX);
        }

        // Engine location_at (isometric view, origin 0).
        private static void LocationAt(long sx, long sy, out long tileX, out long tileY)
        {
            long dx = sx >> 1;
            tileX = FloorDiv(sy - dx, 40);
            tileY = FloorDiv(sy + dx, 40);
        }

        private static long FloorDiv(long value, long divisor)
        {
            long q = value / divisor;
            return value < 0 ? q - 1 : q; // the engine decrements every negative quotient, exact or not
        }
    }

    /// <summary>
    /// Which tiles of one town map the player has seen — the engine's "k-state" bit array
    /// (<c>townmap_kstate</c>, saved as <c>&lt;name&gt;.tmf</c>): bit <c>index % 8</c> of byte
    /// <c>index / 8</c>. A tile becomes known when the player steps on a world tile it pictures
    /// (<c>townmap_mark_visited</c>) or when a script reveals the whole map (<c>townmap_set_known</c>).
    /// </summary>
    public sealed class TownMapFog
    {
        /// <summary>Corner bits of <see cref="LitCorners"/>.</summary>
        public const int TopLeft = 0x8, TopRight = 0x4, BottomRight = 0x2, BottomLeft = 0x1;

        // Which corners of an unknown tile a known neighbour lights, indexed [dy, dx] over the 3×3 block
        // around it (townmap_tile_blit_info, 0x4BEAF0).
        private static readonly int[,] NeighbourCorners =
        {
            { 0x8, 0x8 | 0x4, 0x4 },
            { 0x8 | 0x1, 0, 0x4 | 0x2 },
            { 0x1, 0x2 | 0x1, 0x2 },
        };

        private readonly int _columns;
        private readonly int _rows;
        private readonly byte[] _bits;

        public TownMapFog(int columns, int rows, byte[] saved = null)
        {
            _columns = columns;
            _rows = rows;
            int count = columns * rows;
            _bits = new byte[count / 8 + (count % 8 != 0 ? 1 : 0)];
            if (saved != null) Array.Copy(saved, _bits, Math.Min(saved.Length, _bits.Length));
        }

        public TownMapFog(TownMapInfo info, byte[] saved = null) : this(info.NumHorTiles, info.NumVertTiles, saved)
        {
        }

        /// <summary>The raw bit array, in the <c>.tmf</c> layout.</summary>
        public byte[] Bits => _bits;

        public bool IsKnown(int index)
            => index >= 0 && index < _columns * _rows && (_bits[index / 8] & (1 << (index % 8))) != 0;

        /// <summary>Marks one tile known; true when that changed anything.</summary>
        public bool SetKnown(int index)
        {
            if (index < 0 || index >= _columns * _rows || IsKnown(index)) return false;
            _bits[index / 8] |= (byte)(1 << (index % 8));
            return true;
        }

        /// <summary>Reveals or hides the whole map (the engine fills every byte, padding bits included).</summary>
        public void SetAll(bool known)
        {
            for (int i = 0; i < _bits.Length; i++) _bits[i] = known ? (byte)0xFF : (byte)0;
        }

        /// <summary>
        /// For a tile the player has NOT seen: which of its corners touch a seen tile. The engine draws
        /// such a tile shaded from full brightness at those corners to black at the others, and does not
        /// draw it at all when the result is 0. <paramref name="isKnown"/> is the engine's
        /// <c>townmap_tile_known_get</c> — the bit AND the tile bitmap existing.
        /// </summary>
        public int LitCorners(int index, Func<int, bool> isKnown)
        {
            int baseCol = index % _columns - 1;
            int baseRow = index / _columns - 1;
            int corners = 0;
            for (int dy = 0; dy < 3; dy++)
            {
                for (int dx = 0; dx < 3; dx++)
                {
                    int row = baseRow + dy, col = baseCol + dx;
                    if (col < 0 || col >= _columns || row < 0 || row >= _rows) continue;
                    if (isKnown(col + _columns * row)) corners |= NeighbourCorners[dy, dx];
                }
            }
            return corners;
        }
    }
}
