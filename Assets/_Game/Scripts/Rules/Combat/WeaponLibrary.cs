using System.Collections.Generic;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// A small, curated set of base weapons with **hand-authored** stats — a stand-in while the proto
    /// field-walk that would read real <c>OBJ_F_WEAPON_*</c> data is broken (see documentation/combat-and-characters.md TODO).
    /// Values are Arcanum-flavoured approximations, not exact; the goal is real-feeling weapons for combat
    /// development. When the parser is fixed, swap the source and delete this. SpeedFactor follows
    /// <c>combat_attack_cost</c>'s convention (higher = fewer action points = faster).
    /// </summary>
    public static class WeaponLibrary
    {
        public enum Kind { Fist, Dagger, ShortSword, LongSword, Axe, Mace, TwoHandedSword, Staff, Bow, Crossbow, Pistol, Rifle }

        // dmg = normal-damage min..max; speed → AP cost; range 1 = melee; minStr to wield without penalty.
        private static readonly Dictionary<Kind, (int dmgMin, int dmgMax, int speed, int range, int minStr, WeaponSkill skill, int ammo)> Table =
            new Dictionary<Kind, (int, int, int, int, int, WeaponSkill, int)>
            {
                // Speeds kept in ~7..17 so attack AP-cost lands at 3..6 (1–2 swings per turn), preserving the
                // fast→slow ordering. ⚠ Hand-authored balance — retune when real weapon data is parsed.
                { Kind.Fist,           (1,  3, 12, 1,  0,  WeaponSkill.Melee,    10000) },
                { Kind.Dagger,         (2,  5, 17, 1,  4,  WeaponSkill.Melee,    10000) },
                { Kind.ShortSword,     (3,  7, 15, 1,  6,  WeaponSkill.Melee,    10000) },
                { Kind.LongSword,      (4,  9, 13, 1,  8,  WeaponSkill.Melee,    10000) },
                { Kind.Axe,            (5, 11, 10, 1, 10,  WeaponSkill.Melee,    10000) },
                { Kind.Mace,           (4, 10, 11, 1,  9,  WeaponSkill.Melee,    10000) },
                { Kind.TwoHandedSword, (6, 14,  7, 1, 14,  WeaponSkill.Melee,    10000) },
                { Kind.Staff,          (2,  6, 14, 1,  5,  WeaponSkill.Melee,    10000) },
                { Kind.Bow,            (3,  8, 13, 8,  7,  WeaponSkill.Bow,          1) },  // ammo: arrow ⚠ placeholder id
                { Kind.Crossbow,       (4, 10, 10, 7,  9,  WeaponSkill.Bow,          1) },
                { Kind.Pistol,         (5, 12, 14, 6,  6,  WeaponSkill.Firearms,     2) },  // ammo: bullet ⚠ placeholder id
                { Kind.Rifle,          (8, 16,  9, 12, 8,  WeaponSkill.Firearms,     2) },
            };

        public static Weapon Create(Kind kind)
        {
            var (dmgMin, dmgMax, speed, range, minStr, skill, ammo) = Table[kind];
            var w = new Weapon
            {
                Skill = skill,
                SpeedFactor = speed,
                Range = range,
                MinStrength = minStr,
                AmmoType = ammo,
            };
            w.DamageMin[(int)DamageType.Normal] = dmgMin;
            w.DamageMax[(int)DamageType.Normal] = dmgMax;
            return w;
        }
    }
}
