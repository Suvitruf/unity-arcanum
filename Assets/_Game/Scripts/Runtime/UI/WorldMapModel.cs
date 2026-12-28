using System;
using System.Threading.Tasks;
using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// What the world-map window needs of the game's data: the area list and the layout, read once, and the
    /// overland picture, which is put together for as long as the window is up (<see cref="ComposeOverland"/>).
    /// </summary>
    public sealed class WorldMapModel
    {
        public WorldMapInfo Info { get; }
        public AreaList Areas { get; }
        private readonly DatVirtualFileSystem _vfs;

        private WorldMapModel(DatVirtualFileSystem vfs, WorldMapInfo info, AreaList areas)
        {
            _vfs = vfs;
            Info = info;
            Areas = areas;
        }

        public int PixelWidth => Info.PixelWidth;
        public int PixelHeight => Info.PixelHeight;

        /// <summary>Loads the model for world-map id 0 (the main overland). Returns null if data is absent.</summary>
        public static WorldMapModel Load(DatVirtualFileSystem vfs, AreaList areas)
        {
            if (vfs == null || !vfs.Exists("WorldMap/WorldMap.mes")) return null;
            MesFile wmMes = MesReader.Read(vfs.ReadAllBytes("WorldMap/WorldMap.mes"));
            if (!WorldMapInfo.TryParse(wmMes, worldmapId: 0, out WorldMapInfo info)) return null;

            return new WorldMapModel(vfs, info, areas ?? new AreaList(new System.Collections.Generic.List<Area>()));
        }

        /// <summary>The full overland image (numHor·tile × numVer·tile, e.g. 2000×2000), upright: 15 MB on the
        /// graphics card, which the caller destroys.</summary>
        // Assembles the numHor×numVer grid of <base>NNN.bmp chunks (1-based, row-major, chunk 001 = top-left)
        // into one texture. Chunk bytes and the texture are both bottom-up (Unity order); a grid row r (r=0 at
        // the map top) lands in composite rows [H−(r+1)·ts … H−r·ts−1], so its bottom row sits at H−(r+1)·ts.
        public Texture2D ComposeOverland()
        {
            var tex = new Texture2D(PixelWidth, PixelHeight, TextureFormat.RGBA32, mipChain: false)
            {
                name = "WorldMapOverland",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            Span<byte> pixels = tex.GetPixelData<byte>(0).AsSpan();
            pixels.Clear();
            var row = new BmpImage?[Info.NumHorTiles];
            for (int r = 0; r < Info.NumVerTiles; r++)
            {
                int first = r * Info.NumHorTiles + 1; // 1-based chunk number
                // Decoding the four million pixels is nearly all of the time it takes to open the window.
#if UNITY_WEBGL && !UNITY_EDITOR
                for (int c = 0; c < row.Length; c++) row[c] = ReadChunk(first + c);
#else
                Parallel.For(0, row.Length, c => row[c] = ReadChunk(first + c));
#endif
                for (int c = 0; c < row.Length; c++)
                    if (row[c] is BmpImage chunk) CopyChunk(chunk, pixels, c * WorldMapInfo.TileSize, PixelHeight - (r + 1) * WorldMapInfo.TileSize);
            }

            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }

        private BmpImage? ReadChunk(int number)
        {
            string path = Info.ChunkPath(number);
            if (!_vfs.Exists(path)) return null;
            try
            {
                return BmpReader.Read(_vfs.ReadAllBytes(path));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"'{path}' cannot be read, its part of the world map stays black: {e.Message}");
                return null;
            }
        }

        // left, bottom: where the chunk's lower left corner lies in the whole picture.
        private void CopyChunk(BmpImage chunk, Span<byte> pixels, int left, int bottom)
        {
            int width = Math.Min(chunk.Width, PixelWidth - left);
            for (int y = 0; y < chunk.Height; y++)
            {
                int line = bottom + y;
                if (line < 0 || line >= PixelHeight) continue;
                chunk.Rgba.AsSpan(y * chunk.Width * 4, width * 4).CopyTo(pixels.Slice((line * PixelWidth + left) * 4));
            }
        }
    }
}
