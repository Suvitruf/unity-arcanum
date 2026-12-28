using System;
using System.IO;

namespace Arcanum.Formats.Video
{
    /// <summary>
    /// The picture of a Bink film: brightness and two colour planes of half the size, each coded in blocks of 8×8
    /// pixels that are copied from the frame before, moved, filled, drawn along a path or transformed. The values
    /// the blocks need come in nine streams, topped up at the start of every row of blocks.
    /// </summary>
    public sealed class BinkVideo
    {
        private enum Block
        {
            Same,
            Doubled, // 16×16 pixels out of a block of the kind the second stream names
            Moved,
            Runs,
            MovedWithResidue,
            Intra,
            Fill,
            MovedWithTransform,
            TwoColours,
            Raw,
        }

        private sealed class Plane
        {
            public readonly int Width, Height; // whole blocks, an even number of them: a doubled one may stand out
            public readonly byte[] Pixels;

            public Plane(int width, int height)
            {
                Width = width;
                Height = height;
                Pixels = new byte[width * height];
            }
        }

        // A stream of values. Nothing is added while there are any left, so one filling is all it has to hold.
        private sealed class Values
        {
            public readonly CodeTree Tree = new CodeTree();
            private short[] _items = Array.Empty<short>();
            private int _next, _count;
            private int _countBits;
            private bool _isOver;

            public void Begin(int most)
            {
                _countBits = 1;
                while (1 << _countBits <= most + 511) _countBits++;
                if (_items.Length < 1 << _countBits) _items = new short[1 << _countBits];
                _next = _count = 0;
                _isOver = false;
            }

            /// <summary>The room for the values that come now, or an empty one.</summary>
            public Span<short> Fill(BinkBits bits)
            {
                if (_isOver || _next < _count) return default;
                _next = 0;
                _count = bits.Read(_countBits);
                _isOver = _count == 0;
                return new Span<short>(_items, 0, _count);
            }

            public int Next()
            {
                if (_next >= _count) throw new InvalidDataException("A Bink frame runs out of values.");
                return _items[_next++];
            }
        }

        // One of the sixteen code trees with the sixteen values given to its leaves.
        private sealed class CodeTree
        {
            private readonly byte[] _values = new byte[16], _merged = new byte[16];
            private byte[] _codes;

            public void Read(BinkBits bits)
            {
                int tree = bits.Read(4);
                _codes = BinkTables.Codes[tree];
                for (int i = 0; i < 16; i++) _values[i] = (byte)i;
                if (tree == 0) return;

                if (bits.ReadFlag())
                {
                    // The first of them are named, the others follow in their order.
                    int named = bits.Read(3) + 1, used = 0;
                    for (int i = 0; i < named; i++)
                    {
                        _values[i] = (byte)bits.Read(4);
                        used |= 1 << _values[i];
                    }
                    for (int value = 0; value < 16 && named < 16; value++)
                        if ((used & 1 << value) == 0)
                            _values[named++] = (byte)value;
                    return;
                }

                // Merged from pairs, fours, eights: a bit says from which half the next one is.
                int rounds = bits.Read(2) + 1;
                for (int size = 1; rounds > 0; rounds--, size *= 2)
                {
                    for (int start = 0; start < 16; start += 2 * size)
                    {
                        int left = start, right = start + size, to = start;
                        while (left < start + size && right < start + 2 * size) _merged[to++] = _values[bits.ReadFlag() ? right++ : left++];
                        while (left < start + size) _merged[to++] = _values[left++];
                        while (right < start + 2 * size) _merged[to++] = _values[right++];
                    }
                    Array.Copy(_merged, _values, 16);
                }
            }

            public int Next(BinkBits bits)
            {
                int code = _codes[bits.Peek() & 127];
                bits.Skip(code >> 4);
                return _values[code & 15];
            }
        }

        private readonly BinkBits _bits = new BinkBits();
        private readonly Values _kinds = new Values(), _doubledKinds = new Values(), _colours = new Values(), _masks = new Values();
        private readonly Values _movesX = new Values(), _movesY = new Values(), _intraDc = new Values(), _interDc = new Values(), _runs = new Values();
        private readonly CodeTree[] _highColours = new CodeTree[16];
        private readonly BinkCoefficients _coefficients;
        private readonly byte[] _small = new byte[64]; // a block before it is doubled
        private readonly int[] _block = new int[64];
        private int _highColour;
        private Plane[] _shown, _before; // brightness, then the two colours

        public readonly int Width, Height;

        public BinkVideo(int width, int height)
        {
            Width = width;
            Height = height;
            _coefficients = new BinkCoefficients(_bits);
            for (int i = 0; i < 16; i++) _highColours[i] = new CodeTree();
            _shown = Planes();
            _before = Planes();
        }

        private Plane[] Planes()
        {
            int width = (Width + 15) / 16 * 8, height = (Height + 15) / 16 * 8;
            return new[] { new Plane(2 * width, 2 * height), new Plane((width + 15) & ~15, (height + 15) & ~15), new Plane((width + 15) & ~15, (height + 15) & ~15) };
        }

        /// <summary>Decodes the picture of the next frame; the frames must come in their order.</summary>
        public void Decode(byte[] data, BinkFile.Packet packet)
        {
            (_shown, _before) = (_before, _shown);
            _bits.Open(data, packet.Offset, packet.Length);
            _bits.Skip(32);
            DecodePlane(0, (Width + 7) / 8, (Height + 7) / 8, Width);
            DecodePlane(2, (Width + 15) / 16, (Height + 15) / 16, Width / 2); // the second colour first
            DecodePlane(1, (Width + 15) / 16, (Height + 15) / 16, Width / 2);
        }

        private void DecodePlane(int index, int across, int down, int width)
        {
            if (_bits.IsAtEnd)
            {
                Array.Copy(_before[index].Pixels, _shown[index].Pixels, _shown[index].Pixels.Length);
                return;
            }

            Plane plane = _shown[index], before = _before[index];
            BeginStreams(across, (Math.Max(width, 8) + 7) & ~7);
            for (int y = 0; y < down; y++)
            {
                FillStreams();
                for (int x = 0; x < across; x++)
                {
                    int at = 8 * (y * plane.Width + x);
                    var kind = (Block)_kinds.Next();
                    if (kind == Block.Doubled)
                    {
                        // On an odd row or column it is a part of one that is there already.
                        if (((x | y) & 1) == 0) DrawDoubled(plane, at);
                        x++;
                    }
                    else DrawBlock(kind, plane, before, at);
                }
            }
            _bits.Align();
        }

        private void BeginStreams(int across, int width)
        {
            _kinds.Begin(width / 8);
            _doubledKinds.Begin(width / 16);
            _colours.Begin(across * 64);
            _masks.Begin(across * 8);
            _movesX.Begin(width / 8);
            _movesY.Begin(width / 8);
            _intraDc.Begin(width / 8);
            _interDc.Begin(width / 8);
            _runs.Begin(across * 48);

            _kinds.Tree.Read(_bits);
            _doubledKinds.Tree.Read(_bits);
            foreach (CodeTree tree in _highColours) tree.Read(_bits);
            _highColour = 0;
            _colours.Tree.Read(_bits);
            _masks.Tree.Read(_bits);
            _movesX.Tree.Read(_bits);
            _movesY.Tree.Read(_bits);
            _runs.Tree.Read(_bits);
        }

        private void FillStreams()
        {
            FillKinds(_kinds);
            FillKinds(_doubledKinds);
            FillColours();
            foreach (ref short mask in _masks.Fill(_bits)) mask = (short)(_masks.Tree.Next(_bits) | _masks.Tree.Next(_bits) << 4);
            FillMoves(_movesX);
            FillMoves(_movesY);
            FillConstants(_intraDc, false);
            FillConstants(_interDc, true);
            FillRuns();
        }

        private void FillKinds(Values stream)
        {
            Span<short> items = stream.Fill(_bits);
            if (items.Length == 0) return;
            if (_bits.ReadFlag())
            {
                items.Fill((short)_bits.Read(4));
                return;
            }

            short last = 0;
            for (int i = 0; i < items.Length;)
            {
                int value = stream.Tree.Next(_bits);
                int count = 1;
                if (value < 12) last = (short)value;
                else count = value == 15 ? 32 : 4 * (value - 11); // the last one again
                items.Slice(i, count).Fill(last);
                i += count;
            }
        }

        private void FillColours()
        {
            Span<short> items = _colours.Fill(_bits);
            if (items.Length == 0) return;
            if (_bits.ReadFlag()) items.Fill(ReadColour());
            else
                foreach (ref short item in items)
                    item = ReadColour();
        }

        // The tree of the upper half depends on the upper half before.
        private short ReadColour()
        {
            _highColour = _highColours[_highColour].Next(_bits);
            return (short)(_highColour << 4 | _colours.Tree.Next(_bits));
        }

        private void FillMoves(Values stream)
        {
            Span<short> items = stream.Fill(_bits);
            if (items.Length == 0) return;
            if (_bits.ReadFlag()) items.Fill((short)_bits.ReadSign(_bits.Read(4)));
            else
                foreach (ref short item in items)
                    item = (short)_bits.ReadSign(stream.Tree.Next(_bits));
        }

        private void FillRuns()
        {
            Span<short> items = _runs.Fill(_bits);
            if (items.Length == 0) return;
            if (_bits.ReadFlag()) items.Fill((short)_bits.Read(4));
            else
                foreach (ref short item in items)
                    item = (short)_runs.Tree.Next(_bits);
        }

        // The constant parts of transformed blocks: the first as it is, the others as steps in groups of eight.
        private void FillConstants(Values stream, bool isSigned)
        {
            Span<short> items = stream.Fill(_bits);
            if (items.Length == 0) return;
            int value = isSigned ? _bits.ReadSign(_bits.Read(10)) : _bits.Read(11);
            items[0] = (short)value;
            for (int start = 1; start < items.Length; start += 8)
            {
                int width = _bits.Read(4);
                for (int i = start; i < Math.Min(start + 8, items.Length); i++)
                {
                    if (width > 0) value += _bits.ReadSign(_bits.Read(width));
                    items[i] = (short)value;
                }
            }
        }

        private void DrawBlock(Block kind, Plane plane, Plane before, int at)
        {
            byte[] pixels = plane.Pixels;
            int stride = plane.Width;
            switch (kind)
            {
                case Block.Same:
                    Copy(before.Pixels, at, pixels, at, stride);
                    break;
                case Block.Moved:
                    Move(before, pixels, at, stride);
                    break;
                case Block.MovedWithResidue:
                    Move(before, pixels, at, stride);
                    _coefficients.ReadResidue(_block);
                    Add(pixels, at, stride);
                    break;
                case Block.MovedWithTransform:
                    Move(before, pixels, at, stride);
                    _coefficients.ReadTransformed(_block, _interDc.Next(), BinkTables.InterQuantizer);
                    Add(pixels, at, stride);
                    break;
                default:
                    DrawAlone(kind, pixels, at, stride);
                    break;
            }
        }

        private void DrawDoubled(Plane plane, int at)
        {
            DrawAlone((Block)_doubledKinds.Next(), _small, 0, 8);
            byte[] pixels = plane.Pixels;
            for (int y = 0; y < 16; y++, at += plane.Width)
                for (int x = 0; x < 16; x++)
                    pixels[at + x] = _small[y / 2 * 8 + x / 2];
        }

        // The kinds that need no frame before.
        private void DrawAlone(Block kind, byte[] pixels, int at, int stride)
        {
            switch (kind)
            {
                case Block.Runs:
                    DrawRuns(pixels, at, stride);
                    break;
                case Block.Intra:
                    _coefficients.ReadTransformed(_block, _intraDc.Next(), BinkTables.IntraQuantizer);
                    for (int i = 0; i < 64; i++) pixels[at + (i >> 3) * stride + (i & 7)] = (byte)_block[i];
                    break;
                case Block.Fill:
                    byte colour = (byte)_colours.Next();
                    for (int y = 0; y < 8; y++) pixels.AsSpan(at + y * stride, 8).Fill(colour);
                    break;
                case Block.TwoColours:
                    byte first = (byte)_colours.Next(), second = (byte)_colours.Next();
                    for (int y = 0; y < 8; y++)
                    {
                        int mask = _masks.Next();
                        for (int x = 0; x < 8; x++) pixels[at + y * stride + x] = (mask >> x & 1) != 0 ? second : first;
                    }
                    break;
                case Block.Raw:
                    for (int i = 0; i < 64; i++) pixels[at + (i >> 3) * stride + (i & 7)] = (byte)_colours.Next();
                    break;
                default:
                    throw new InvalidDataException($"A Bink block of the kind {kind}.");
            }
        }

        // Runs of one colour or of single pixels along one of sixteen paths; the last pixel alone has no run.
        private void DrawRuns(byte[] pixels, int at, int stride)
        {
            byte[] path = BinkTables.FillPaths[_bits.Read(4)];
            int done = 0;
            while (done < 63)
            {
                int end = done + _runs.Next() + 1;
                if (end > 64) throw new InvalidDataException("A Bink run leaves its block.");
                bool isOneColour = _bits.ReadFlag();
                byte colour = isOneColour ? (byte)_colours.Next() : (byte)0;
                for (; done < end; done++)
                    pixels[at + (path[done] >> 3) * stride + (path[done] & 7)] = isOneColour ? colour : (byte)_colours.Next();
            }
            if (done == 63) pixels[at + (path[63] >> 3) * stride + (path[63] & 7)] = (byte)_colours.Next();
        }

        private void Move(Plane before, byte[] pixels, int at, int stride)
        {
            int x = _movesX.Next(), y = _movesY.Next();
            int from = at + y * stride + x;
            if (from < 0 || from + 7 * stride + 8 > before.Pixels.Length) throw new InvalidDataException("A Bink block is moved out of the picture.");
            Copy(before.Pixels, from, pixels, at, stride);
        }

        private static void Copy(byte[] source, int from, byte[] target, int to, int stride)
        {
            for (int y = 0; y < 8; y++, from += stride, to += stride) Buffer.BlockCopy(source, from, target, to, 8);
        }

        private void Add(byte[] pixels, int at, int stride)
        {
            for (int i = 0; i < 64; i++) pixels[at + (i >> 3) * stride + (i & 7)] += (byte)_block[i];
        }

        /// <summary>A row of a plane as it was coded: 0 the brightness, 1 and 2 the colours of half the size.</summary>
        public ReadOnlySpan<byte> Row(int plane, int y)
            => new ReadOnlySpan<byte>(_shown[plane].Pixels, y * _shown[plane].Width, plane == 0 ? Width : Width / 2);

        /// <summary>The picture in red, green, blue and full opacity, the top row first. The levels are those of
        /// television: 16 is black, 235 white.</summary>
        public void ToRgba(byte[] target)
        {
            byte[] light = _shown[0].Pixels, blue = _shown[1].Pixels, red = _shown[2].Pixels;
            for (int y = 0, to = 0; y < Height; y++)
            {
                int row = y * _shown[0].Width, colourRow = y / 2 * _shown[1].Width;
                for (int x = 0; x < Width; x++, to += 4)
                {
                    // ITU-R BT.601 in 16.16.
                    int l = 76309 * (light[row + x] - 16) + 32768, b = blue[colourRow + x / 2] - 128, r = red[colourRow + x / 2] - 128;
                    target[to] = Level(l + 104597 * r);
                    target[to + 1] = Level(l - 53279 * r - 25675 * b);
                    target[to + 2] = Level(l + 132201 * b);
                    target[to + 3] = 255;
                }
            }
        }

        private static byte Level(int value) => value < 0 ? (byte)0 : value >= 256 << 16 ? (byte)255 : (byte)(value >> 16);
    }
}
