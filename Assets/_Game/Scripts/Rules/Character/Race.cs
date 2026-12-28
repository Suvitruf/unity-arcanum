namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// The eight player races in stat.h order. The paper-doll body is a separate, shared value.
    /// </summary>
    public enum Race
    {
        Human = 0,
        Dwarf = 1,
        Elf = 2,
        HalfElf = 3,
        Gnome = 4,
        Halfling = 5,
        HalfOrc = 6,
        HalfOgre = 7,
    }

    public static class CharacterIdentity
    {
        private static readonly string[] Codes = { "HU", "DW", "EL", "HE", "GN", "HA", "HO", "HG" };

        public static string Code(Race race, bool female) =>
            (uint)race < Codes.Length ? Codes[(int)race] + (female ? "F" : "M") : null;

        public static bool Available(Race race, bool female) =>
            (uint)race < Codes.Length && (!female || race == Race.Human || race == Race.Elf
                                         || race == Race.HalfElf || race == Race.HalfOrc);

        public static Race Cycle(Race race, bool female, int direction)
        {
            int index = (int)race;
            do index = (index + (direction < 0 ? -1 : 1) + Codes.Length) % Codes.Length;
            while (!Available((Race)index, female));
            return (Race)index;
        }
    }

    /// <summary>Maps a race to its critter-art <b>body type</b> — the value that goes in the art-id "body" field
    /// (bits 24–26). The 8 PC races share only 5 bodies (engine <c>name.c</c> <c>name_body_type_strs</c>:
    /// HUMAN=0 "HM", DWARF=1 "DF", HALFLING=2 "GH", HALF_OGRE=3 "HG", ELF=4 "EF"): the human-build races use the
    /// HUMAN body, the small races share the HALFLING body, half-ogre uses HALF_OGRE. Because this is many-to-few,
    /// the race itself can't be read back from the art-id and is stored on the critter instead.</summary>
    public static class RaceArt
    {
        public static int BodyType(Race race) => race switch
        {
            Race.Human => 0,    // HUMAN
            Race.Dwarf => 1,    // DWARF
            Race.Elf => 4,      // ELF
            Race.HalfElf => 0,  // HUMAN build
            Race.Gnome => 2,    // HALFLING (small) body
            Race.Halfling => 2, // HALFLING
            Race.HalfOrc => 0,  // HUMAN build
            Race.HalfOgre => 3, // HALF_OGRE
            _ => 0,
        };

        /// <summary>The size of armour that fits a race (<c>item_armor_size</c>), as the bit of <c>OBJ_F_ARMOR_FLAGS</c>:
        /// 1 small, 2 medium, 4 large.</summary>
        public static int ArmorSize(int race) => race switch { 1 or 4 or 5 => 1, 7 or 9 => 4, _ => 2 };
    }
}
