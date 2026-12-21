namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// Race-adjusted maximum stat values, ported exactly from the engine <c>stat.c stat_level_max</c>. The
    /// default ceiling is 20; some races raise specific stats' cap (a Dwarf can reach 21 STR/CON, a Half-Ogre
    /// 24 STR, etc.). The race is the engine's <c>STAT_RACE</c> number: the eight playable ones and
    /// the three only NPCs have — dark elf 8, ogre 9, orc 10.
    /// </summary>
    public static class RaceCaps
    {
        public const int DefaultMax = 20;

        private const int Dwarf = 1, Elf = 2, HalfElf = 3, Gnome = 4, Halfling = 5, HalfOrc = 6, HalfOgre = 7,
            DarkElf = 8, Ogre = 9, Orc = 10;

        public static int MaxStat(Race race, Stat stat) => MaxStat((int)race, stat);

        /// <summary>The maximum by the stored race number (<c>stat_base_get(obj, STAT_RACE)</c>, retail
        /// 0x4B0FD0) — what <c>stat_level_get</c> cuts every reading of a stat to.</summary>
        public static int MaxStat(int race, Stat stat)
        {
            switch (race)
            {
                case Dwarf:
                case HalfOrc:
                    if (stat == Stat.Strength || stat == Stat.Constitution) return 21;
                    break;
                case Elf:
                case DarkElf:
                    if (stat == Stat.Dexterity || stat == Stat.Beauty || stat == Stat.Willpower) return 21;
                    break;
                case HalfElf:
                    if (stat == Stat.Dexterity) return 21;
                    break;
                case Gnome:
                    if (stat == Stat.Willpower) return 22;
                    break;
                case Halfling:
                    if (stat == Stat.Dexterity) return 22;
                    break;
                case HalfOgre:
                    if (stat == Stat.Strength) return 24;
                    break;
                case Ogre:
                    if (stat == Stat.Strength) return 26;
                    break;
                case Orc:
                    if (stat == Stat.Strength || stat == Stat.Constitution) return 22;
                    break;
            }

            return DefaultMax;
        }
    }
}
