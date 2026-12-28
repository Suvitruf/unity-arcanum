using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;

namespace Arcanum.Runtime.World
{
    /// <summary>What <see cref="Trade"/> needs of the world: the scripts and stores of merchants, and skills.</summary>
    public interface ITradeWorld
    {
        /// <summary>Asks the merchant's script about a thing the player offers (<c>SAP_BUY_OBJECT</c>). True without one.</summary>
        bool RunBuyObjectScript(WorldObject item, WorldObject npc, WorldObject pc);

        /// <summary>The chest a merchant trades out of, or null.</summary>
        WorldObject SubstituteInventoryOf(WorldObject npc);

        void AdjustReaction(object npc, object pc, int delta);

        /// <summary>One game for a thing of the other's.</summary>
        SkillActionResult Gamble(Critter player, WorldObject npc, WorldObject item);

        /// <summary>A repair that cannot fail.</summary>
        void Repair(Critter npc, WorldObject item);

        /// <summary>Draws a thing anew and notes it for the save.</summary>
        void RefreshItem(WorldObject item);
    }

    /// <summary>What the player's dealings with an NPC cost and leave behind: buying and selling (<c>item_cost</c>, item.c:866,
    /// retail 0x461F80), gambling, and the services of identifying and repairing. The arithmetic is
    /// <see cref="BarterPricing"/>.</summary>
    public sealed class Trade
    {
        private const int Identified = 1; // OIF_IDENTIFIED

        private readonly ITradeWorld _world;
        private readonly LocalPlayer _player;
        private readonly GameTables _tables;
        private readonly Packs _packs;

        public Trade(ITradeWorld world, LocalPlayer player, GameTables tables, Packs packs)
        {
            _world = world;
            _player = player;
            _tables = tables;
            _packs = packs;
        }

        /// <summary>The number of the set that a container or an NPC is stocked from (<c>item_inventory_source</c>, item.c:2204). 0
        /// for none, as for the player and all else.</summary>
        internal static int SourceOf(WorldObject holder)
            => holder && (holder.Type == ObjectType.Container || holder.Type == ObjectType.Npc) ? holder.InventorySource : 0;

        /// <summary><c>item_check_invensource_buy_list</c> (item.c:2219, retail 0x464200): the buyer's own set names the thing's
        /// basic prototype or buys everything. Else the store the buyer trades out of is asked. Without any set nothing is
        /// bought.</summary>
        public bool IsWanted(WorldObject item, WorldObject buyer)
        {
            if (!item || !buyer) return false;
            int source = SourceOf(buyer);
            InvenSourceSet set = source != 0 ? _tables.Stock?.Get(source) : null;
            // sub_49B290 (proto.c:16062): the basic prototype number is the prototype's less 20.
            if (set != null && set.BuysPrototype(item.PrototypeNumber - ArcanumSectorDemo.BasicPrototypeOffset)) return true;
            WorldObject store = buyer.Type == ObjectType.Npc ? _world.SubstituteInventoryOf(buyer) : null;
            return store && IsWanted(item, store);
        }

        /// <summary>What the NPC pays the player for a thing (<c>item_cost(item, pc, npc, false)</c>). 0 when it does not want it.
        /// Gold has no price.</summary>
        public int SellPrice(WorldObject item, WorldObject npc)
        {
            PlayerCharacter pc = _player.Character;
            if (!HasPrice(pc, item, npc) || !BarterPricing.CheckSell(item, pc, npc,
                    () => _world.RunBuyObjectScript(item, npc, pc.Body), () => IsWanted(item, npc))) return 0;
            // The script may have taken or destroyed what was offered.
            return item && (item.ObjectFlags & 1u) == 0 ? BarterPricing.SellCost(item, pc, npc) : 0;
        }

        /// <summary>What the player pays the NPC for a thing (<c>item_cost(item, npc, pc, false)</c>). 0 when it is not for
        /// sale.</summary>
        public int BuyPrice(WorldObject item, WorldObject npc)
            => HasPrice(_player.Character, item, npc) && BarterPricing.CheckBuy(item, _player.Character) ? WagerPrice(item, npc) : 0;

        /// <summary>What the player stakes at gambling for a thing: its price, for sale or not. Retail asks for the selling price
        /// (0x579840), which is 0 for what the NPC wears or does not sell, so that a trained gambler played for it without a
        /// risk; see documentation_unity/gameplay-options.md.</summary>
        public int WagerPrice(WorldObject item, WorldObject npc)
        {
            PlayerCharacter pc = _player.Character;
            return HasPrice(pc, item, npc)
                ? BarterPricing.BuyCost(item, pc, npc, ReputationRules.EffectiveReaction(npc.EnsureCritter() as NpcCharacter, pc)) : 0;
        }

        private static bool HasPrice(PlayerCharacter pc, WorldObject item, WorldObject npc)
            => pc != null && item && npc && item.Type != ObjectType.Gold;

        /// <summary>The mark a deal leaves on the NPC's reaction (<c>sub_4C11D0</c>, reaction.c:412). A loss, which only a gamble
        /// gives, costs a hundredth of it, at least 2 and at most 30. A gain of more than 50 pleases: by a fortieth of it under
        /// 200, by <c>(gain − 200) / 100 + 5</c> under 1000, by 15 above. But it pleases only an NPC whose reaction is over 100
        /// already: the original asks for better than "amiable", and only "love" is.</summary>
        /// <param name="npcGain">What the NPC made on it: coin over the worth when it sold, worth over the coin when it
        /// bought.</param>
        public void NoteDeal(WorldObject npc, int npcGain)
        {
            PlayerCharacter pc = _player.Character;
            if (pc == null || !npc || !(npc.EnsureCritter() is NpcCharacter keeper)) return;
            int delta = 0;
            if (npcGain < 0)
            {
                delta = npcGain / 100;
                if (delta == 0) delta = -2;
                else if (delta < -30) delta = -30;
            }
            else if (npcGain > 50 && ReputationRules.EffectiveReaction(keeper, pc) > 100)
                delta = npcGain < 200 ? npcGain / 40 : npcGain < 1000 ? (npcGain - 200) / 100 + 5 : 15;

            if (delta != 0) _world.AdjustReaction(npc, pc.Body, delta);
        }

        internal SkillActionResult Gamble(WorldObject npc, WorldObject item) => _world.Gamble(_player.Character, npc, item);

        internal bool PayWager(NpcCharacter merchant, int amount)
            => amount == 0 || _packs.TransferGold(merchant, _packs.PurseOf(_player.Character), amount);

        /// <summary>Identifies a thing for money (<c>item_perform_identify_service</c>, 0x467440). Nothing is rolled, the NPC needs
        /// neither a spell nor a skill.</summary>
        public void Identify(WorldObject npc, WorldObject item, int cost)
        {
            if (!npc || !item) return;
            item.ItemFlags |= Identified;
            PayForService(npc, cost);
            _world.RefreshItem(item);
        }

        /// <summary>Everything in the pack or the chest is identified from now on (<c>item_identify_all</c>, item.c:2297). That is
        /// done to a merchant's goods and store when barter begins (inven_ui.c:686), unless the merchant follows the
        /// player.</summary>
        public static void IdentifyAll(WorldObject holder)
        {
            if (!holder || holder.Inventory == null) return;
            foreach (WorldObject item in holder.Inventory)
                if (item) item.ItemFlags |= Identified;
        }

        /// <summary>Repairs a thing for money (<c>skill_perform_repair_service</c>, 0x4C8E60). It always works, by
        /// <c>effectiveness × max hp / 100</c>, so a poor repairer may need several paid passes. It still costs the thing hit
        /// points for good unless the NPC is a Master: 10, 5 or 1 % by training, 5 % for a broken one.</summary>
        public void Repair(WorldObject npc, WorldObject item, int cost)
        {
            if (!npc || !item) return;
            _world.Repair(npc.EnsureCritter(), item);
            PayForService(npc, cost);
            _world.RefreshItem(item);
        }

        private void PayForService(WorldObject npc, int cost)
        {
            PlayerCharacter pc = _player.Character;
            if (pc == null || cost <= 0 || !(npc.EnsureCritter() is NpcCharacter payee)) return;
            if (_packs.Pay(pc, payee, cost) == 0) pc.Gold -= cost;
        }
    }
}
