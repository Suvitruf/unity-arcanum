using Arcanum.Formats.Art;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Loads and holds everything the world-map window needs: the area list, the layout info and the
    /// composed overland texture. Built once from the game VFS.
    /// </summary>
    public sealed class WorldMapModel
    {
        public WorldMapInfo Info { get; }
        public AreaList Areas { get; }
        /// <summary>The full overland image (numHor·tile × numVer·tile, e.g. 2000×2000), upright.</summary>
        public Texture2D Overland { get; }

        private WorldMapModel(WorldMapInfo info, AreaList areas, Texture2D overland)
        {
            Info = info;
            Areas = areas;
            Overland = overland;
        }

        public int PixelWidth => Info.PixelWidth;
        public int PixelHeight => Info.PixelHeight;

        /// <summary>Loads the model for world-map id 0 (the main overland). Returns null if data is absent.</summary>
        public static WorldMapModel Load(DatVirtualFileSystem vfs)
        {
            if (vfs == null || !vfs.Exists("WorldMap/WorldMap.mes")) return null;
            MesFile wmMes = MesReader.Read(vfs.ReadAllBytes("WorldMap/WorldMap.mes"));
            if (!WorldMapInfo.TryParse(wmMes, worldmapId: 0, out WorldMapInfo info)) return null;

            AreaList areas = vfs.Exists("mes/gamearea.mes")
                ? AreaList.FromMes(MesReader.Read(vfs.ReadAllBytes("mes/gamearea.mes")))
                : new AreaList(new System.Collections.Generic.List<Area>());

            Texture2D overland = ComposeOverland(vfs, info);
            return new WorldMapModel(info, areas, overland);
        }

        // Assembles the numHor×numVer grid of <base>NNN.bmp chunks (1-based, row-major, chunk 001 = top-left)
        // into one texture. Chunk bytes and the texture are both bottom-up (Unity order); a grid row r (r=0 at
        // the map top) lands in composite rows [H−(r+1)·ts … H−r·ts−1], so its bottom row sits at H−(r+1)·ts.
        private static Texture2D ComposeOverland(DatVirtualFileSystem vfs, WorldMapInfo info)
        {
            int w = info.PixelWidth, h = info.PixelHeight, ts = WorldMapInfo.TileSize;
            var pixels = new Color32[w * h];
            for (int r = 0; r < info.NumVerTiles; r++)
            {
                for (int c = 0; c < info.NumHorTiles; c++)
                {
                    int idx = r * info.NumHorTiles + c + 1; // 1-based chunk number
                    string path = info.ChunkPath(idx);
                    if (!vfs.Exists(path)) continue;
                    BmpImage chunk;
                    try { chunk = BmpReader.Read(vfs.ReadAllBytes(path)); }
                    catch { continue; }

                    int baseRow = h - (r + 1) * ts; // composite row of this chunk's bottom line
                    int baseCol = c * ts;
                    int cw = chunk.Width, ch = chunk.Height;
                    for (int cy = 0; cy < ch; cy++)
                    {
                        int dstRow = baseRow + cy;
                        if (dstRow < 0 || dstRow >= h) continue;
                        int dst = dstRow * w + baseCol;
                        int src = cy * cw * 4;
                        for (int cx = 0; cx < cw; cx++)
                        {
                            int s = src + cx * 4;
                            pixels[dst + cx] = new Color32(chunk.Rgba[s], chunk.Rgba[s + 1], chunk.Rgba[s + 2], 255);
                        }
                    }
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false)
            {
                name = "WorldMapOverland",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false);
            return tex;
        }
    }
}
