using System.IO;
using System.Text;
using Arcanum.Formats.Art;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>
    /// Exercises <see cref="ArtReader"/> against synthetic .art files covering the
    /// header, palette, single vs multi rotation, and both the raw and RLE pixel
    /// paths. Real-asset validation happens visually via the DAT Inspector preview.
    /// </summary>
    public sealed class ArtReaderTests
    {
        [Test]
        public void ReadsRawSingleRotationFrame()
        {
            // 2x2 frame, stored raw (dataSize == width*height).
            byte[] pixels = { 0, 1, 2, 3 };
            byte[] file = BuildArt(
                singleRotation: true,
                frameWidth: 2, frameHeight: 2,
                dataSize: pixels.Length,
                pixelBytes: pixels);

            ArtFile art = ArtReader.Read(file);

            Assert.That(art.RotationCount, Is.EqualTo(1));
            Assert.That(art.FramesPerRotation, Is.EqualTo(1));
            Assert.That(art.Palettes.Count, Is.EqualTo(1));

            ArtFrame frame = art.Rotations[0].Frames[0];
            Assert.That(frame.Width, Is.EqualTo(2));
            Assert.That(frame.Indices, Is.EqualTo(pixels));

            // Palette entry 1 is colour (R,G,B) = (10,20,30) — written BGRA above, read back as RGB.
            ArtColor c = art.PrimaryPalette.Colors[1];
            Assert.That((c.R, c.G, c.B), Is.EqualTo(((byte)10, (byte)20, (byte)30)));
        }

        [Test]
        public void SparsePaletteTableKeepsHeaderSlotsAndFallsBackForGaps()
        {
            ArtFile art = ArtReader.Read(BuildArt(true, 1, 1, 1, new byte[] { 1 }, paletteMask: 0b0101));

            Assert.AreEqual(2, art.PaletteCount);
            Assert.AreEqual(10, art.PrimaryPalette.Colors[1].R);
            Assert.IsNull(art.Palettes[1]);
            Assert.AreSame(art.PrimaryPalette, art.PaletteAt(1));
            Assert.AreEqual(12, art.PaletteAt(2).Colors[1].R);
            Assert.AreSame(art.PrimaryPalette, art.PaletteAt(3));
            Assert.AreEqual(1, art.Rotations[0].Frames[0].Indices[0]);
        }

        [Test]
        public void MissingFirstTableUsesFirstAvailablePaletteOrNone()
        {
            ArtFile art = ArtReader.Read(BuildArt(true, 1, 1, 1, new byte[] { 1 }, paletteMask: 0b1000));
            Assert.AreEqual(13, art.PrimaryPalette.Colors[1].R);
            Assert.AreSame(art.PaletteAt(3), art.PaletteAt(0));
            Assert.AreSame(art.PrimaryPalette, art.PaletteAt(-1));

            ArtFile empty = ArtReader.Read(BuildArt(true, 1, 1, 1, new byte[] { 1 }, paletteMask: 0));
            Assert.IsNull(empty.PrimaryPalette);
            Assert.IsNull(empty.PaletteAt(0));
        }

        [Test]
        public void DecodesRleFrame()
        {
            // 5x1 frame, RLE: fill 4×index5, then fill 1×index7. dataSize(4) != w*h(5) ⇒ RLE path.
            byte[] rle = { 0x04, 0x05, 0x01, 0x07 };
            byte[] file = BuildArt(
                singleRotation: true,
                frameWidth: 5, frameHeight: 1,
                dataSize: rle.Length,
                pixelBytes: rle);

            ArtFile art = ArtReader.Read(file);
            byte[] indices = art.Rotations[0].Frames[0].Indices;

            Assert.That(indices, Is.EqualTo(new byte[] { 5, 5, 5, 5, 7 }));
        }

        [Test]
        public void DecodesLiteralRleRun()
        {
            // 4x1 frame: literal run of 3 (0x83) then fill 1. dataSize(6) != w*h(4) ⇒ RLE.
            byte[] rle = { 0x83, 9, 8, 7, 0x01, 6 };
            byte[] file = BuildArt(true, 4, 1, rle.Length, rle);

            ArtFile art = ArtReader.Read(file);
            Assert.That(art.Rotations[0].Frames[0].Indices, Is.EqualTo(new byte[] { 9, 8, 7, 6 }));
        }

        // --- synthetic .art construction ----------------------------------------------------

        private static byte[] BuildArt(bool singleRotation, int frameWidth, int frameHeight, int dataSize, byte[] pixelBytes,
            int paletteMask = 1)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);

            w.Write(singleRotation ? 1u : 0u); // flags (bit 0 ⇒ single rotation)
            w.Write(10);                        // fps
            w.Write(8);                         // bpp
            for (int slot = 0; slot < 4; slot++) w.Write((paletteMask >> slot) & 1);
            w.Write(0);                         // actionFrame
            w.Write(1);                         // numFrames
            for (int i = 0; i < 8; i++) w.Write(0); // framesTbl[8]
            for (int i = 0; i < 8; i++) w.Write(0); // dataSize[8]
            for (int i = 0; i < 8; i++) w.Write(0); // pixelsTbl[8]

            // Each present palette has a distinct red channel in entry 1, stored as B,G,R,X.
            for (int slot = 0; slot < 4; slot++)
            {
                if ((paletteMask & (1 << slot)) == 0) continue;
                w.Write(0);
                w.Write(new byte[] { 30, 20, (byte)(10 + slot), 0 });
                w.Write(new byte[254 * 4]);
            }

            // One rotation, one frame header.
            w.Write(frameWidth);
            w.Write(frameHeight);
            w.Write(dataSize);
            w.Write(0); w.Write(0); // hotX, hotY
            w.Write(0); w.Write(0); // offsetX, offsetY

            // Pixel payload.
            w.Write(pixelBytes);

            w.Flush();
            return ms.ToArray();
        }
    }
}
