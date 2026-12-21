using System;
using System.Collections.Generic;
using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the town-map formats against the engine (townmap.c): the <c>townmap.mes</c> index
    /// with its <c>[w:1]</c> flag, the 48-byte <c>.tmi</c> layout, the tile ↔ map-pixel conversion and
    /// the known-tile bit array with its shaded-edge rule.</summary>
    public class TownMapTests
    {
        // The shipped townmap/Shrouded Hills/Shrouded Hills.tmi.
        private static TownMapInfo ShroudedHills() => TownMapInfo.Read(Tmi(2, 25600, 12800, 100, 100, 90208, 84192, 0.25f));

        private static byte[] Tmi(int version, int width, int height, int hor, int vert, uint x, uint y, float scale)
        {
            var data = new byte[TownMapInfo.FileSize];
            BitConverter.GetBytes(version).CopyTo(data, 0x00);
            BitConverter.GetBytes(width).CopyTo(data, 0x0C);
            BitConverter.GetBytes(height).CopyTo(data, 0x10);
            BitConverter.GetBytes(hor).CopyTo(data, 0x14);
            BitConverter.GetBytes(vert).CopyTo(data, 0x18);
            BitConverter.GetBytes(x).CopyTo(data, 0x20);
            BitConverter.GetBytes(y).CopyTo(data, 0x24);
            BitConverter.GetBytes(scale).CopyTo(data, 0x28);
            return data;
        }

        [Test]
        public void Table_StripsTheWaitFlagFromTheName()
        {
            var table = TownMapTable.FromMes(new MesFile(new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(0, "<none>"),
                new KeyValuePair<int, string>(3, "Shrouded Hills [w:1]"),
                new KeyValuePair<int, string>(33, "Bessie Toones"),
                new KeyValuePair<int, string>(40, "Somewhere   [W: 0]"),
            }));

            Assert.AreEqual("Shrouded Hills", table.Name(3));
            Assert.IsTrue(table.IsWaitable(3));
            Assert.AreEqual("Bessie Toones", table.Name(33));
            Assert.IsFalse(table.IsWaitable(33));
            Assert.AreEqual("Somewhere", table.Name(40));
            Assert.IsFalse(table.IsWaitable(40));
            Assert.IsNull(table.Name(99));
            Assert.AreEqual("townmap/Bessie Toones/Bessie Toones000294.bmp", TownMapTable.TilePath("Bessie Toones", 294));
            Assert.AreEqual("townmap/Bessie Toones/Bessie Toones.tmi", TownMapTable.InfoPath("Bessie Toones"));
        }

        [Test]
        public void Info_ReadsTheLayoutAndDerivesTheTileSize()
        {
            TownMapInfo info = ShroudedHills();

            Assert.AreEqual(100, info.NumHorTiles);
            Assert.AreEqual(100, info.NumVertTiles);
            Assert.AreEqual(90208, info.CenterX);
            Assert.AreEqual(84192, info.CenterY);
            Assert.AreEqual(64, info.TileWidth);  // 25600 / 100 * 0.25
            Assert.AreEqual(32, info.TileHeight); // 12800 / 100 * 0.25
            Assert.AreEqual(6400, info.PixelWidth);
            Assert.AreEqual(3200, info.PixelHeight);
        }

        [Test]
        public void Info_RefusesOtherVersionsAndShortFiles()
        {
            Assert.IsNull(TownMapInfo.Read(Tmi(1, 25600, 12800, 100, 100, 1, 1, 0.25f)));
            Assert.IsNull(TownMapInfo.Read(new byte[TownMapInfo.FileSize - 1]));
            Assert.IsNull(TownMapInfo.Read(null));
        }

        [Test]
        public void Info_ConvertsBetweenTilesAndMapPixels()
        {
            TownMapInfo info = ShroudedHills();

            // The map's centre tile lands in the middle of the picture (one tile-corner offset aside).
            Assert.IsTrue(info.TryLocToCoords(90208, 84192, out int cx, out int cy));
            Assert.AreEqual(3200, cx);
            Assert.AreEqual(1600, cy);

            // location_xy: sx = 40·(y − x − 1), sy = 20·(y + x); then ×0.25.
            Assert.IsTrue(info.TryLocToCoords(90158, 84176, out int x, out int y));
            Assert.AreEqual(3540, x);
            Assert.AreEqual(1270, y);
            Assert.AreEqual(55 + 100 * 39, info.TileIndexAt(90158, 84176));

            info.CoordsToLoc(3540, 1270, out long tileX, out long tileY);
            Assert.AreEqual(90158, tileX);
            Assert.AreEqual(84175, tileY); // the pixel is the tile's corner — location_at lands one row up
        }

        [Test]
        public void Info_ReportsTilesOutsideThePicture()
        {
            TownMapInfo info = ShroudedHills();

            Assert.IsFalse(info.TryLocToCoords(90208 + 2000, 84192, out int x, out int y));
            Assert.AreEqual(0, x);
            Assert.AreEqual(0, y);
            Assert.AreEqual(-1, info.TileIndexAt(90208 + 2000, 84192));
        }

        [Test]
        public void Fog_StoresOneBitPerTile()
        {
            var fog = new TownMapFog(20, 20);

            Assert.AreEqual(50, fog.Bits.Length);
            Assert.IsTrue(fog.SetKnown(294));
            Assert.IsFalse(fog.SetKnown(294)); // already known
            Assert.IsTrue(fog.IsKnown(294));
            Assert.AreEqual(1 << (294 % 8), fog.Bits[294 / 8]);
            Assert.IsFalse(fog.SetKnown(400));  // past the last tile
            Assert.IsFalse(fog.IsKnown(-1));

            var restored = new TownMapFog(20, 20, fog.Bits);
            Assert.IsTrue(restored.IsKnown(294));
            Assert.IsFalse(restored.IsKnown(295));

            fog.SetAll(true);
            Assert.IsTrue(fog.IsKnown(0));
            Assert.IsTrue(fog.IsKnown(399));
            fog.SetAll(false);
            Assert.IsFalse(fog.IsKnown(294));
        }

        [Test]
        public void Fog_SizeRoundsUpToWholeBytes()
        {
            Assert.AreEqual(2, new TownMapFog(3, 3).Bits.Length);
            Assert.AreEqual(1, new TownMapFog(4, 2).Bits.Length);
        }

        [Test]
        public void Fog_LightsTheCornersThatTouchAKnownTile()
        {
            var fog = new TownMapFog(5, 5);
            fog.SetKnown(12); // the centre tile: column 2, row 2
            Func<int, bool> known = fog.IsKnown;

            Assert.AreEqual(TownMapFog.BottomLeft | TownMapFog.BottomRight, fog.LitCorners(7, known));  // above it
            Assert.AreEqual(TownMapFog.TopLeft | TownMapFog.TopRight, fog.LitCorners(17, known));       // below it
            Assert.AreEqual(TownMapFog.TopRight | TownMapFog.BottomRight, fog.LitCorners(11, known));   // left of it
            Assert.AreEqual(TownMapFog.TopLeft | TownMapFog.BottomLeft, fog.LitCorners(13, known));     // right of it
            Assert.AreEqual(TownMapFog.BottomRight, fog.LitCorners(6, known));                          // up-left
            Assert.AreEqual(TownMapFog.TopLeft, fog.LitCorners(18, known));                             // down-right
            Assert.AreEqual(0, fog.LitCorners(0, known));                                               // not adjacent
            Assert.AreEqual(0, fog.LitCorners(14, known));                                              // two columns away
        }

        [Test]
        public void Fog_DoesNotWrapAroundTheMapEdges()
        {
            var fog = new TownMapFog(5, 5);
            fog.SetKnown(4); // the last tile of the first row
            Func<int, bool> known = fog.IsKnown;

            Assert.AreEqual(0, fog.LitCorners(5, known));  // the first tile of the next row is not a neighbour
            Assert.AreEqual(TownMapFog.TopRight, fog.LitCorners(8, known));
        }
    }
}
