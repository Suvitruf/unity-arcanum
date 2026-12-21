using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// What the local player's trade with an NPC costs — <c>item_cost</c> (item.c:866, retail 0x461F80)
    /// with the world's side of its refusal tests: the NPC's <c>SAP_BUY_OBJECT</c> script and the buy
    /// list of its inventory source. The arithmetic is <see cref="BarterPricing"/>.
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        /// <summary><c>item_check_invensource_buy_list</c> (item.c:2219, retail 0x464200): the buyer's own
        /// inventory source names the item's basic prototype, or buys everything — else the same is
        /// asked of the store it trades out of. A buyer with no source at all buys nothing.</summary>
        public bool OnBuyList(WorldObject item, WorldObject buyer)
        {
            if (!item || !buyer) return false;
            int source = InventorySourceOf(buyer);
            if (source != 0)
            {
                InvenSourceSet set = InvenSources?.Get(source);
                // sub_49B290 (proto.c:16062): the basic prototype number is the prototype's less 20.
                if (set != null && set.BuysPrototype(item.PrototypeNumber - BasicPrototypeOffset)) return true;
            }

            WorldObject store = buyer.Type == ObjectType.Npc ? SubstituteInventoryOf(buyer) : null;
            return store && OnBuyList(item, store);
        }

        /// <summary>
        /// A deal's mark on the NPC's reaction (<c>sub_4C11D0</c>, reaction.c:412, retail 0x4C11D0), by
        /// what the NPC made on it — coin paid over the worth when it sold, worth over the coin paid when
        /// it bought. A loss (only a gamble lost by the NPC gives one) costs a hundredth of it, at least
        /// 2 and at most 30. A gain of more than 50 pleases — by a fortieth of it under 200, by
        /// <c>(gain − 200) / 100 + 5</c> under 1000, by 15 above — but only an NPC whose reaction is
        /// already over 100: the engine asks for a reaction better than "amiable", and only "love" is.
        /// </summary>
        public void DealReaction(WorldObject npc, int npcGain)
        {
            PlayerCharacter pc = _localPlayer?.Character;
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

            if (delta != 0) AdjustReaction(npc, _playerObject, delta);
        }

        /// <summary>What <paramref name="npc"/> pays the player for <paramref name="item"/>
        /// (<c>item_cost(item, pc, npc, false)</c>); 0 when it will not buy it. Gold has no price.</summary>
        public int BarterSellPrice(WorldObject item, WorldObject npc)
        {
            PlayerCharacter pc = _localPlayer?.Character;
            if (pc == null || !item || !npc || item.Type == ObjectType.Gold) return 0;
            if (!BarterPricing.CheckSell(item, pc, npc,
                    () => RunBuyObjectScript(item, npc, _playerObject), () => OnBuyList(item, npc))) return 0;
            // The script may have taken or destroyed what was offered.
            if (!item || (item.ObjectFlags & 1u) != 0) return 0;
            return BarterPricing.SellCost(item, pc, npc);
        }

        /// <summary>What the player pays <paramref name="npc"/> for <paramref name="item"/>
        /// (<c>item_cost(item, npc, pc, false)</c>); 0 when it will not sell it.</summary>
        public int BarterBuyPrice(WorldObject item, WorldObject npc)
        {
            PlayerCharacter pc = _localPlayer?.Character;
            if (pc == null || !item || !npc || item.Type == ObjectType.Gold) return 0;
            if (!BarterPricing.CheckBuy(item, pc)) return 0;
            var keeper = npc.EnsureCritter() as NpcCharacter;
            return BarterPricing.BuyCost(item, pc, npc, ReputationRules.EffectiveReaction(keeper, pc));
        }

        internal bool PayWager(NpcCharacter merchant, int amount)
            => amount == 0 || TransferSkillGold(LocalCritter, merchant, EnsureGoldPurse(LocalCritter), amount);

        internal SkillActionResult RollGambling(WorldObject npc, WorldObject merchandise)
            => SkillActions.Invoke(LocalCritter, npc, merchandise, (int)BasicSkill.Gambling, 0,
                CreateSkillEnvironment(), _skillRandom);
    }
}
