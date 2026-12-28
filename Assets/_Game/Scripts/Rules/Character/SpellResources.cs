using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>magictech.c sub_450420: batteries, item charges, worn mana reserves, then fatigue.</summary>
    public static class SpellResources
    {
        private const int ChargeAmmoType = 2;
        private const int FatigueLimiting = unchecked((int)0x80000000);
        private const float RechargePeriod = 60f;
        private static readonly List<WorldObject> Recharging = new List<WorldObject>();
        /// <summary>Native item_ammo_transfer destroys a stack when its last charge is spent.</summary>
        public static Action<WorldObject> ConsumableDepleted;
        public static Action<WorldObject, WorldObject> ItemExhausted;
        // Retail 0x5E762C is shared across invocations and also written by affordability checks.
        internal static int LastRequestedCost { get; private set; }

        public static bool CanPay(Critter caster, Spell spell, int cost, WorldObject item = null)
            => Charge(caster, spell, cost, item, false);

        public static bool Pay(Critter caster, Spell spell, int cost, WorldObject item = null)
            => Charge(caster, spell, cost, item, true);

        private static bool Charge(Critter caster, Spell spell, int cost, WorldObject item, bool spend)
        {
            if (caster == null) return false;
            if (cost <= 0) return true;
            LastRequestedCost = cost;
            if (spell != null && spell.ChargesFromCells)
            {
                if (item)
                {
                    int ratio = ItemPower.EffectivePowerRatio(item.ItemComplexity, caster.MagickAptitude);
                    int adjusted = item.ItemComplexity < 0 ? cost - cost * ratio / 100 : cost * ratio / 100;
                    cost = 2 * cost - adjusted;
                }
                return spend ? ConsumeCells(caster.Body, cost) : HasCells(caster.Body, cost);
            }
            if (item)
            {
                if (item.SpellMana == 0) return false;
                if (spend && item.SpellMana > 0)
                {
                    item.SpellMana--;
                    if (item.SpellMana == 0) ItemExhausted?.Invoke(caster.Body, item);
                    item.ItemFlags |= 0x4; // OIF_IS_MAGICAL
                }
                return true;
            }
            WorldObject body = caster.Body;
            if (body && (body.CritterFlags & FatigueLimiting) != 0) cost = Math.Max(1, cost / 2);
            // Slot order matters when more than one worn item has a reserve.
            if (body && body.Inventory != null)
                for (int slot = 1000; slot <= 1008 && cost > 0; slot++)
                    foreach (WorldObject worn in body.Inventory)
                    {
                        if (!worn || worn.InvLocation != slot || worn.ManaStore <= 0) continue;
                        int spent = Math.Min(cost, worn.ManaStore);
                        cost -= spent;
                        if (spend)
                        {
                            worn.ManaStore -= spent;
                            if (worn.ManaStore == 0) ItemExhausted?.Invoke(body, worn);
                            worn.ManaRechargeDebt += spent;
                            Track(worn);
                        }
                        break;
                    }
            // Retail can spend worn reserves even when the remaining fatigue charge is refused.
            if (cost == 0) return true;
            if (!SpellRules.CanPayFatigue(caster.Stats.Fatigue, cost)) return false;
            if (!spend) return true;
            caster.Stats.FatigueDamage += cost;
            // A null definition is native magictech 10000: a raw charge such as reflection's energy fee.
            return !(spell != null && (spell.IsMaintained || spell.DurationPeriod == 0) && caster.Stats.Fatigue < 0);
        }

        public static bool HasCells(WorldObject holder, int amount)
        {
            if (amount <= 0) return true;
            if (!holder || holder.Inventory == null) return false;
            long available = 0;
            foreach (WorldObject stack in holder.Inventory)
                if (stack && stack.Type == ObjectType.Ammo && stack.AmmoItemType == ChargeAmmoType)
                    available += Math.Max(0, stack.AmmoQuantity);
            return available >= amount;
        }

        public static bool ConsumeCells(WorldObject holder, int amount)
        {
            if (!HasCells(holder, amount)) return false;
            if (amount <= 0) return true;
            List<WorldObject> depleted = null;
            foreach (WorldObject stack in holder.Inventory)
            {
                if (!stack || stack.Type != ObjectType.Ammo || stack.AmmoItemType != ChargeAmmoType) continue;
                int spent = Math.Min(amount, Math.Max(0, stack.AmmoQuantity));
                stack.AmmoQuantity -= spent;
                amount -= spent;
                if (spent > 0 && stack.AmmoQuantity == 0)
                {
                    if (depleted == null) depleted = new List<WorldObject>();
                    depleted.Add(stack);
                }
                if (amount == 0) break;
            }
            // Destruction removes inventory entries; finish enumeration before invoking the world owner.
            if (depleted != null)
                foreach (WorldObject stack in depleted) ConsumableDepleted?.Invoke(stack);
            return true;
        }

        /// <summary>Register a restored or newly drained reserve without restarting its existing timer.</summary>
        public static void Track(WorldObject item)
        {
            if (item && item.ManaRechargeDebt > 0 && !Recharging.Contains(item)) Recharging.Add(item);
        }

        public static void Tick(float seconds)
        {
            if (seconds <= 0f) return;
            for (int i = Recharging.Count - 1; i >= 0; i--)
            {
                WorldObject item = Recharging[i];
                if (!item || item.ManaRechargeDebt <= 0) { Recharging.RemoveAt(i); continue; }
                item.ManaRechargeElapsed += seconds;
                if (item.ManaRechargeElapsed < RechargePeriod) continue;
                // The native event measures GAME seconds: 60 sim seconds = 480 game seconds.
                int restored = Math.Min(item.ManaRechargeDebt, 2 * Math.Max(1, (int)(item.ManaRechargeElapsed * 8 / 120)));
                item.ManaStore += restored;
                item.ManaRechargeDebt -= restored;
                item.ManaRechargeElapsed = 0f;
                if (item.ManaRechargeDebt == 0) Recharging.RemoveAt(i);
            }
        }

        public static void Clear()
        {
            LastRequestedCost = 0;
            Recharging.Clear();
            ConsumableDepleted = null;
            ItemExhausted = null;
        }
    }
}
