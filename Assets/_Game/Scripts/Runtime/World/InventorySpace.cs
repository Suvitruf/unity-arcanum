using System;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Why an item may not go where it was sent — the engine's <c>ITEM_CANNOT_*</c> (item.h:24).
    /// The line of <c>mes/item.mes</c> that says so is the value plus 100.</summary>
    public enum ItemRefusal
    {
        None = 0,
        TooHeavy = 1,
        NoRoom = 2,
        WrongType = 3,
        NoFreeHand = 4,
        Crippled = 5,
        NotUsable = 6,
        Broken = 7,
        WrongSize = 8,
        NotWieldable = 9,
        WrongGender = 10,
        NotDroppable = 11,
        Hexed = 12,
        Dumb = 13,
        PickupMagick = 14,
        PickupTech = 15,
        UseMagick = 16,
        UseTech = 17,
        WieldMagick = 18,
        WieldTech = 19,
    }

    /// <summary>
    /// The cells of a holder's pack: ten columns, twelve rows for a creature and ninety-six for a
    /// container (item.c:3534/3538, <c>find_free_inv_loc_horizontal</c> :4151, retail 0x4675A0). A
    /// location is <c>column + 10 × row</c>; worn and hotkey locations take no cells.
    /// </summary>
    public sealed class InventorySpace
    {
        public const int Columns = 10, CritterRows = 12, ContainerRows = 96;

        private readonly int[] _occupied;

        public int Rows => _occupied.Length;

        public static int RowsOf(WorldObject holder)
            => holder && holder.Type == ObjectType.Container ? ContainerRows : CritterRows;

        /// <summary>Whether a location is a cell of a pack (and not a worn slot, a hotkey slot or "none").</summary>
        public static bool IsCell(int location, int rows) => location >= 0 && location < Columns * rows;

        public InventorySpace(int rows) => _occupied = new int[rows];

        /// <summary>The pack of a holder as it stands, less the items named.</summary>
        public InventorySpace(WorldObject holder, Func<WorldObject, Vector2Int> size, WorldObject except = null, WorldObject alsoExcept = null)
            : this(RowsOf(holder))
        {
            if (!holder || holder.Inventory == null) return;
            foreach (WorldObject held in holder.Inventory)
                if (held && held != except && held != alsoExcept && IsCell(held.InvLocation, Rows))
                    Occupy(held.InvLocation, size(held));
        }

        public void Occupy(int location, Vector2Int size)
        {
            int x = location % Columns, y = location / Columns;
            int mask = Mask(x, size.x);
            for (int dy = 0; dy < size.y && y + dy < Rows; dy++) _occupied[y + dy] |= mask;
        }

        /// <summary><c>item_inventory_slots_has_room_for</c> (item.c:3579): the block of an item put
        /// with its corner on this cell lies inside the pack and on free cells.</summary>
        public bool HasRoomAt(int location, Vector2Int size)
        {
            if (!IsCell(location, Rows)) return false;
            int x = location % Columns, y = location / Columns;
            if (x + size.x > Columns || y + size.y > Rows) return false;
            int mask = Mask(x, size.x);
            for (int dy = 0; dy < size.y; dy++)
                if ((_occupied[y + dy] & mask) != 0) return false;
            return true;
        }

        /// <summary>The first free block: rows outer and columns inner, or — the arrange button's second
        /// way (item.c:4201) — columns outer and rows inner. −1 when there is none.</summary>
        public int FirstFit(Vector2Int size, bool columnsFirst = false)
        {
            if (columnsFirst)
            {
                for (int x = 0; x + size.x <= Columns; x++)
                    for (int y = 0; y + size.y <= Rows; y++)
                        if (HasRoomAt(y * Columns + x, size)) return y * Columns + x;
                return -1;
            }

            for (int y = 0; y + size.y <= Rows; y++)
                for (int x = 0; x + size.x <= Columns; x++)
                    if (HasRoomAt(y * Columns + x, size)) return y * Columns + x;
            return -1;
        }

        private static int Mask(int x, int width) => ((1 << width) - 1) << x;
    }
}
