using System;
using System.IO;

namespace Arcanum.Formats.Video
{
    /// <summary>
    /// A Bink film (<c>movies/*.bik</c>, signature <c>BIKi</c>): the header, the table of frames and the packets of
    /// one frame — first the sound of every track, then the picture. Not safe for two threads: the reader of the
    /// sound opens the film for itself.
    /// </summary>
    public sealed class BinkFile : IDisposable
    {
        public readonly struct SoundTrack
        {
            /// <summary>What <c>BinkSetSoundTrack</c> asks for.</summary>
            public readonly int Id;

            public readonly int SampleRate, Channels;

            /// <summary>The variant with a cosine transform; the shipped films have the other one.</summary>
            public readonly bool IsCosine;

            internal SoundTrack(int id, int sampleRate, int flags)
            {
                Id = id;
                SampleRate = sampleRate;
                Channels = (flags & 0x2000) != 0 ? 2 : 1;
                IsCosine = (flags & 0x1000) != 0;
            }
        }

        /// <summary>A part of <see cref="Data"/>.</summary>
        public readonly struct Packet
        {
            public readonly int Offset, Length;

            internal Packet(int offset, int length)
            {
                Offset = offset;
                Length = length;
            }
        }

        private const int Padding = 4; // the bit reader looks ahead
        private const uint AlphaFlag = 0x00100000, GreyFlag = 0x00020000;

        private readonly BinaryReader _reader;
        private readonly long[] _frames; // where each begins, and the end of the last

        public readonly int Width, Height, FrameCount;
        public readonly double FramesPerSecond;
        public readonly SoundTrack[] SoundTracks;

        /// <summary>The bytes of the frame read last.</summary>
        public byte[] Data { get; private set; } = Array.Empty<byte>();

        /// <summary>The sound of each track in that frame; empty when it has none.</summary>
        public Packet[] Sound { get; }

        public Packet Picture { get; private set; }

        public double Seconds => FrameCount / FramesPerSecond;

        public BinkFile(Stream stream)
        {
            _reader = new BinaryReader(stream);
            string signature = new string(_reader.ReadChars(4));
            if (signature != "BIKi") throw new InvalidDataException($"Not a film of the game's kind: '{signature}'.");
            long size = _reader.ReadUInt32() + 8L;
            FrameCount = _reader.ReadInt32();
            _reader.ReadInt32(); // the largest frame
            _reader.ReadInt32(); // the frames once more
            Width = _reader.ReadInt32();
            Height = _reader.ReadInt32();
            double rate = _reader.ReadUInt32();
            FramesPerSecond = rate / _reader.ReadUInt32();
            uint flags = _reader.ReadUInt32();
            if ((flags & (AlphaFlag | GreyFlag)) != 0) throw new NotSupportedException("A Bink film without colours or with transparency.");

            int tracks = _reader.ReadInt32();
            if (FrameCount <= 0 || Width <= 0 || Height <= 0 || tracks < 0 || tracks > 256) throw new InvalidDataException("A broken Bink header.");
            stream.Seek(4 * tracks, SeekOrigin.Current); // the most each track needs
            var formats = new uint[tracks];
            for (int i = 0; i < tracks; i++) formats[i] = _reader.ReadUInt32();
            SoundTracks = new SoundTrack[tracks];
            Sound = new Packet[tracks];
            for (int i = 0; i < tracks; i++)
                SoundTracks[i] = new SoundTrack(_reader.ReadInt32(), (int)(formats[i] & 0xFFFF), (int)(formats[i] >> 16));

            _frames = new long[FrameCount + 1];
            for (int i = 0; i < FrameCount; i++) _frames[i] = _reader.ReadUInt32() & ~1u; // the lowest bit marks a key frame
            _frames[FrameCount] = Math.Min(size, stream.Length);
        }

        /// <summary>The track with the number, or the first.</summary>
        public int IndexOfTrack(int id)
        {
            for (int i = 0; i < SoundTracks.Length; i++)
                if (SoundTracks[i].Id == id) return i;
            return SoundTracks.Length > 0 ? 0 : -1;
        }

        /// <summary>Reads the packets of a frame.</summary>
        public void Read(int frame)
        {
            int length = checked((int)(_frames[frame + 1] - _frames[frame]));
            if (Data.Length < length + Padding) Data = new byte[length + length / 4 + Padding];
            _reader.BaseStream.Position = _frames[frame];
            for (int read = 0; read < length;)
            {
                int count = _reader.Read(Data, read, length - read);
                if (count == 0) throw new EndOfStreamException("A Bink film ends too early.");
                read += count;
            }
            Array.Clear(Data, length, Padding);

            int at = 0;
            for (int i = 0; i < Sound.Length; i++)
            {
                int bytes = BitConverter.ToInt32(Data, at);
                at += 4;
                if (bytes < 0 || at + bytes > length) throw new InvalidDataException("A broken Bink frame.");
                Sound[i] = new Packet(at, bytes);
                at += bytes;
            }
            Picture = new Packet(at, length - at);
        }

        public void Dispose() => _reader.Dispose();
    }
}
