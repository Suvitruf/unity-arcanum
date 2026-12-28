using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What the rules for things need of the world.</summary>
    public interface IItemWorld
    {
        WorldObject Player { get; }

        /// <summary>Notes for the save where the thing is and how much of it there is.</summary>
        void CaptureItemLocation(WorldObject item, WorldObject holder);
    }

    /// <summary>Where a thing may go (<c>item.c</c>): the cells of a pack, the test every insert passes
    /// (<c>item_check_insert</c>, retail 0x466510), and the test of a slot of the body (<c>sub_464D20</c>). It moves nothing,
    /// that is <see cref="Packs"/>.</summary>
    public sealed class ItemRules
    {
        private const int MagickAllergy = 69, Technophobia = 72; // the two backgrounds the rules ask for (background.h)
        private const int OneArmCrippled = 0x100, BothArmsCrippled = 0x200; // OCF_CRIPPLED_ARMS_ONE, _BOTH
        private const uint NoBodyForThings = 0x2003C; // spell flags: polymorphed, or a body of an element
        internal const int Hidden = 0x10;
        private const int UsedByBox = 0x80; // OIF_CAN_USE_BOX
        private const int AttackClip = 20;

        private readonly IItemWorld _world;
        private readonly HeroIdentity _hero;
        private readonly ObjectArt _art;
        private readonly ItemPictures _pictures;

        public ItemRules(IItemWorld world, HeroIdentity hero, ObjectArt art, ItemPictures pictures)
        {
            _world = world;
            _hero = hero;
            _art = art;
            _pictures = pictures;
        }

        // Only the player has a background (background_get of an NPC is 0).
        private int BackgroundOf(WorldObject critter) => critter && critter == _world.Player ? _hero.BackgroundNumber : 0;

        /// <summary>The block of cells a thing takes: its picture in the pack in cells of 32 pixels, one cell when there is no
        /// picture (<c>item_inv_icon_size</c>, item.c:577).</summary>
        public Vector2Int SizeOf(WorldObject item)
        {
            Sprite picture = _pictures.InPack(item);
            if (!picture) return Vector2Int.one;
            Rect rect = picture.rect;
            return new Vector2Int(Mathf.Clamp(Mathf.CeilToInt(rect.width / 32), 1, InventorySpace.Columns),
                Mathf.Max(1, Mathf.CeilToInt(rect.height / 32)));
        }

        /// <summary>How many a stack holds: coins, or rounds of ammunition. Anything else is one.</summary>
        public static int StackSize(WorldObject item)
            => !item ? 0 : item.Type == ObjectType.Gold ? item.GoldQuantity : item.Type == ObjectType.Ammo ? item.AmmoQuantity : 1;

        /// <summary>The holder's gold or ammunition of the same prototype, which the thing would join, or null. Nothing else
        /// about the two is compared (<c>sub_462410</c>, item.c:1037).</summary>
        public WorldObject StackFor(WorldObject holder, WorldObject item)
        {
            if (!holder || !item || holder.Inventory == null) return null;
            if (item.Type != ObjectType.Gold && item.Type != ObjectType.Ammo) return null;
            foreach (WorldObject held in holder.Inventory)
                if (held && held != item && held.Type == item.Type && held.PrototypeNumber == item.PrototypeNumber
                    && (held.ObjectFlags & 1u) == 0) return held;
            return null;
        }

        /// <summary><c>item_check_insert</c> (item.c:3639): whether the holder can take the thing, and the cell it would get. A
        /// creature refuses what takes it over its carry weight, and a technophobe anything technological. What joins a stack
        /// needs no cell. A container has no limit of weight.</summary>
        /// <param name="swappedWith">For a swap (<c>item_wield_set</c>, item.c:2594): the thing that takes the place of the first.
        /// Both are out of the pack then.</param>
        public ItemRefusal CheckInsert(WorldObject item, WorldObject holder, out int location, WorldObject swappedWith = null)
        {
            location = -1;
            if (!item || !holder) return ItemRefusal.NoRoom;
            if (Interaction.IsCreature(holder))
            {
                // A key that goes onto the holder's ring weighs nothing and needs no cell (item.c:3645).
                bool isForRing = item.Type == ObjectType.Key && KeyRingOf(holder);
                if (!isForRing && Encumbrance.IsTooHeavyFor(item, holder, swappedWith)) return ItemRefusal.TooHeavy;
                if (item.ItemComplexity < 0 && BackgroundOf(holder) == Technophobia) return ItemRefusal.PickupTech;
                if (isForRing)
                {
                    location = 0;
                    return ItemRefusal.None;
                }
            }

            location = StackFor(holder, item) ? 0 : FreeCellFor(item, holder, swappedWith);
            return location < 0 ? ItemRefusal.NoRoom : ItemRefusal.None;
        }

        /// <summary>The first free block of the pack for the thing, its own cells there not counted
        /// (<c>item_find_free_inv_loc_for_insertion</c>), or -1.</summary>
        public int FreeCellFor(WorldObject item, WorldObject holder, WorldObject alsoWithout = null)
        {
            EnsureCells(holder);
            return new InventorySpace(holder, SizeOf, item, alsoWithout).FirstFit(SizeOf(item));
        }

        /// <summary>The thing fits on that cell of the pack, its own cells there not counted
        /// (<c>item_inventory_slots_has_room_for</c>, item.c:3579).</summary>
        public bool HasRoomAt(WorldObject item, WorldObject holder, int location)
        {
            EnsureCells(holder);
            return new InventorySpace(holder, SizeOf, item).HasRoomAt(location, SizeOf(item));
        }

        /// <summary>Gives a cell to everything in the pack that has none. In the original no thing is ever without. Ours can be:
        /// from a save older than the cells, or made straight into the list. What finds no free block stays as it is until there
        /// is one.</summary>
        public void EnsureCells(WorldObject holder)
        {
            if (!holder || holder.Inventory == null) return;
            InventorySpace space = null;
            int rows = InventorySpace.RowsOf(holder);
            foreach (WorldObject held in holder.Inventory)
            {
                if (!held || EquipmentSlots.IsWornLoc(held.InvLocation) || Hotkeys.IsLocation(held.InvLocation)) continue;
                // An empty purse is nothing in the original: it holds no cell.
                if (held.Type == ObjectType.Gold && held.GoldQuantity <= 0)
                {
                    if (held.InvLocation == -1) continue;
                    held.InvLocation = -1;
                    space = null;
                    continue;
                }

                if (InventorySpace.IsCell(held.InvLocation, rows)) continue;
                space ??= new InventorySpace(holder, SizeOf);
                Vector2Int size = SizeOf(held);
                int cell = space.FirstFit(size);
                if (cell < 0) continue;
                held.InvLocation = cell;
                space.Occupy(cell, size);
                _world.CaptureItemLocation(held, holder);
            }
        }

        /// <summary>The view of a pack shows the thing (redraw_inven, inven_ui.c:3343, :3604): not one that is switched off, and
        /// not one marked <c>OIF_NO_DISPLAY</c>, but for ammunition and gold, which the window unmarks when it opens.</summary>
        public static bool IsShownInPack(WorldObject item)
        {
            if (!item || item.Off) return false;
            if (item.Type == ObjectType.Gold) return item.GoldQuantity > 0; // ours may stand empty
            return (item.ItemFlags & Hidden) == 0 || item.Type == ObjectType.Ammo;
        }

        /// <summary>A thief sees the thing among what the victim has (inven_ui.c:3540): nothing that is switched off or not to be
        /// displayed, but money and ammunition always.</summary>
        public static bool IsShownToThief(WorldObject item)
            => item && !item.Off && (item.Type == ObjectType.Gold || item.Type == ObjectType.Ammo || (item.ItemFlags & Hidden) == 0);

        /// <summary>The thing is used through the use box, the secondary button or the hotkey bar (<c>sub_462C30</c>,
        /// item.c:1404).</summary>
        public static bool IsUsable(WorldObject item) => item && (item.ItemFlags & UsedByBox) != 0;

        /// <summary>The ring that a creature's keys are on (<c>item_find_key_ring</c>, item.c:1601): the first in its pack that
        /// holds a key, or else the last it has, or null.</summary>
        public static WorldObject KeyRingOf(WorldObject critter, WorldObject except = null)
        {
            if (!critter || critter.Inventory == null) return null;
            WorldObject found = null;
            foreach (WorldObject held in critter.Inventory)
            {
                if (!held || held == except || held.Type != ObjectType.KeyRing || (held.ObjectFlags & 1u) != 0) continue;
                found = held;
                if (held.KeyRingIds != null && held.KeyRingIds.Length > 0) return held;
            }

            return found;
        }

        /// <summary>The numbers of the keys a creature has on its ring (<c>item_get_keys</c>, item.c:1572).</summary>
        public static int[] KeysOnRing(WorldObject critter)
        {
            WorldObject ring = KeyRingOf(critter);
            return ring && ring.KeyRingIds != null ? ring.KeyRingIds : System.Array.Empty<int>();
        }

        /// <summary>The test of a slot of the body (<c>sub_464D20</c>, item.c:2658, retail 0x464D20). The first refusal wins: a
        /// body that is not its own, magick on the allergic, a broken thing, the wrong kind for the slot; then, by slot, a
        /// weapon for two hands against a shield or a crippled arm, a shield against such a weapon or a crippled arm, armour of
        /// the wrong size or for the other sex; and at last whether there are pictures of the creature with it.</summary>
        public ItemRefusal CheckWield(WorldObject actor, WorldObject item, int slot)
        {
            if (!actor || !item) return ItemRefusal.NotWieldable;
            if ((actor.SpellFlags & NoBodyForThings) != 0) return ItemRefusal.NotWieldable;
            if (item.ItemComplexity > 0 && BackgroundOf(actor) == MagickAllergy) return ItemRefusal.WieldMagick;
            if (ObjectBreakage.IsItemArtDestroyed(item.ArtId)) return ItemRefusal.Broken;
            if (!EquipmentSlots.CanWear(item, slot)) return ItemRefusal.WrongType;
            if (slot == EquipmentSlots.Armor) return CheckArmor(actor, item);
            return slot == EquipmentSlots.Weapon || slot == EquipmentSlots.Shield ? CheckHands(actor, item, slot) : ItemRefusal.None;
        }

        private ItemRefusal CheckArmor(WorldObject actor, WorldObject armor)
        {
            int subtype = EquipmentSlots.WieldSubtype(armor);
            int race = actor.StatBase != null && actor.StatBase.Length > 27 ? actor.StatBase[27] : (int)actor.EnsureCritter().Race;
            if ((armor.ArmorFlags & RaceArt.ArmorSize(race)) == 0) return ItemRefusal.WrongSize;
            bool isMale = actor.StatBase != null && actor.StatBase.Length > 26 ? actor.StatBase[26] == 1 : (actor.ArtId & 0x08000000) != 0;
            if ((armor.ArmorFlags & 8) != 0 ? !isMale : (armor.ArmorFlags & 16) != 0 && isMale) return ItemRefusal.WrongGender;
            int type = ArtId.Type(actor.ArtId);
            if (type != ArtId.TypeMonster && type != ArtId.TypeCritter) return ItemRefusal.NotWieldable;
            if (subtype >= (type == ArtId.TypeMonster ? 8 : 9)) return ItemRefusal.NotWieldable;
            return HasClip(WornArmorArt(actor.ArtId, armor.UseArtId ?? armor.ArtId, subtype));
        }

        private ItemRefusal CheckHands(WorldObject actor, WorldObject item, int slot)
        {
            bool isWeapon = slot == EquipmentSlots.Weapon;
            WorldObject weapon = isWeapon ? item : EquipmentSlots.WornItem(actor, EquipmentSlots.Weapon);
            WorldObject shield = isWeapon ? EquipmentSlots.WornItem(actor, EquipmentSlots.Shield) : item;
            bool isForTwoHands = weapon && (weapon.WeaponData?.Flags & 0xC) == 0xC; // TWO_HANDED and HAND_COUNT_FIXED
            if (isForTwoHands && (!isWeapon || shield)) return ItemRefusal.NoFreeHand;
            // One crippled arm still swings a weapon for one hand. Retail 0x464F0A lets no shield on either (arcanum-ce,
            // item.c:2727, asks for both arms).
            int crippled = isWeapon && !isForTwoHands ? BothArmsCrippled : OneArmCrippled | BothArmsCrippled;
            if ((actor.CritterFlags & crippled) != 0) return ItemRefusal.Crippled;
            if (!isWeapon && item.Type != ObjectType.Armor) return ItemRefusal.None;

            int pose = weapon ? EquipmentSlots.WieldSubtype(weapon) : 1;
            if (pose >= 15) return ItemRefusal.NotWieldable;
            uint attack = CritterArtResolver.WithAnimRotation(actor.ArtId, AttackClip, CritterArtResolver.RotationOf(actor.ArtId));
            attack = (attack & ~0x8000Fu) | (uint)pose;
            if (shield && shield.Type == ObjectType.Armor) attack |= 0x80000;
            return HasClip(attack);
        }

        private ItemRefusal HasClip(uint art) => _art.FindClip(art) != null ? ItemRefusal.None : ItemRefusal.NotWieldable;

        /// <summary>The number of a creature's picture in armour of that kind and colour.</summary>
        internal static uint WornArmorArt(uint art, uint palette, int subtype)
        {
            uint mask = ArtId.Type(art) == ArtId.TypeMonster ? 0x700030u : 0xF00030u;
            return (art & ~mask) | (palette & 0x30u) | (uint)(subtype << 20);
        }

        /// <summary>The order that the arrange button makes (<c>item_arrange_inventory</c>, item.c:3984, retail 0x4670A0): the
        /// taller first and of two as tall the wider, laid down from the first cell row by row, or column by column. What is worn
        /// or on the hotkey bar stays out of it. Null when one of them finds no place: then nothing is to change.</summary>
        public List<(WorldObject Item, int Cell)> Arrange(WorldObject holder, bool isByColumns)
        {
            EnsureCells(holder);
            int rows = InventorySpace.RowsOf(holder);
            List<WorldObject> items = holder.Inventory.FindAll(held => held && InventorySpace.IsCell(held.InvLocation, rows));
            var sizes = new Dictionary<WorldObject, Vector2Int>();
            foreach (WorldObject held in items) sizes[held] = SizeOf(held);
            // The original's own loop and no stable sort: the order of equals follows from it.
            for (int i = 1; i < items.Count; i++)
            {
                for (int j = i; j < items.Count; j++)
                {
                    Vector2Int before = sizes[items[i - 1]], other = sizes[items[j]];
                    if (other.y > before.y || (other.y == before.y && other.x > before.x))
                        (items[i - 1], items[j]) = (items[j], items[i - 1]);
                }
            }

            var space = new InventorySpace(rows);
            var order = new List<(WorldObject, int)>();
            foreach (WorldObject item in items)
            {
                int cell = space.FirstFit(sizes[item], isByColumns);
                if (cell < 0) return null;
                space.Occupy(cell, sizes[item]);
                order.Add((item, cell));
            }

            return order;
        }
    }
}
