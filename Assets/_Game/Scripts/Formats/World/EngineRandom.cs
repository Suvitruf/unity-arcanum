namespace Arcanum.Formats.World
{
    /// <summary>
    /// The engine's random number generator (random.c, retail 0x4CEF00 / 0x4CEF50): a linear
    /// congruential generator that hands out 15 bits a call. Needed where the original's results depend
    /// on the generator itself — a chest that spawns its loot once seeds it from the chest and the
    /// character, so the same character always finds the same things in it; and a range wider than
    /// 15 bits is not covered (a "12 to 24 hours" in milliseconds is 12 hours and up to 33 seconds).
    /// </summary>
    public sealed class EngineRandom
    {
        private uint _state;

        public EngineRandom(int seed = 0) => _state = unchecked((uint)seed);

        /// <summary><c>random_seed</c>.</summary>
        public void Seed(int seed) => _state = unchecked((uint)seed);

        /// <summary><c>random_rand</c>: the next 15 bits.</summary>
        public int Next()
        {
            _state = unchecked(_state * 1664525u + 1013904223u);
            return (int)((_state >> 8) & 0x7FFF);
        }

        /// <summary><c>random_between</c>: inclusive at both ends, the ends swapped when given the wrong
        /// way round, and no number drawn at all when they are equal.</summary>
        public int Between(int low, int high)
        {
            if (low > high) (low, high) = (high, low);
            if (low == high) return low;
            return low + Next() % (high - low + 1);
        }
    }
}
