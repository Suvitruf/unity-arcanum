using System;
using System.Collections.Generic;
using System.IO;
using Arcanum.Formats.Video;
using NUnit.Framework;

namespace Arcanum.Tests.EditMode
{
    /// <summary>Tiny films made here, bit by bit. That the shipped ones come out right to the last bit is checked against
    /// ffmpeg.</summary>
    public sealed class BinkTests
    {
        private const int Same = 0, Fill = 6;

        private sealed class BitWriter
        {
            private readonly List<byte> _bytes = new List<byte>();
            private int _count;

            public BitWriter Write(int value, int bits)
            {
                for (int i = 0; i < bits; i++, _count++)
                {
                    if (_count % 8 == 0) _bytes.Add(0);
                    if ((value >> i & 1) != 0) _bytes[_count / 8] |= (byte)(1 << _count % 8);
                }
                return this;
            }

            public BitWriter Align()
            {
                while (_count % 32 != 0) Write(0, 1);
                return this;
            }

            public byte[] ToArray() => _bytes.ToArray();
        }

        // A plane with one row of blocks for every array of colours; a colour below zero leaves the block as it was.
        private static void WritePlane(BitWriter bits, int width, params int[][] rows)
        {
            for (int tree = 0; tree < 2 + 16 + 5; tree++) bits.Write(0, 4); // the plain tree everywhere: four bits a value
            int across = rows[0].Length, aligned = (Math.Max(width, 8) + 7) & ~7;
            foreach (int[] row in rows)
            {
                WriteCount(bits, aligned / 8, row.Length).Write(0, 1);
                foreach (int colour in row) bits.Write(colour < 0 ? Same : Fill, 4);
                WriteCount(bits, aligned / 16, 0);
                int[] colours = Array.FindAll(row, c => c >= 0);
                WriteCount(bits, across * 64, colours.Length);
                if (colours.Length > 0) bits.Write(0, 1);
                foreach (int colour in colours) bits.Write(colour >> 4, 4).Write(colour & 15, 4);
                WriteCount(bits, across * 8, 0);
                for (int stream = 0; stream < 4; stream++) WriteCount(bits, aligned / 8, 0);
                WriteCount(bits, across * 48, 0);
            }
            bits.Align();
        }

        // Once a stream has said "none" it says nothing more, so the test films have one row of blocks, or the same streams in each.
        private static BitWriter WriteCount(BitWriter bits, int most, int count)
        {
            int width = 1;
            while (1 << width <= most + 511) width++;
            return bits.Write(count, width);
        }

        private static byte[] Picture(int[] light, int second, int first)
        {
            var bits = new BitWriter().Write(0, 32);
            WritePlane(bits, 16, light);
            WritePlane(bits, 8, new[] { second });
            WritePlane(bits, 8, new[] { first });
            return bits.ToArray();
        }

        private static byte[] Film(byte[][] sounds, byte[][] pictures, int width = 16, int height = 8)
        {
            var frames = new List<byte[]>();
            for (int i = 0; i < pictures.Length; i++)
            {
                var frame = new MemoryStream();
                var writer = new BinaryWriter(frame);
                if (sounds != null)
                {
                    writer.Write(sounds[i].Length);
                    writer.Write(sounds[i]);
                }
                writer.Write(pictures[i]);
                frames.Add(frame.ToArray());
            }

            var stream = new MemoryStream();
            var film = new BinaryWriter(stream);
            int tracks = sounds == null ? 0 : 1;
            int at = 44 + 12 * tracks + 4 * (frames.Count + 1);
            film.Write(new[] { 'B', 'I', 'K', 'i' });
            film.Write(0); // the size, patched below
            film.Write(frames.Count);
            film.Write(0);
            film.Write(frames.Count);
            film.Write(width);
            film.Write(height);
            film.Write(15);
            film.Write(1);
            film.Write(0);
            film.Write(tracks);
            if (tracks > 0)
            {
                film.Write(0);
                film.Write((ushort)22050);
                film.Write((ushort)0x4000);
                film.Write(7);
            }
            foreach (byte[] frame in frames)
            {
                film.Write(at | 1);
                at += frame.Length;
            }
            film.Write(at);
            foreach (byte[] frame in frames) film.Write(frame);
            stream.Position = 4;
            film.Write((int)stream.Length - 8);
            return stream.ToArray();
        }

        [Test]
        public void ABlockIsFilledAndThenKept()
        {
            using var film = new BinkFile(new MemoryStream(Film(null, new[]
            {
                Picture(new[] { 0x52, 0xEB }, 0xF0, 0x5A),
                Picture(new[] { -1, 0x10 }, -1, 0x80),
            })));
            Assert.AreEqual((16, 8, 2, 15.0), (film.Width, film.Height, film.FrameCount, film.FramesPerSecond));

            var video = new BinkVideo(film.Width, film.Height);
            film.Read(0);
            video.Decode(film.Data, film.Picture);
            Assert.AreEqual((0x52, 0xEB), ((int)video.Row(0, 7)[7], (int)video.Row(0, 7)[8]));
            Assert.AreEqual((0x5A, 0xF0), ((int)video.Row(1, 0)[0], (int)video.Row(2, 0)[0]), "the second colour comes first in the stream");

            film.Read(1);
            video.Decode(film.Data, film.Picture);
            Assert.AreEqual((0x52, 0x10), ((int)video.Row(0, 0)[0], (int)video.Row(0, 0)[15]));
            Assert.AreEqual((0x80, 0xF0), ((int)video.Row(1, 0)[0], (int)video.Row(2, 0)[0]));
        }

        [Test]
        public void ColoursAreThoseOfTelevision()
        {
            var video = new BinkVideo(16, 8);
            var pixels = new byte[16 * 8 * 4];
            (int[] light, int blue, int red, int[] left, int[] right)[] cases =
            {
                (new[] { 16, 235 }, 128, 128, new[] { 0, 0, 0 }, new[] { 255, 255, 255 }),
                (new[] { 0x51, 0x51 }, 0x5A, 0xF0, new[] { 254, 0, 0 }, new[] { 254, 0, 0 }), // full red is 81, 90, 240
            };
            foreach ((int[] light, int blue, int red, int[] left, int[] right) in cases)
            {
                byte[] picture = Picture(light, red, blue);
                using var film = new BinkFile(new MemoryStream(Film(null, new[] { picture })));
                film.Read(0);
                video.Decode(film.Data, film.Picture);
                video.ToRgba(pixels);
                Assert.AreEqual(left, new int[] { pixels[0], pixels[1], pixels[2] });
                Assert.AreEqual(right, new int[] { pixels[60], pixels[61], pixels[62] });
                Assert.AreEqual(255, pixels[3]);
            }
        }

        // 1024 samples a block at 22050 Hz, of which 64 run into the next one. Only the constant part is set.
        private static byte[] Sound(int blocks)
        {
            var bits = new BitWriter().Write(0, 32);
            for (int block = 0; block < blocks; block++)
            {
                bits.Write(23, 5).Write(16384 * 32, 23).Write(0, 1); // 2^19 of 2^23, times 2^23: 524288
                bits.Write(0, 29);
                for (int band = 0; band < 23; band++) bits.Write(0, 8);
                for (int at = 2; at < 1024;)
                {
                    int left = 1024 - at;
                    if (left > 8) bits.Write(1, 1).Write(15, 4); // 64 groups of eight
                    else bits.Write(0, 1);
                    at += left > 8 ? 512 : 8;
                    bits.Write(0, 4);
                }
                bits.Align();
            }
            return bits.ToArray();
        }

        [Test]
        public void SoundIsReadToItsEndAndThenSilent()
        {
            byte[] picture = Picture(new[] { 1, 1 }, 1, 1);
            using var sound = BinkSound.Open(new MemoryStream(Film(new[] { Sound(1), Sound(2) }, new[] { picture, picture })), 7);
            Assert.AreEqual((22050, 1), (sound.SampleRate, sound.Channels));
            var samples = new float[3 * 960 + 100];
            sound.Read(samples);
            // half of the constant part times 2 / (sqrt(1024) * 32768)
            Assert.AreEqual(0.5f, samples[0], 1e-4f);
            Assert.AreEqual(0.5f, samples[960], 1e-4f, "neighbouring blocks run into each other without a dent");
            Assert.AreEqual(0.5f, samples[3 * 960 - 1], 1e-4f);
            Assert.AreEqual(0f, samples[3 * 960]);
            sound.Dispose();
            sound.Read(samples);
            Assert.AreEqual(0f, samples[0]);
        }

        [Test]
        public void PicturesFollowTheTime()
        {
            var pictures = new List<byte[]>();
            for (int i = 0; i < 20; i++) pictures.Add(Picture(new[] { 16 + i * 10, 16 }, 128, 128));
            using var film = new BinkPictures(new MemoryStream(Film(null, pictures.ToArray())));
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => film.IsReady, 5000));
            Assert.AreEqual(0, film.Take(0)[0]);
            Assert.IsNull(film.Take(0.05), "still the first one");
            Assert.AreEqual((int)Math.Round(10 * 255 / 219.0), film.Take(0.07)[0], 1);
            byte[] last = null;
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() =>
            {
                last = film.Take(100) ?? last;
                return last != null && last[0] > 215;
            }, 5000), "a late caller gets the last picture");
            Assert.IsNull(film.Error);
        }

        [Test]
        public void ABrokenFilmIsRefused()
        {
            Assert.Throws<InvalidDataException>(() => _ = new BinkFile(new MemoryStream(new byte[64])));
            byte[] film = Film(null, new[] { Picture(new[] { 1, 2 }, 3, 4) });
            Array.Resize(ref film, film.Length - 40);
            using var pictures = new BinkPictures(new MemoryStream(film));
            Assert.IsTrue(System.Threading.SpinWait.SpinUntil(() => pictures.Error != null, 5000));
        }
    }
}
