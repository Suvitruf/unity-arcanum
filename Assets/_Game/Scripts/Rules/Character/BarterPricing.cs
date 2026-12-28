using System;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// Barter pricing — a port of the engine's <c>item_cost</c> (item.c:866, retail 0x461F80) with what it
    /// calls: <c>item_worth</c> (0x461F20), the two refusal tests <c>item_check_sell</c> (0x462170) and
    /// <c>item_check_buy</c> (0x462230), Haggle's effectiveness (skill.c <c>basic_skill_effectiveness</c>)
    /// and the reaction price multiplier (reaction.c 0x4C1150). Prices are whole coins; every division
    /// truncates like the original C. A price of 0 is a refusal. See documentation_unity/barter.md.
    /// </summary>
    public static class BarterPricing
    {
        // skill_gambling_item_cost_tbl, by effective level (skill.c:976).
        private static readonly int[] Stakes =
        {
            0, 25, 50, 75, 100, 150, 200, 250, 300, 400, 500, 600, 700, 900, 1100, 1300, 1500, 2000, 3000, 4000, 5000
        };

        internal static int MaximumStake(int level, SkillTraining training)
            => Stakes[System.Math.Max(0, System.Math.Min(level, Stakes.Length - 1))] * (training >= SkillTraining.Apprentice ? 2 : 1);

        // sub_579840 returns the gd_npc line range. A zero price can still be a legal stake.
        internal static int WagerLine(Critter player, Critter merchant, WorldObject item, int cost)
        {
            if (player.Body && item.ParentOid != null && item.ParentOid == player.Body.Oid) return 3300;
            if (merchant.Skills.Basic(BasicSkill.Gambling) == 0) return 5600;
            SkillTraining training = Advancement.Training(player, BasicSkill.Gambling);
            if (cost > MaximumStake(Advancement.SkillLevel(player, BasicSkill.Gambling), training)) return 3400;
            if (cost > player.Gold) return 3500;
            if (EquipmentSlots.IsWornLoc(item.InvLocation) && training < SkillTraining.Expert) return 3600;
            if ((item.ItemFlags & OifWontSell) != 0 && training < SkillTraining.Master) return 3700;
            return 3900;
        }

        /// <summary><c>OBJ_F_ITEM_FLAGS</c> bits barter cares about (obj_flags.h).</summary>
        public const int OifWontSell = 0x00000002; // the merchant refuses to part with it
        public const int OifStolen = 0x00008000;   // stolen goods — only a fence buys them
        /// <summary><c>ONF_FENCE</c>: this NPC buys stolen goods.</summary>
        public const int OnfFence = 0x00004000;
        /// <summary><c>item_worth</c> of an item that has not been identified.</summary>
        public const int UnidentifiedWorth = 300;

        /// <summary>An item's base worth (engine <c>item_worth</c>, item.c:843): a flat 300 while it is
        /// not identified, else <c>OBJ_F_ITEM_WORTH</c> floored at 2.</summary>
        public static int Worth(WorldObject item)
        {
            if (item && !NpcItemServices.IsIdentified(item)) return UnidentifiedWorth;
            int worth = item ? item.Worth : 0;
            return worth < 2 ? 2 : worth;
        }

        /// <summary>The PC's training in Haggle, which lifts the refusals one by one.</summary>
        public static SkillTraining HaggleTraining(Critter pc)
            => pc != null ? pc.Skills.BasicTraining(BasicSkill.Haggle) : SkillTraining.None;

        /// <summary>
        /// Whether the NPC buys this item from the PC (<c>item_check_sell</c>, item.c:936), in the engine's
        /// order: an item worth nothing; a broken one; below Expert training the NPC's
        /// <c>SAP_BUY_OBJECT</c> script and then its buy list; stolen goods unless the NPC is a fence.
        /// <paramref name="scriptAllows"/> and <paramref name="onBuyList"/> are asked only when their turn
        /// comes (the script may have effects); null stands for "allows".
        /// </summary>
        public static bool CheckSell(WorldObject item, Critter pc, WorldObject buyer,
            Func<bool> scriptAllows = null, Func<bool> onBuyList = null)
        {
            if (!item || item.Worth == 0) return false;
            if (ObjectBreakage.IsItemArtDestroyed(item.ArtId)) return false;
            if (HaggleTraining(pc) < SkillTraining.Expert)
            {
                if (scriptAllows != null && !scriptAllows()) return false;
                if (onBuyList != null && !onBuyList()) return false;
            }

            bool fence = buyer && (buyer.NpcFlags & OnfFence) != 0;
            return fence || (item.ItemFlags & OifStolen) == 0;
        }

        /// <summary>Whether the NPC parts with this item (<c>item_check_buy</c>, item.c:966): below Master
        /// training not one flagged <c>OIF_WONT_SELL</c>, and not one it wears.</summary>
        public static bool CheckBuy(WorldObject item, Critter pc)
        {
            if (!item) return false;
            if (HaggleTraining(pc) >= SkillTraining.Master) return true;
            return !NormallyNotForSale(item);
        }

        /// <summary>An item the NPC sells to a Master haggler only — and then says so first
        /// (inven_ui.c:3837).</summary>
        public static bool NormallyNotForSale(WorldObject item)
            => item && ((item.ItemFlags & OifWontSell) != 0 || EquipmentSlots.IsWornLoc(item.InvLocation));

        /// <summary>What the NPC pays the PC for an item once it agrees to buy it (<c>item_cost</c>,
        /// PC-sells branch): <c>worth × (haggle/2 + 50) / 100</c> — 50%..97% of worth as Haggle rises. An
        /// NPC whose own markup exceeds 100% pays on a reduced worth, and a damaged item fetches only its
        /// remaining share (<c>× current hp / max hp</c>). A result of 1 becomes 2; a result of 0 stays 0
        /// and is a refusal.</summary>
        public static int SellCost(WorldObject item, Critter pc, WorldObject merchant)
        {
            if (!item) return 0;
            int worth = Worth(item);

            int mult = merchant ? merchant.RetailPriceMultiplier : 0;
            if (mult > 100) worth = worth * (3 * (100 - mult) / 8 + 100) / 100;

            int cost = worth * (HaggleEffectiveness(pc) / 2 + 50) / 100;
            int maxHp = item.HpPoints + item.HpAdjustment;
            int hp = maxHp - item.HpDamage;
            if (maxHp > 0 && hp < maxHp) cost = cost * hp / maxHp;
            if (cost < 0) return 0;
            return cost == 1 ? 2 : cost;
        }

        /// <summary>What the PC pays the NPC for an item once it agrees to sell it (<c>item_cost</c>,
        /// PC-buys branch): reaction-multiplied <c>worth + worth × markup × (100 − haggle) / 10000</c>,
        /// never at or below worth (floor <c>worth + 1</c>), and never under 3 coins.</summary>
        public static int BuyCost(WorldObject item, Critter pc, WorldObject merchant, int reaction)
        {
            int worth = Worth(item);
            int mult = merchant ? merchant.RetailPriceMultiplier : 0;
            int haggle = HaggleEffectiveness(pc);

            int cost = ApplyReaction(worth + worth * mult * (100 - haggle) / 10000, reaction);
            if (cost <= worth) cost = worth + 1;
            if (cost == 1 || cost == 2) cost = 3;
            return cost;
        }

        /// <summary>The "(N%)" an Apprentice haggler is shown after the NPC's price (inven_ui.c:3850):
        /// how far the price stands above the item's worth, never 0.</summary>
        public static int MarkupPercent(WorldObject item, int price)
        {
            int worth = Worth(item);
            int percent = 100 * (price - worth) / worth;
            return percent == 0 ? 1 : percent;
        }

        /// <summary>Haggle effectiveness (skill.c <c>basic_skill_effectiveness</c>, skill 9):
        /// <c>4 × level + 10</c> with the level 0–20 (four per skill point, capped by Willpower), +10 with
        /// extraordinary (≥ 20) Intelligence, the PC's difficulty scaling, clamped at 95.</summary>
        public static int HaggleEffectiveness(Critter c)
            => c == null ? 10 : SkillActions.Effectiveness(c, (int)BasicSkill.Haggle, null);

        /// <summary>The reaction price multiplier (reaction.c 0x4C1150), buy side only: 200% of the price at
        /// reaction 0, easing to ~102% just below 50, then 100% → 80% over reaction 50..100.</summary>
        public static int ApplyReaction(int price, int reaction)
        {
            if (reaction > 100) reaction = 100;
            if (reaction < 0) return price * 200 / 100;
            if (reaction < 50) return price * (2 * (100 - reaction)) / 100;
            return price * (120 - 2 * reaction / 5) / 100;
        }
    }
}
