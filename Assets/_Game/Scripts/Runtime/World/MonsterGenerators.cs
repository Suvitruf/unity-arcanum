namespace Arcanum.Runtime.World
{
    /// <summary>What a monster generator is told to do, unpacked from its
    /// <c>OBJ_F_NPC_GENERATOR_DATA</c> (monstergen.c 0x4BA500): how many of its copies may live at once,
    /// how many it may ever make, the id it shares its count and its switch with, and when it works.</summary>
    public struct GeneratorInfo
    {
        public const int Day = 0x01, Night = 0x02, InactiveOnScreen = 0x04, SpawnAll = 0x08, IgnoreTotal = 0x10;

        public int Made;          // bits 0-6: made so far by this object
        public int MaxTotal;      // bits 7-13
        public int MaxConcurrent; // bits 14-18
        public int Id;            // bits 19-26
        public int Flags;         // bits 27-31

        public static GeneratorInfo Unpack(int data) => new GeneratorInfo
        {
            Made = data & 0x7F,
            MaxTotal = (data >> 7) & 0x7F,
            MaxConcurrent = (data >> 14) & 0x1F,
            Id = (data >> 19) & 0xFF,
            Flags = (int)((uint)data >> 27) & 0x1F,
        };

        public int Pack()
            => (Made & 0x7F) | ((MaxTotal & 0x7F) << 7) | ((MaxConcurrent & 0x1F) << 14) | ((Id & 0xFF) << 19)
               | unchecked((int)((uint)(Flags & 0x1F) << 27));
    }

    /// <summary>
    /// The state all monster generators of a game share (monstergen.c, <c>monstergen_state</c>): one byte
    /// per generator id — how many of its creatures are alive (bits 0-4) and whether a script has
    /// switched it off (bit 7). Generators with the same id share both.
    /// </summary>
    public sealed class MonsterGenerators
    {
        public const int Generator = 0x00080000, Generated = 0x00100000; // ONF_GENERATOR, ONF_GENERATED
        private const int Ids = 256, AliveMask = 0x1F, DisabledBit = 0x80;

        // monstergen_time_intervals_tbl (monstergen.c:23, retail 0x5B5EC0), game milliseconds, by the rate
        // packed into the NPC flags: a second, half a minute, a minute, an hour, a day, a week, a month,
        // a year of 360 days.
        private static readonly long[] IntervalsMs =
        {
            1000, 30000, 60000, 3600000, 86400000, 7 * 86400000L, 30 * 86400000L, 360 * 86400000L,
        };

        private readonly byte[] _state = new byte[Ids];

        /// <summary>The wait between two attempts of a generator, from its NPC flags (bits 21-23).</summary>
        public static long IntervalMs(int npcFlags) => IntervalsMs[(npcFlags >> 21) & 7];

        public static bool IsGenerator(int npcFlags) => (npcFlags & Generator) != 0;

        private static bool Valid(int id) => id >= 0 && id < Ids;

        public int Alive(int id) => Valid(id) ? _state[id] & AliveMask : 0;

        /// <summary>Sets the number alive; a number that does not fit the five bits is ignored, as the
        /// engine ignores it — so a death too many does not wrap the count round.</summary>
        public void SetAlive(int id, int count)
        {
            if (Valid(id) && count >= 0 && count <= AliveMask) _state[id] = (byte)((_state[id] & ~AliveMask) | count);
        }

        public bool IsDisabled(int id) => Valid(id) && (_state[id] & DisabledBit) != 0;

        /// <summary><c>SAT_TOGGLE_MONSTER_GENERATOR</c>: on to off, off to on.</summary>
        public void Toggle(int id)
        {
            if (Valid(id)) _state[id] ^= DisabledBit;
        }

        public byte[] Save() => (byte[])_state.Clone();

        public void Load(byte[] saved)
        {
            System.Array.Clear(_state, 0, Ids);
            if (saved != null) System.Array.Copy(saved, _state, System.Math.Min(saved.Length, Ids));
        }

        /// <summary><c>monstergen_process</c> (monstergen.c:293, retail 0x4BA790), the conditions in the
        /// engine's order: how many creatures the generator makes now — none while its id has all its
        /// creatures alive, is switched off, the hour is not one it works in, it is on screen and may not
        /// be, or it has made all it ever may. One at a time unless it is told to fill up at once.</summary>
        public int HowMany(GeneratorInfo info, bool isDay, bool isOnScreen)
        {
            int count = info.MaxConcurrent - Alive(info.Id);
            if (count <= 0 || IsDisabled(info.Id)) return 0;
            if ((info.Flags & (isDay ? GeneratorInfo.Day : GeneratorInfo.Night)) == 0) return 0;
            if ((info.Flags & GeneratorInfo.InactiveOnScreen) != 0 && isOnScreen) return 0;
            if ((info.Flags & GeneratorInfo.IgnoreTotal) == 0)
            {
                int remaining = info.MaxTotal - info.Made;
                if (remaining <= 0) return 0;
                if (count > remaining) count = remaining;
            }

            return (info.Flags & GeneratorInfo.SpawnAll) != 0 ? count : 1;
        }
    }
}
