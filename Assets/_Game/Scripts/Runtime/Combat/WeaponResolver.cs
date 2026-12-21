using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// Picks the weapon a critter fights with: its wielded weapon (the worn item in the WEAPON slot,
    /// <c>ITEM_INV_LOC_WEAPON = 1004</c>) built from real parsed <c>OBJ_F_WEAPON_*</c> stats, or the given
    /// fallback (e.g. fists / a hand-authored default) when it has none equipped.
    /// </summary>
    public static class WeaponResolver
    {
        public const int WeaponSlot = 1004; // worn slot 1000..1008; WEAPON is index 4

        public static Weapon For(WorldObject body, Weapon fallback)
        {
            if (body?.Inventory != null)
                foreach (WorldObject item in body.Inventory)
                    if (item && item.InvLocation == WeaponSlot && item.Type == ObjectType.Weapon && item.WeaponData != null)
                        return FromItem(item, body.Critter);
            return fallback;
        }

        private const int OwfTwoHanded = 0x4, OwfHandCountFixed = 0x8;

        /// <summary>
        /// The strength a weapon asks of the one who holds it (<c>item_weapon_min_strength</c>,
        /// item.c:3357, retail 0x465E90): the weapon's own figure and its magickal adjustment, and — for
        /// a weapon whose count of hands is not fixed — 4 more when it is two-handed and something is in
        /// the shield slot, 2 less when it is one-handed and the shield slot is empty. The shortfall
        /// costs 5 to hit a point (skill.c:2269); it never stops the weapon being wielded.
        /// </summary>
        public static int MinStrength(WorldObject item, WorldObject wearer)
        {
            if (!item || item.Type != ObjectType.Weapon || item.WeaponData == null) return 1;
            WeaponFields fields = item.WeaponData;
            int adjustment = fields.MagicMinStrengthAdjustment;
            if (wearer) adjustment = ItemPower.AdjustMagic(adjustment, item.ItemComplexity, wearer.Critter?.MagickAptitude);
            int minimum = fields.MinStrength + adjustment;
            if (!wearer || (fields.Flags & OwfHandCountFixed) != 0) return minimum;
            bool shieldSlotTaken = EquipmentSlots.WornItem(wearer, EquipmentSlots.Shield);
            if ((fields.Flags & OwfTwoHanded) != 0) return shieldSlotTaken ? minimum + 4 : minimum;
            return shieldSlotTaken ? minimum : minimum - 2;
        }

        public static Weapon FromItem(WorldObject item, Character.Critter owner)
        {
            Weapon weapon = Weapon.FromFields(item.WeaponData);
            weapon.SourceItem = item;
            weapon.BonusToHit += ItemPower.AdjustMagic(item.WeaponData.MagicHitAdjustment, item.ItemComplexity, owner?.MagickAptitude);
            weapon.Range += ItemPower.AdjustMagic(item.WeaponData.MagicRangeAdjustment, item.ItemComplexity, owner?.MagickAptitude);
            weapon.MinStrength = MinStrength(item, owner?.Body);
            weapon.ItemArtId = item.ArtId;
            weapon.SoundEffect = item.SoundEffect;
            weapon.MaterialId = item.Material;
            weapon.Weight = item.Weight;
            return weapon;
        }
    }
}
