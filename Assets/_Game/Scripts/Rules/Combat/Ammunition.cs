using System;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>item_ammo_quantity_get reads the holder's stack. combat_consume_ammo exempts NPCs
    /// without a PC leader from paying for a shot, including while they still carry ammunition.</summary>
    public static class Ammunition
    {
        public static int Quantity(WorldObject holder, int ammoType)
        {
            WorldObject stack = FindStack(holder, ammoType);
            return stack ? stack.AmmoQuantity : 0;
        }

        public static bool Has(WorldObject holder, Weapon weapon) =>
            weapon == null || !weapon.UsesAmmo || Unlimited(holder) || Quantity(holder, weapon.AmmoType) >= weapon.AmmoConsumption;

        public static bool TryConsume(WorldObject holder, Weapon weapon, Action<WorldObject> remove = null,
            Action<WorldObject, WorldObject> changed = null)
        {
            if (weapon == null || !weapon.UsesAmmo || weapon.AmmoConsumption == 0 || Unlimited(holder)) return true;
            WorldObject stack = FindStack(holder, weapon.AmmoType);
            if (!stack || stack.AmmoQuantity < weapon.AmmoConsumption) return false;
            if (stack.AmmoQuantity == weapon.AmmoConsumption)
            {
                if (remove != null) remove(stack);
                else { stack.AmmoQuantity = 0; holder.Inventory.Remove(stack); }
            }
            else
            {
                stack.AmmoQuantity -= weapon.AmmoConsumption;
                changed?.Invoke(stack, holder);
            }
            return true;
        }

        /// <summary>combat_consume_ammo on a critical miss: some shots' worth, or the whole stack when
        /// <paramref name="shots"/> is negative. A stack too small for the loss is left alone.</summary>
        public static void Lose(WorldObject holder, Weapon weapon, int shots, Action<WorldObject> remove = null,
            Action<WorldObject, WorldObject> changed = null)
        {
            if (weapon == null || !weapon.UsesAmmo || Unlimited(holder)) return;
            WorldObject stack = FindStack(holder, weapon.AmmoType);
            if (!stack) return;
            int count = shots < 0 ? stack.AmmoQuantity : shots * weapon.AmmoConsumption;
            if (count > stack.AmmoQuantity) return;
            stack.AmmoQuantity -= count;
            if (stack.AmmoQuantity > 0) changed?.Invoke(stack, holder);
            else if (remove != null) remove(stack);
            else holder.Inventory.Remove(stack);
        }

        private static bool Unlimited(WorldObject holder)
        {
            if (!holder || holder.Type != ObjectType.Npc) return false;
            WorldState world = holder.IndexedWorld;
            // Each NPC link must name a live registered leader. Bound the walk by the possible
            // roster size so malformed circular chains terminate without a per-shot allocation.
            for (int remaining = world?.Objects.Count ?? 0; holder; remaining--)
            {
                if (holder.Type == ObjectType.Pc || holder.IsFollower || holder.LeaderOid == "PLAYER") return false;
                if (string.IsNullOrEmpty(holder.LeaderOid) || remaining <= 0) break;
                holder = world.ByOid(holder.LeaderOid);
            }
            return true;
        }

        private static WorldObject FindStack(WorldObject holder, int ammoType)
        {
            if (!holder || holder.Inventory == null) return null;
            foreach (WorldObject item in holder.Inventory)
                if (item && item.Type == ObjectType.Ammo && item.AmmoItemType == ammoType && (item.ObjectFlags & 1u) == 0) return item;
            return null;
        }
    }
}
