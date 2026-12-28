using System;

namespace Arcanum.Formats.Video
{
    /// <summary>
    /// The sound of a Bink film, the variant with a real Fourier transform. A block holds the spectrum of 2048
    /// samples of each channel at 44.1 kHz, the channels one after another sample by sample as if they were one of
    /// twice the rate; the ends of neighbouring blocks run into each other for a sixteenth of the length.
    /// </summary>
    public sealed class BinkAudio
    {
        private const int StepCount = 96;
        private const double StepExponent = 0.15289164787221953823;

        // Zwicker's critical bands, in hertz.
        private static readonly int[] BandEdges =
        {
            100, 200, 300, 400, 510, 630, 770, 920, 1080, 1270, 1480, 1720, 2000, 2320, 2700, 3150, 3700, 4400, 5300, 6400, 7700, 9500,
            12000, 15500, 24500,
        };

        private static readonly byte[] RunLengths = { 2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 14, 15, 16, 32, 64 };

        private readonly BinkBits _bits = new BinkBits();
        private readonly int _length, _overlap;
        private readonly float _scale;
        private readonly float[] _steps = new float[StepCount];
        private readonly int[] _bands; // the first coefficient of each
        private readonly float[] _bandSteps;
        private readonly float[] _spectrum;
        private readonly float[] _tail;
        private readonly double[] _real, _imaginary, _cosine, _sine;
        private readonly int[] _reversed;
        private bool _hasTail;

        /// <summary>The most samples, of all channels together, that a block gives.</summary>
        public int BlockSize => _length - _overlap;

        public BinkAudio(BinkFile.SoundTrack track)
        {
            if (track.IsCosine) throw new NotSupportedException("The cosine variant of Bink sound.");
            int bits = track.SampleRate < 22050 ? 9 : track.SampleRate < 44100 ? 10 : 11;
            if (track.Channels == 2) bits++;
            _length = 1 << bits;
            _overlap = _length / 16;
            _scale = (float)(2.0 / (Math.Sqrt(_length) * 32768.0));
            for (int i = 0; i < StepCount; i++) _steps[i] = (float)(Math.Exp(i * StepExponent) * _scale);

            int half = (track.SampleRate * track.Channels + 1) / 2;
            int bands = 1;
            while (bands < BandEdges.Length && half > BandEdges[bands - 1]) bands++;
            _bands = new int[bands + 1];
            _bands[0] = 2;
            for (int i = 1; i < bands; i++) _bands[i] = (int)((long)BandEdges[i - 1] * _length / half) & ~1;
            _bands[bands] = _length;

            _bandSteps = new float[bands];
            _spectrum = new float[_length];
            _tail = new float[_overlap];
            _real = new double[_length];
            _imaginary = new double[_length];
            _cosine = new double[_length / 2];
            _sine = new double[_length / 2];
            for (int i = 0; i < _length / 2; i++)
            {
                _cosine[i] = Math.Cos(2 * Math.PI * i / _length);
                _sine[i] = Math.Sin(2 * Math.PI * i / _length);
            }
            _reversed = new int[_length];
            for (int i = 1; i < _length; i++) _reversed[i] = _reversed[i >> 1] >> 1 | (i & 1) << (bits - 1);
        }

        /// <summary>Forgets the block before, for a new start of the film.</summary>
        public void Reset() => _hasTail = false;

        /// <summary>Gives the samples of a packet, -1..1, to <paramref name="take"/>: a buffer and how many of it count.</summary>
        public void Decode(byte[] data, BinkFile.Packet packet, Action<float[], int> take)
        {
            if (packet.Length < 8) return;
            _bits.Open(data, packet.Offset, packet.Length);
            _bits.Skip(32); // how many bytes it comes to
            while (!_bits.IsAtEnd)
            {
                ReadSpectrum();
                Transform();
                JoinBlocks();
                take(_spectrum, BlockSize);
                _bits.Align();
            }
        }

        private void ReadSpectrum()
        {
            _spectrum[0] = ReadFloat() * _scale;
            _spectrum[1] = ReadFloat() * _scale;
            for (int i = 0; i < _bandSteps.Length; i++) _bandSteps[i] = _steps[Math.Min(_bits.Read(8), StepCount - 1)];

            int band = 0;
            for (int at = 2; at < _length;)
            {
                int end = Math.Min(at + 8 * (_bits.ReadFlag() ? RunLengths[_bits.Read(4)] : 1), _length);
                int width = _bits.Read(4);
                for (; at < end; at++)
                {
                    while (band + 1 < _bandSteps.Length && _bands[band + 1] <= at) band++;
                    _spectrum[at] = width == 0 ? 0f : _bits.ReadSign(_bits.Read(width)) * _bandSteps[band];
                }
            }
        }

        private float ReadFloat()
        {
            int exponent = _bits.Read(5);
            double value = _bits.Read(23) * Math.Pow(2, exponent - 23);
            return (float)(_bits.ReadFlag() ? -value : value);
        }

        // The values come as the constant part, the highest frequency, then pairs of a cosine and a sine.
        private void Transform()
        {
            Array.Clear(_real, 0, _length);
            Array.Clear(_imaginary, 0, _length);
            _real[0] = _spectrum[0] * 0.5;
            _real[_reversed[_length / 2]] = _spectrum[1] * 0.5;
            for (int i = 1; i < _length / 2; i++)
            {
                _real[_reversed[i]] = _spectrum[2 * i];
                _imaginary[_reversed[i]] = _spectrum[2 * i + 1];
            }

            for (int half = 1; half < _length; half *= 2)
            {
                int turn = _length / (2 * half);
                for (int start = 0; start < _length; start += 2 * half)
                    for (int i = 0; i < half; i++)
                    {
                        int a = start + i, b = a + half;
                        double c = _cosine[i * turn], s = -_sine[i * turn];
                        double real = _real[b] * c - _imaginary[b] * s, imaginary = _real[b] * s + _imaginary[b] * c;
                        _real[b] = _real[a] - real;
                        _imaginary[b] = _imaginary[a] - imaginary;
                        _real[a] += real;
                        _imaginary[a] += imaginary;
                    }
            }
            for (int i = 0; i < _length; i++) _spectrum[i] = (float)_real[i];
        }

        private void JoinBlocks()
        {
            if (_hasTail)
                for (int i = 0; i < _overlap; i++)
                    _spectrum[i] = (_tail[i] * (_overlap - i) + _spectrum[i] * i) / _overlap;
            Array.Copy(_spectrum, _length - _overlap, _tail, 0, _overlap);
            _hasTail = true;
        }
    }
}
