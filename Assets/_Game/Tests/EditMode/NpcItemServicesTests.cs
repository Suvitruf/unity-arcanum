using NUnit.Framework;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the NPC identify / repair quotes to inven_ui.c <c>sub_5786C0</c> (0x5786C0) and
    /// <c>sub_578760</c> (0x578760), and the damage scaling of the sell price they are built on
    /// (item.c <c>item_cost</c>).</summary>
    public class NpcItemServicesTests
    {
        private GameObject _go;

        [SetUp]
        public void SetUp() => _go = new GameObject("npc-services");

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_go);

        private NpcCharacter Critter(SkillTraining repair = SkillTraining.None)
        {
            var c = new NpcCharacter(_go.AddComponent<WorldObject>(), CritterStats.Default(), 0);
            c.Skills.SetTechTraining(TechSkill.Repair, repair);
            return c;
        }

        private WorldObject Item(int worth, int hp, int damage)
        {
            var item = _go.AddComponent<WorldObject>();
            item.Worth = worth;
            item.HpPoints = hp;
            item.HpDamage = damage;
            return item;
        }

        [Test]
        public void Identify_FlatHundred_OnlyForUnidentifiedMagickOrTech()
        {
            WorldObject mundane = Item(50, 10, 0);
            Assert.AreEqual(ItemServiceAnswer.AlreadyIdentified, NpcItemServices.IdentifyQuote(mundane).Answer);

            WorldObject magick = Item(50, 10, 0);
            magick.ItemComplexity = 30;
            ItemServiceQuote quote = NpcItemServices.IdentifyQuote(magick);
            Assert.AreEqual(ItemServiceAnswer.Price, quote.Answer);
            Assert.AreEqual(100, quote.Cost);

            magick.ItemFlags |= 0x1; // OIF_IDENTIFIED
            Assert.AreEqual(ItemServiceAnswer.AlreadyIdentified, NpcItemServices.IdentifyQuote(magick).Answer);
        }

        [Test]
        public void SellPrice_ScalesWithRemainingHitPoints()
        {
            NpcCharacter pc = Critter();
            // Untrained haggle pays 55 % of worth. Whole: 100 → 55; at 30 of 40 hp: 55 × 30 / 40 = 41.
            Assert.AreEqual(55, BarterPricing.SellCost(Item(100, 40, 0), pc, null));
            Assert.AreEqual(41, BarterPricing.SellCost(Item(100, 40, 10), pc, null));
            // A worthless item is refused by the sale's own test; priced anyway, its worth floors at 2.
            Assert.IsFalse(BarterPricing.CheckSell(Item(0, 40, 0), pc, null));
            Assert.AreEqual(2, BarterPricing.SellCost(Item(0, 40, 0), pc, null));
        }

        [Test]
        public void Repair_ChargesTheDamagedShareOfHalfTheSellPrice()
        {
            NpcCharacter pc = Critter(), smith = Critter();
            // Sell price 41 (above); 10 damage × (41 / 2) / 40 = 5.
            ItemServiceQuote quote = NpcItemServices.RepairQuote(Item(100, 40, 10), pc, smith);
            Assert.AreEqual(ItemServiceAnswer.Price, quote.Answer);
            Assert.AreEqual(5, quote.Cost);
            // Never under 2 coins.
            Assert.AreEqual(2, NpcItemServices.RepairQuote(Item(10, 40, 1), pc, smith).Cost);
            Assert.AreEqual(ItemServiceAnswer.NotDamaged, NpcItemServices.RepairQuote(Item(100, 40, 0), pc, smith).Answer);
        }

        [Test]
        public void Repair_BrokenItemsNeedAMaster()
        {
            NpcCharacter pc = Critter();
            WorldObject broken = Item(100, 40, 40);
            broken.ArtId = (uint)Arcanum.Formats.Art.ArtId.TypeItem << 28;
            broken.ArtId = ObjectBreakage.WithItemArtDestroyed(broken.ArtId, true);

            Assert.AreEqual(ItemServiceAnswer.WontRepairBroken,
                NpcItemServices.RepairQuote(broken, pc, Critter(SkillTraining.Expert)).Answer);
            // A broken item sells for nothing, so the Master's price is the 2-coin floor.
            ItemServiceQuote quote = NpcItemServices.RepairQuote(broken, pc, Critter(SkillTraining.Master));
            Assert.AreEqual(ItemServiceAnswer.Price, quote.Answer);
            Assert.AreEqual(2, quote.Cost);
        }

        [Test]
        public void Quote_PicksTheNpcLineRange()
        {
            Assert.AreEqual(5800, new ItemServiceQuote(ItemServiceAnswer.Price, 100).LineStart(false));
            Assert.AreEqual(6100, new ItemServiceQuote(ItemServiceAnswer.Price, 5).LineStart(true));
            Assert.AreEqual(5700, new ItemServiceQuote(ItemServiceAnswer.AlreadyIdentified).LineStart(false));
            Assert.AreEqual(5900, new ItemServiceQuote(ItemServiceAnswer.WontRepairBroken).LineStart(true));
            Assert.AreEqual(6000, new ItemServiceQuote(ItemServiceAnswer.NotDamaged).LineStart(true));
        }
    }
}
