using System;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Live item operations in item.c callback order. Reconstruction bypasses this service:
    /// loading an inventory must not repeat GET/TRANSFER, INSERT_ITEM or WIELD_ON scripts.</summary>
    public sealed class InventoryTransactions
    {
        private readonly Func<string, WorldObject> _find;
        private readonly Func<WorldObject, WorldObject, Sap, WorldObject, bool> _script;
        private readonly Action<WorldObject, WorldObject> _move;
        private readonly Action<WorldObject, Vector2Int> _drop;
        private readonly Action<WorldObject> _equipment;
        private readonly Func<WorldObject, bool> _removed;
        private int _rewieldDepth;
        private int _swapDepth;

        /// <summary>How heavily a holder is loaded right now (−1: not a critter), and what to do once an
        /// item has gone in or out: the level it was at before, and whether to keep quiet about a change
        /// (item.c:3705/3750 and :4319/4371 — <c>critter_encumbrance_level_recalc</c>).</summary>
        public Func<WorldObject, int> LoadLevel;
        public Action<WorldObject, int, bool> LoadChanged;

        /// <summary><c>item_check_insert</c>: whether the holder can take the item, and the cell it would
        /// get. Unset (a test without a world): every insert is taken as asked.</summary>
        public Func<WorldObject, WorldObject, (ItemRefusal Reason, int Location)> CheckInsert;
        /// <summary><c>item_inventory_slots_has_room_for</c>: the item's block fits on that cell of the
        /// holder's pack, the item's own cells not counted.</summary>
        public Func<WorldObject, WorldObject, int, bool> HasRoomAt;
        /// <summary>A transfer was refused: the holder it came from (null for a loose item), the one it
        /// was meant for, and why.</summary>
        public Action<WorldObject, WorldObject, ItemRefusal> Refused;
        /// <summary>The holder's stack that an item joins on insert (gold, ammunition), or null.</summary>
        public Func<WorldObject, WorldObject, WorldObject> StackFor;
        /// <summary>Adds an item's quantity to a stack.</summary>
        public Action<WorldObject, WorldObject> JoinStack;
        /// <summary>Takes an object out of the world for good; true when it is gone.</summary>
        public Func<WorldObject, bool> Destroy;
        /// <summary>An item is about to join a holder's list (item_insert, item.c:3703): a key ring takes
        /// the keys there, or gives its own to the ring already held.</summary>
        public Action<WorldObject, WorldObject> Arriving;
        /// <summary>An item has joined a holder's list and its scripts have run (item.c:3771): a key
        /// goes onto the holder's ring.</summary>
        public Action<WorldObject, WorldObject> Arrived;
        /// <summary>A holder's list or an item's place in it has changed (<c>mp_ui_update_inven</c>): an
        /// open inventory window draws it again.</summary>
        public Action<WorldObject> Changed;
        public Action<WorldObject, WorldObject, bool> WearChanged;
        public Action<WorldObject, WorldObject, bool> PossessionChanged;

        private int Load(WorldObject holder) => holder && LoadLevel != null ? LoadLevel(holder) : -1;

        private void Reweigh(WorldObject holder, int before)
        {
            if (before >= 0 && holder) LoadChanged?.Invoke(holder, before, _swapDepth > 0);
        }

        public bool IsRewielding => _rewieldDepth > 0;

        public InventoryTransactions(Func<string, WorldObject> find,
            Func<WorldObject, WorldObject, Sap, WorldObject, bool> script,
            Action<WorldObject, WorldObject> move, Action<WorldObject, Vector2Int> drop,
            Action<WorldObject> equipment, Func<WorldObject, bool> removed)
        {
            _find = find;
            _script = script;
            _move = move;
            _drop = drop;
            _equipment = equipment;
            _removed = removed;
        }

        private bool Exists(WorldObject item) => item && (item.ObjectFlags & 1u) == 0 && !(_removed?.Invoke(item) ?? false);
        private WorldObject Parent(WorldObject item) => _find?.Invoke(item.ParentOid);
        private bool Event(WorldObject holder, WorldObject item, Sap sap, WorldObject extra = null)
        {
            if (sap == Sap.WieldOn || sap == Sap.WieldOff)
            {
                WearChanged?.Invoke(holder, item, sap == Sap.WieldOn);
                if (!Exists(item) || !holder) return false;
            }
            return _script?.Invoke(holder, item, sap, extra) ?? true;
        }

        public bool Transfer(WorldObject item, WorldObject holder, int location = -1, Func<bool> approve = null)
        {
            if (!Exists(item) || !holder) return false;
            WorldObject previous = Parent(item);
            if (previous == holder) return SetLocation(item, holder, location);
            // SAP_TRANSFER belongs to the RECIPIENT; GET belongs to a loose ITEM.
            bool allowed = previous ? Event(previous, holder, Sap.Transfer, item) : Event(holder, item, Sap.Get);
            if (!allowed || !Exists(item) || !holder || Parent(item) != previous) return false;

            // item_transfer_ex / sub_461CA0 (item.c:643, :790): after the script, the insert test. "No
            // room" is let through only for an empty worn slot, which needs no cell.
            bool toWorn = EquipmentSlots.IsWornLoc(location);
            bool occupied = toWorn && holder.Inventory != null
                && holder.Inventory.Exists(other => other && other.InvLocation == location);
            int found = toWorn && occupied ? -1 : location;
            if (CheckInsert != null)
            {
                (ItemRefusal reason, int cell) = CheckInsert(item, holder);
                if (reason != ItemRefusal.None && (reason != ItemRefusal.NoRoom || occupied || !toWorn))
                {
                    Refused?.Invoke(previous, holder, reason);
                    return false;
                }

                // The cell asked for when the item fits there, else the one found (item.c:660-676).
                if (toWorn) found = occupied ? cell : location;
                else found = location != -1 && (HasRoomAt?.Invoke(item, holder, location) ?? true) ? location : cell;
            }

            if (approve != null && !approve()) return false;
            if (!Exists(item) || !holder || Parent(item) != previous) return false;
            if (previous) Remove(item, previous);
            if (!Exists(item)) return true; // removal callback consumed the item
            return Insert(item, holder, found);
        }

        public bool Insert(WorldObject item, WorldObject holder, int location = -1)
        {
            if (!Exists(item) || !holder) return false;

            // item_insert (item.c:3715): gold and ammunition join the holder's stack of the same
            // prototype — the quantities are added, INSERT_ITEM is told, and the incoming object is no
            // more. Nothing is weighed again and an NPC is not set to look at what it wields.
            WorldObject stack = StackFor?.Invoke(holder, item);
            if (stack && JoinStack != null)
            {
                JoinStack(stack, item);
                Event(holder, item, Sap.InsertItem);
                if (Exists(item)) Destroy?.Invoke(item);
                Changed?.Invoke(holder);
                return true;
            }

            // A created item is put in without a cell named (item_transfer): the test finds it one, and
            // one that finds none is refused.
            if (location == -1 && CheckInsert != null)
            {
                (ItemRefusal reason, int cell) = CheckInsert(item, holder);
                if (reason != ItemRefusal.None)
                {
                    Refused?.Invoke(null, holder, reason);
                    return false;
                }

                location = cell;
            }

            int load = Load(holder);
            Arriving?.Invoke(holder, item);
            item.InvLocation = location;
            _move(item, holder);
            PossessionChanged?.Invoke(holder, item, true);
            if (!Exists(item) || !holder) return true;
            if (EquipmentSlots.IsWornLoc(location))
            {
                _equipment?.Invoke(holder);
                Event(holder, item, Sap.WieldOn);
            }
            if (holder && holder.Type == ObjectType.Npc) holder.NpcFlags |= 0x40; // ONF_CHECK_WIELD
            if (Exists(item)) Event(holder, item, Sap.InsertItem);
            Reweigh(holder, load);
            Changed?.Invoke(holder);
            if (Exists(item) && holder) Arrived?.Invoke(holder, item);
            return true;
        }

        /// <summary><c>item_drop_ex</c> (item.c:703): the holder's <c>SAP_DROP</c> script may refuse; what
        /// cannot be dropped says so to the player (item.mes 111); then the item leaves its holder and
        /// is laid on the tile — by <paramref name="place"/> when given, which is how it joins or makes
        /// a junk pile.</summary>
        public bool Drop(WorldObject item, Vector2Int tile, Action beforePlace = null, Action<WorldObject, Vector2Int> place = null)
        {
            if (!Exists(item)) return false;
            WorldObject parent = Parent(item);
            if (!parent || !Event(parent, item, Sap.Drop) || !Exists(item) || Parent(item) != parent) return false;
            if ((item.ItemFlags & 0x20) != 0)
            {
                Refused?.Invoke(parent, parent, ItemRefusal.NotDroppable);
                return false;
            }

            Remove(item, parent);
            if (Exists(item))
            {
                beforePlace?.Invoke();
                (place ?? _drop)(item, tile);
            }
            return true;
        }

        public bool SetLocation(WorldObject item, WorldObject holder, int location, int displacedLocation = -1)
        {
            if (!Exists(item) || !holder || holder.Inventory == null || !holder.Inventory.Contains(item)) return false;
            if (item.InvLocation == location) return true;
            bool wasWorn = EquipmentSlots.IsWornLoc(item.InvLocation), nowWorn = EquipmentSlots.IsWornLoc(location);
            // "Anywhere in the pack": the first free block, as an insert finds it.
            if (location == -1 && CheckInsert != null)
            {
                location = FreeCell(item, holder);
                if (location < 0)
                {
                    Refused?.Invoke(holder, holder, ItemRefusal.NoRoom);
                    return false;
                }
            }
            // A cell of the pack takes the item only if its block is free there (sub_5788C0: no room,
            // nothing happens and nothing is said).
            else if (!nowWorn && location >= 0 && location < InventorySpace.Columns * InventorySpace.RowsOf(holder)
                     && HasRoomAt != null && !HasRoomAt(item, holder, location)) return false;

            if (!wasWorn && !nowWorn)
            {
                // Manual rearrangement removes and reinserts at the end (inven_ui.c 0x5789C5).
                // Component selection follows list order, even when two copies look identical.
                holder.Inventory.Remove(item);
                holder.Inventory.Add(item);
                item.InvLocation = location;
                _move(item, holder); // grid rearrangement has no insert/remove scripts
                Changed?.Invoke(holder);
                return true;
            }
            // item_check_remove (item.c:3876): what cannot be dropped does not leave or enter a worn slot.
            WorldObject displaced = nowWorn ? holder.Inventory.Find(other => other && other != item && other.InvLocation == location) : null;
            if ((item.ItemFlags & 0x20) != 0 || (displaced && (displaced.ItemFlags & 0x20) != 0))
            {
                Refused?.Invoke(holder, holder, ItemRefusal.NotDroppable);
                return false;
            }

            // A swap (inven_ui.c:1936-1975): the item worn there needs a cell of the pack, found with
            // both out of it. None — "no room", and nothing changes.
            if (displaced && displacedLocation < 0 && CheckInsert != null)
            {
                displacedLocation = FreeCell(displaced, holder, item);
                if (displacedLocation < 0)
                {
                    Refused?.Invoke(holder, holder, ItemRefusal.NoRoom);
                    return false;
                }
            }

            // The item leaves the holder and comes back: the load is weighed at each step, but nothing is
            // said about it (critter_encumbrance_recalc_feedback_disable, inven_ui.c:1749).
            _swapDepth++;
            try
            {
                Remove(item, holder);
                if (displaced && Exists(displaced))
                {
                    Remove(displaced, holder);
                    if (Exists(displaced)) Insert(displaced, holder, displacedLocation);
                }
                if (Exists(item)) Insert(item, holder, location);
            }
            finally { _swapDepth--; }
            return true;
        }

        /// <summary>For a swap: the first free block for an item of the holder's own, with it and the
        /// one it changes places with taken out of the pack.</summary>
        public Func<WorldObject, WorldObject, WorldObject, int> FreeCellWithout;

        private int FreeCell(WorldObject item, WorldObject holder, WorldObject without = null)
            => FreeCellWithout != null ? FreeCellWithout(item, holder, without) : -1;

        /// <summary>item_force_remove: list/slot mutation, WIELD_OFF, then REMOVE_ITEM. These callbacks
        /// are notifications: their return values do not veto removal or destruction.</summary>
        public void Remove(WorldObject item, WorldObject holder)
        {
            if (!item || !holder || holder.Inventory == null || !holder.Inventory.Contains(item)) return;
            int load = Load(holder);
            holder.Inventory.Remove(item);
            bool worn = EquipmentSlots.IsWornLoc(item.InvLocation);
            item.InvLocation = -1;
            if (worn)
            {
                holder.Critter?.Effects.RemoveBySource(item);
                _equipment?.Invoke(holder);
                Event(holder, item, Sap.WieldOff);
            }
            if (holder && holder.Type == ObjectType.Npc) holder.NpcFlags |= 0x40;
            PossessionChanged?.Invoke(holder, item, false);
            if (item && holder) Event(holder, item, Sap.RemoveItem);
            Reweigh(holder, load);
            Changed?.Invoke(holder);
        }

        /// <summary>item_rewield, called when magick/tech aptitude changes: callbacks run without
        /// removing items, and nested callbacks can query the native re-wield state.</summary>
        public void Rewield(WorldObject holder)
        {
            if (!holder || holder.Inventory == null) return;
            _rewieldDepth++;
            try
            {
                for (int slot = EquipmentSlots.FirstLoc; slot <= EquipmentSlots.LastLoc; slot++)
                {
                    WorldObject item = holder.Inventory.Find(candidate => candidate && candidate.InvLocation == slot);
                    if (Exists(item))
                    {
                        Event(holder, item, Sap.WieldOff);
                        if (Exists(item) && holder.Inventory.Contains(item)) Event(holder, item, Sap.WieldOn);
                    }
                }
            }
            finally { _rewieldDepth--; }
        }
    }
}
