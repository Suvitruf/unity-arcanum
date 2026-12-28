using System.IO;

namespace Arcanum.Formats.Video
{
    /// <summary>The bits of a Bink packet, the lowest of a byte first.</summary>
    internal sealed class BinkBits
    {
        private byte[] _data;
        private int _start, _position, _end; // in bits

        public bool IsAtEnd => _position >= _end;

        /// <summary><paramref name="data"/> must go on for four bytes after the packet.</summary>
        public void Open(byte[] data, int offset, int length)
        {
            _data = data;
            _start = _position = offset * 8;
            _end = _start + length * 8;
        }

        /// <summary>The next <paramref name="count"/> bits, 25 at most.</summary>
        public int Read(int count)
        {
            int value = Peek() & ((1 << count) - 1);
            Skip(count);
            return value;
        }

        public bool ReadFlag() => Read(1) != 0;

        /// <summary>The value with the sign that follows it, unless it is zero.</summary>
        public int ReadSign(int value) => value != 0 && ReadFlag() ? -value : value;

        /// <summary>At least the next 25 bits, not taken.</summary>
        public int Peek()
        {
            int at = _position >> 3;
            uint bits = _data[at] | (uint)_data[at + 1] << 8 | (uint)_data[at + 2] << 16 | (uint)_data[at + 3] << 24;
            return (int)(bits >> (_position & 7));
        }

        public void Skip(int count)
        {
            _position += count;
            if (_position > _end) throw new InvalidDataException("A Bink packet ends too early.");
        }

        /// <summary>On to the next multiple of 32 bits from the start of the packet.</summary>
        public void Align()
        {
            int over = (_position - _start) & 31;
            if (over != 0) _position = System.Math.Min(_position + 32 - over, _end);
        }
    }
}
