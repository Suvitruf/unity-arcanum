using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>Bridges the existing gold counter to the native BP_GOLD inventory object. The marked
    /// object is authoritative after loading; its quantity must never be added to the saved counter.</summary>
    public static class GoldPurses
    {
        /// <summary>BP_GOLD (descriptions.h) — a BASIC prototype number; the prototype's id is this + 20
        /// (proto.c <c>sub_468860</c>), see <c>ArcanumSectorDemo.CreateItemFromBasicPrototype</c>.</summary>
        public const int GoldPrototype = 9056;

        public static void BindRestored(WorldObject item, WorldObject holder)
        {
            if (!item || !holder || !item.IsGoldPurse) return;
            if (holder.GoldPurse && holder.GoldPurse != item) { item.IsGoldPurse = false; return; }
            holder.GoldPurse = item;
        }

        public static void Detach(WorldObject item, WorldObject holder)
        {
            if (!holder || holder.GoldPurse != item) return;
            holder.GoldPurse = null;
            if (holder.Critter != null) holder.Critter.Gold = 0;
        }

        public static WorldObject Ensure(Critter actor, Func<WorldObject> create,
            Action<WorldObject, WorldObject> move, Func<WorldObject, bool> consume)
        {
            if (actor == null || !actor.Body) return null;
            WorldObject holder = actor.Body;
            WorldObject purse = holder.GoldPurse;
            List<WorldObject> inventory = holder.EnsureInventory();
            if (!purse)
            {
                foreach (WorldObject candidate in inventory)
                    if (candidate && candidate.Type == ObjectType.Gold && candidate.IsGoldPurse) { purse = candidate; break; }
                if (purse) BindRestored(purse, holder);
                else
                {
                    int scalar = actor.Gold;
                    foreach (WorldObject candidate in inventory)
                        if (candidate && candidate.Type == ObjectType.Gold) { purse = candidate; break; }
                    bool created = !purse;
                    if (created) purse = create?.Invoke();
                    if (!purse) return null;
                    purse.GoldQuantity = scalar + (created ? 0 : purse.GoldQuantity);
                    purse.IsGoldPurse = true;
                    holder.GoldPurse = purse;
                    move?.Invoke(purse, holder);
                }
            }
            foreach (WorldObject pile in new List<WorldObject>(inventory))
            {
                if (!pile || pile == purse || pile.Type != ObjectType.Gold) continue;
                int quantity = pile.GoldQuantity;
                // SAP_DESTROY can refuse removal. Credit only after the source really disappears.
                if (consume?.Invoke(pile) == true) purse.GoldQuantity += quantity;
            }
            return purse;
        }

        public static bool Transfer(WorldObject source, WorldObject destination, int quantity,
            Action<WorldObject> insertNotification, Func<WorldObject, bool> consume,
            Func<WorldObject> resolveDestination = null)
        {
            if (!source || !destination || source == destination || quantity <= 0 || source.GoldQuantity < quantity) return false;
            insertNotification?.Invoke(source); // item_gold_transfer ignores INSERT_ITEM's return value
            if (resolveDestination != null) destination = resolveDestination();
            if (!source || !destination || (source.ObjectFlags & 1u) != 0
                || source == destination || (destination.ObjectFlags & 1u) != 0 || source.GoldQuantity < quantity) return false;
            if (source.GoldQuantity == quantity)
            {
                if (consume?.Invoke(source) != true) return false;
            }
            else source.GoldQuantity -= quantity;
            // Native item_gold_transfer resolves the recipient purse after destruction callbacks,
            // which may remove or move the old purse. Recreate it through the normal factory if needed.
            if (resolveDestination != null) destination = resolveDestination();
            if (!destination || (destination.ObjectFlags & 1u) != 0) return false;
            destination.GoldQuantity += quantity;
            return true;
        }
    }
}
