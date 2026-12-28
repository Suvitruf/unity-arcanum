using System;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>What a melee blow costs the weapon, or the bare fists, that dealt it
    /// (<c>combat_apply_weapon_wear</c>, retail 0x4B5580).</summary>
    public static class WeaponWear
    {
        private const int Stone = 0, Brick = 1, Wood = 2, Plant = 3, Metal = 5, Glass = 6, Fire = 12;
        private const int Axe = 4, Mace = 5, Staff = 13; // TIG_ART_WEAPON_TYPE_*

        public static int Points(int targetMaterial, bool bareHanded) => targetMaterial switch
        {
            Stone => 4,
            Brick => 3,
            Wood => 2,
            Plant => 1,
            Metal => 5,
            Glass => bareHanded ? 5 : 0,
            Fire => 5,
            _ => 0
        };

        /// <summary>A magickal or a technological weapon wears less, down to not at all at 100 either way.</summary>
        public static int ForWeapon(int targetMaterial, WorldObject weapon)
        {
            int points = Points(targetMaterial, false);
            points -= points * Math.Min(100, Math.Abs(weapon.ItemComplexity)) / 100;
            return Math.Max(0, points - EquipmentSlots.WieldSubtype(weapon) switch { Axe => 2, Mace or Staff => 1, _ => 0 });
        }

        /// <summary>Fists hurt their owner, but never to death.</summary>
        public static int ForFists(int targetMaterial, int hitPoints)
            => Math.Max(0, Math.Min(Points(targetMaterial, true), hitPoints - 1));
    }
}
