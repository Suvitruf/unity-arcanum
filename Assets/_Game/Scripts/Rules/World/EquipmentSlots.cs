using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The nine worn-equipment slots (engine <c>ITEM_INV_LOC_*</c>, locations 1000–1008) and the rule that
    /// decides which slot an item belongs in — a port of arcanum-ce <c>item_location_get</c> (game/item.c).
    /// The inventory paperdoll uses this to validate equip drops; an item dropped on the wrong slot is refused
    /// (engine <c>ITEM_CANNOT_WRONG_TYPE</c>). Slot index == location − 1000, matching the paperdoll's
    /// <c>_equipSlots</c> order.
    /// </summary>
    public static class EquipmentSlots
    {
        public const int FirstLoc = 1000; // ITEM_INV_LOC_HELMET
        public const int LastLoc = 1008;  // ITEM_INV_LOC_BOOTS

        // Paperdoll slot indices (loc − 1000); order matches InventoryWindowBuilder's _equipSlots array.
        public const int Helmet = 0, Ring1 = 1, Ring2 = 2, Medallion = 3,
                         Weapon = 4, Shield = 5, Armor = 6, Gauntlet = 7, Boots = 8;

        public static bool IsWornLoc(int loc) => loc >= FirstLoc && loc <= LastLoc;
        public static int LocOf(int slotIndex) => FirstLoc + slotIndex;
        public static int IndexOf(int loc) => loc - FirstLoc;

        public static WorldObject WornItem(WorldObject actor, int slot)
        {
            if (!actor || actor.Inventory == null) return null;
            int location = LocOf(slot);
            foreach (WorldObject item in actor.Inventory)
                if (item && item.InvLocation == location) return item;
            return null;
        }

        // TIG_ART_ARMOR_COVERAGE_* in enum order (ui/intgame.c): TORSO=0, SHIELD=1, HELMET=2, GAUNTLETS=3,
        // BOOTS=4, RING=5, MEDALLION=6. Coverage lives in item-art-id bits 14–16 (ITEM_ID_ARMOR_COVERAGE_SHIFT).
        public static int WieldSubtype(WorldObject item)
        {
            uint art = item.UseArtId ?? item.ArtId;
            return ArtId.Type(art) == ArtId.TypeItem ? (int)((art >> 6) & 15) : 0;
        }

        public const int GauntletsCoverage = 3;

        public static int ArmorCoverage(WorldObject item) => (int)(((item.InventoryArtId ?? item.ArtId) >> 14) & 0x7);

        /// <summary>
        /// The paperdoll slot this item naturally wears in, or -1 if it isn't wearable. Ports
        /// <c>item_location_get</c>: weapons → Weapon; armour by its coverage; a torch-location generic occupies the shield slot.
        /// </summary>
        public static int NaturalSlot(WorldObject item)
        {
            if (!item) return -1;
            switch (item.Type)
            {
                case ObjectType.Weapon:
                    return Weapon;
                case ObjectType.Armor:
                    switch (ArmorCoverage(item))
                    {
                        case 0: return Armor;     // TORSO
                        case 1: return Shield;    // SHIELD
                        case 2: return Helmet;    // HELMET
                        case 3: return Gauntlet;  // GAUNTLETS
                        case 4: return Boots;     // BOOTS
                        case 5: return Ring1;     // RING (the second ring slot is also accepted by CanWear)
                        case 6: return Medallion; // MEDALLION
                    }
                    return -1;
                case ObjectType.Generic when (item.GenericFlags & 1) != 0:
                    return Shield;
                default:
                    return -1;
            }
        }

        /// <summary>Whether <paramref name="item"/> may be worn in paperdoll <paramref name="slotIndex"/> —
        /// its natural slot, plus the second ring slot accepting rings.</summary>
        public static bool CanWear(WorldObject item, int slotIndex)
        {
            int natural = NaturalSlot(item);
            if (natural < 0) return false;
            return natural == slotIndex || (natural == Ring1 && slotIndex == Ring2);
        }
    }
}
