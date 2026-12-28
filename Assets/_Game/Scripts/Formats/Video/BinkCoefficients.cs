using System;

namespace Arcanum.Formats.Video
{
    /// <summary>
    /// The 64 values of a transformed or corrected block. They are sent from the highest bit down: in every round
    /// the stream says which groups of the block have a value that begins with this bit, and a group is taken apart
    /// only then — a third of the block into five parts of four values, and those into single ones.
    /// </summary>
    internal sealed class BinkCoefficients
    {
        private enum Group
        {
            None,
            Third, // twenty values: the first four, and what is left waits as…
            Rest,  // …four groups of four
            Four,
            Single,
        }

        private const int Middle = 64, RoomSize = 128;

        private readonly BinkBits _bits;
        private readonly Group[] _groups = new Group[RoomSize]; // the list grows at both ends
        private readonly int[] _places = new int[RoomSize];
        private readonly int[] _found = new int[64];
        private int _first, _end, _foundCount;

        public BinkCoefficients(BinkBits bits) => _bits = bits;

        /// <summary>A block in the frequencies, turned back into pixels or differences of pixels.</summary>
        public void ReadTransformed(int[] block, int constant, int[][] quantizers)
        {
            Begin(block);
            for (int place = 1; place < 4; place++) Append(Group.Single, place);
            for (int bit = _bits.Read(4) - 1; bit >= 0; bit--) Walk(block, bit, false, 0);

            int[] quantizer = quantizers[_bits.Read(4)];
            block[0] = constant * quantizer[0] >> 11;
            for (int i = 0; i < _foundCount; i++) block[_found[i]] = block[_found[i]] * quantizer[_found[i]] >> 11;
            Transform(block);
        }

        /// <summary>Differences of single pixels, as many as the stream allows for.</summary>
        public void ReadResidue(int[] block)
        {
            Begin(block);
            Append(Group.Four, 0);
            int left = _bits.Read(7);
            for (int bit = _bits.Read(3); bit >= 0; bit--)
            {
                for (int i = 0; i < _foundCount; i++)
                {
                    if (!_bits.ReadFlag()) continue;
                    block[_found[i]] += block[_found[i]] < 0 ? -(1 << bit) : 1 << bit;
                    if (--left < 0) return;
                }
                left = Walk(block, bit, true, left);
                if (left < 0) return;
            }
        }

        private void Begin(int[] block)
        {
            Array.Clear(block, 0, 64);
            _foundCount = 0;
            _first = _end = Middle;
            Append(Group.Third, 4);
            Append(Group.Third, 24);
            Append(Group.Third, 44);
        }

        private void Append(Group group, int place)
        {
            _groups[_end] = group;
            _places[_end++] = place;
        }

        // One round. What is put before the list waits for the next one, what is put behind it is asked in this one.
        private int Walk(int[] block, int bit, bool isResidue, int left)
        {
            for (int at = _first; at < _end;)
            {
                Group group = _groups[at];
                if (group == Group.None || !_bits.ReadFlag())
                {
                    at++;
                    continue;
                }

                int place = _places[at];
                switch (group)
                {
                    case Group.Rest:
                        _groups[at] = Group.Four; // asked once more, for itself
                        for (int i = 1; i < 4; i++) Append(Group.Four, place + 4 * i);
                        break;
                    case Group.Single:
                        _groups[at++] = Group.None;
                        Find(block, place, bit, isResidue);
                        if (--left < 0 && isResidue) return left;
                        break;
                    default:
                        if (group == Group.Third)
                        {
                            _groups[at] = Group.Rest;
                            _places[at] = place + 4;
                        }
                        else _groups[at++] = Group.None;
                        for (int i = 0; i < 4; i++, place++)
                        {
                            if (_bits.ReadFlag())
                            {
                                _groups[--_first] = Group.Single;
                                _places[_first] = place;
                                continue;
                            }
                            Find(block, place, bit, isResidue);
                            if (--left < 0 && isResidue) return left;
                        }
                        break;
                }
            }
            return left;
        }

        // In a transformed block the lower bits follow at once, in a residue they come in later rounds.
        private void Find(int[] block, int place, int bit, bool isResidue)
        {
            int at = BinkTables.CoefficientOrder[place];
            _found[_foundCount++] = at;
            int value = 1 << bit;
            if (!isResidue && bit > 0) value |= _bits.Read(bit);
            block[at] = _bits.ReadSign(value);
        }

        private static void Transform(int[] block)
        {
            for (int x = 0; x < 8; x++) TransformLine(block, x, 8);
            for (int y = 0; y < 64; y += 8)
            {
                TransformLine(block, y, 1);
                for (int x = y; x < y + 8; x++) block[x] = block[x] + 127 >> 8;
            }
        }

        // The inverse cosine transform of Arai, Agui and Nakajima, in fixed point.
        private static void TransformLine(int[] block, int at, int step)
        {
            const int root2 = 2896, c2 = 2217, c4 = 3784, c6 = -5352; // in 1/2048
            int v0 = block[at], v1 = block[at + step], v2 = block[at + 2 * step], v3 = block[at + 3 * step];
            int v4 = block[at + 4 * step], v5 = block[at + 5 * step], v6 = block[at + 6 * step], v7 = block[at + 7 * step];

            int sum04 = v0 + v4, difference04 = v0 - v4, sum26 = v2 + v6;
            int turned26 = (root2 * (v2 - v6) >> 11) - sum26;
            int even0 = sum04 + sum26, even1 = difference04 + turned26, even2 = difference04 - turned26, even3 = sum04 - sum26;

            int sum53 = v5 + v3, difference53 = v5 - v3, sum17 = v1 + v7, difference17 = v1 - v7;
            int odd0 = sum53 + sum17;
            int turned = c4 * (difference53 + difference17) >> 11;
            int odd1 = (c6 * difference53 >> 11) - odd0 + turned;
            int odd2 = (root2 * (sum17 - sum53) >> 11) - odd1;
            int odd3 = (c2 * difference17 >> 11) + odd2 - turned;

            block[at] = even0 + odd0;
            block[at + step] = even1 + odd1;
            block[at + 2 * step] = even2 + odd2;
            block[at + 3 * step] = even3 - odd3;
            block[at + 4 * step] = even3 + odd3;
            block[at + 5 * step] = even2 - odd2;
            block[at + 6 * step] = even1 - odd1;
            block[at + 7 * step] = even0 - odd0;
        }
    }
}
