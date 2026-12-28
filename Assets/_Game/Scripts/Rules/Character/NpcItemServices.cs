using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>What an NPC answers when asked to work on one of the PC's items.</summary>
    public enum ItemServiceAnswer
    {
        /// <summary>The NPC names a price (<see cref="ItemServiceQuote.Cost"/>).</summary>
        Price,
        /// <summary>Identify: the item is already identified.</summary>
        AlreadyIdentified,
        /// <summary>Repair: the item is broken and the NPC is not a Master of Repair.</summary>
        WontRepairBroken,
        /// <summary>Repair: the item is not damaged.</summary>
        NotDamaged,
    }

    public readonly struct ItemServiceQuote
    {
        public readonly ItemServiceAnswer Answer;
        public readonly int Cost;

        public ItemServiceQuote(ItemServiceAnswer answer, int cost = 0)
        {
            Answer = answer;
            Cost = cost;
        }

        /// <summary>The generated NPC line range (gd_npc tables) that voices this answer; the two price
        /// lines are printf formats taking the cost.</summary>
        public int LineStart(bool repair)
        {
            switch (Answer)
            {
                case ItemServiceAnswer.AlreadyIdentified: return 5700;
                case ItemServiceAnswer.WontRepairBroken: return 5900;
                case ItemServiceAnswer.NotDamaged: return 6000;
                default: return repair ? 6100 : 5800;
            }
        }
    }

    /// <summary>
    /// The two item services an NPC sells from dialog — the <c>ii</c> (identify) and <c>ri</c> (repair)
    /// effects, which open the inventory screen in a service mode (inven_ui.c modes 5 and 6). Here: what
    /// the NPC quotes for an item (<c>sub_5786C0</c> 0x5786C0 / <c>sub_578760</c> 0x578760).
    /// </summary>
    public static class NpcItemServices
    {
        /// <summary>Engine <c>spell_money(SPELL_DIVINE_MAGICK)</c> — a flat 100 coins, no reaction or haggle.</summary>
        public const int IdentifyCost = 100;

        private const int OifIdentified = 0x1;
        private const int MinimumRepairCost = 2;

        /// <summary>Engine <c>item_is_identified</c> (0x464370): nothing to identify (no magick/tech
        /// complexity) or already flagged.</summary>
        public static bool IsIdentified(WorldObject item)
            => !item || item.ItemComplexity <= 0 || (item.ItemFlags & OifIdentified) != 0;

        public static ItemServiceQuote IdentifyQuote(WorldObject item)
            => IsIdentified(item)
                ? new ItemServiceQuote(ItemServiceAnswer.AlreadyIdentified)
                : new ItemServiceQuote(ItemServiceAnswer.Price, IdentifyCost);

        /// <summary>
        /// The repair price: the damaged share of half of what the NPC would pay for the item as it is —
        /// <c>damage × (item_cost / 2) / max hp</c>, at least 2 coins. <c>item_cost</c> is the PC-sells
        /// price (haggle and the NPC's price multiplier, already scaled down by the damage; no reaction).
        /// A broken item counts as fully damaged and only a Master of Repair takes it.
        /// </summary>
        public static ItemServiceQuote RepairQuote(WorldObject item, Critter pc, Critter npc)
        {
            if (!item) return new ItemServiceQuote(ItemServiceAnswer.NotDamaged);
            int maxHp = SkillActions.MaxHp(item);
            int damage;
            if (ObjectBreakage.IsItemArtDestroyed(item.ArtId))
            {
                if (npc == null || npc.Skills.TechTraining(TechSkill.Repair) != SkillTraining.Master)
                    return new ItemServiceQuote(ItemServiceAnswer.WontRepairBroken);
                damage = maxHp;
            }
            else damage = item.HpDamage;

            if (damage == 0 || maxHp <= 0) return new ItemServiceQuote(ItemServiceAnswer.NotDamaged);
            int cost = damage * (BarterPricing.SellCost(item, pc, npc?.Body) / 2) / maxHp;
            return new ItemServiceQuote(ItemServiceAnswer.Price, cost < MinimumRepairCost ? MinimumRepairCost : cost);
        }
    }
}
