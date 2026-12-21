using NUnit.Framework;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the barter price math to the engine's <c>item_cost</c> (item.c 0x461F80):
    /// Haggle's effectiveness (skill.c), the sell/buy branches with the retail-price-multiplier markup,
    /// the buy-side reaction multiplier (reaction.c 0x4C1150), the price floors, the worth of an
    /// unidentified item, and the two refusal tests <c>item_check_sell</c> / <c>item_check_buy</c>.</summary>
    public class BarterPricingTests
    {
        private GameObject _go;

        [SetUp]
        public void SetUp() => _go = new GameObject("barter");

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_go);

        // Haggle is given in skill POINTS (0-5); Willpower 20 lets the level reach 4 × points.
        private NpcCharacter MakeCritter(int haggle = 0, int intelligence = 8, SkillTraining training = SkillTraining.None)
        {
            var stats = CritterStats.Default();
            stats.SetBase(Stat.Intelligence, intelligence);
            stats.SetBase(Stat.Willpower, 20);
            var c = new NpcCharacter(_go.AddComponent<WorldObject>(), stats, 0);
            c.Skills.SetBasic(BasicSkill.Haggle, haggle);
            c.Skills.SetBasicTraining(BasicSkill.Haggle, training);
            return c;
        }

        [TestCase(0, 0)]
        [TestCase(4, 100)]
        [TestCase(12, 700)]
        [TestCase(19, 4000)]
        [TestCase(20, 5000)]
        public void GamblingTrainingDoublesTheStakeCeiling(int level, int cost)
        {
            Assert.AreEqual(cost, BarterPricing.MaximumStake(level, SkillTraining.None));
            Assert.AreEqual(2 * cost, BarterPricing.MaximumStake(level, SkillTraining.Apprentice));
        }

        [Test]
        public void WagerChecksOwnershipOpponentStakeFundsAndTrainingInOrder()
        {
            var pc = MakeCritter();
            var npc = MakeCritter();
            var item = MakeItem(20);
            pc.Body.Oid = "pc";
            item.ParentOid = "pc";
            int Line(int cost) => BarterPricing.WagerLine(pc, npc, item, cost);
            Assert.AreEqual(3300, Line(1));
            item.ParentOid = "npc";
            Assert.AreEqual(5600, Line(1));
            npc.Skills.SetBasic(BasicSkill.Gambling, 1);
            Assert.AreEqual(3400, Line(1));
            pc.Skills.SetBasic(BasicSkill.Gambling, 1);
            Assert.AreEqual(3500, Line(1));
            item.InvLocation = 1004;
            item.ItemFlags |= BarterPricing.OifWontSell;
            Assert.AreEqual(3600, Line(0));
            npc.Skills.SetBasicTraining(BasicSkill.Gambling, SkillTraining.Master);
            Assert.AreEqual(3600, Line(0));
            pc.Skills.SetBasicTraining(BasicSkill.Gambling, SkillTraining.Expert);
            Assert.AreEqual(3700, Line(0));
            pc.Skills.SetBasicTraining(BasicSkill.Gambling, SkillTraining.Master);
            Assert.AreEqual(3900, Line(0));
        }

        private WorldObject MakeItem(int worth)
        {
            var item = _go.AddComponent<WorldObject>();
            item.Worth = worth;
            return item;
        }

        private WorldObject MakeMerchant(int retailMult, int npcFlags = 0)
        {
            var m = _go.AddComponent<WorldObject>();
            m.RetailPriceMultiplier = retailMult;
            m.NpcFlags = npcFlags;
            return m;
        }

        [Test]
        public void Worth_FloorsAtTwo()
        {
            Assert.AreEqual(2, BarterPricing.Worth(MakeItem(1)));   // item_worth: worth < 2 → 2
            Assert.AreEqual(2, BarterPricing.Worth(MakeItem(0)));
            Assert.AreEqual(40, BarterPricing.Worth(MakeItem(40)));
        }

        [Test]
        public void Worth_OfAnUnidentifiedItem_IsThreeHundred_WhateverItIsWorth()
        {
            WorldObject ring = MakeItem(1200);
            ring.ItemComplexity = 30; // magick, not identified
            Assert.AreEqual(300, BarterPricing.Worth(ring));
            WorldObject trinket = MakeItem(40);
            trinket.ItemComplexity = -20; // technology: nothing to identify (item_is_identified: complexity <= 0)
            Assert.AreEqual(40, BarterPricing.Worth(trinket));

            ring.ItemFlags |= 0x1; // OIF_IDENTIFIED
            Assert.AreEqual(1200, BarterPricing.Worth(ring));
        }

        [Test]
        public void HaggleEffectiveness_IsFourTimesTheLevelPlusTen()
        {
            Assert.AreEqual(10, BarterPricing.HaggleEffectiveness(MakeCritter()));
            Assert.AreEqual(58, BarterPricing.HaggleEffectiveness(MakeCritter(haggle: 3))); // level 12
            Assert.AreEqual(90, BarterPricing.HaggleEffectiveness(MakeCritter(haggle: 5))); // level 20
        }

        [Test]
        public void HaggleEffectiveness_ExtraordinaryIntelligenceAddsTen_ClampedAtNinetyFive()
        {
            Assert.AreEqual(20, BarterPricing.HaggleEffectiveness(MakeCritter(intelligence: 20)));
            Assert.AreEqual(95, BarterPricing.HaggleEffectiveness(MakeCritter(haggle: 5, intelligence: 20)));
        }

        [Test]
        public void HaggleEffectiveness_IsCappedByWillpower()
        {
            NpcCharacter weak = MakeCritter(haggle: 5);
            weak.Stats.SetBase(Stat.Willpower, 8); // max_skill_for_stat_level(8) = 7
            Assert.AreEqual(4 * 7 + 10, BarterPricing.HaggleEffectiveness(weak));
        }

        [Test]
        public void SellCost_IsHalfToFullWorthByHaggle()
        {
            WorldObject item = MakeItem(100);
            WorldObject merchant = MakeMerchant(100);
            Assert.AreEqual(55, BarterPricing.SellCost(item, MakeCritter(), merchant));          // 100·(10/2+50)/100
            Assert.AreEqual(95, BarterPricing.SellCost(item, MakeCritter(haggle: 5), merchant)); // 100·(90/2+50)/100
        }

        [Test]
        public void SellCost_HighMarkupMerchantPaysOnReducedWorth()
        {
            // mult > 100: worth = worth·(3·(100−mult)/8 + 100)/100 → 100·(3·(−50)/8 + 100)/100 = 82
            // (C division truncates toward zero: −150/8 = −18), then 82·55/100 = 45.
            Assert.AreEqual(45, BarterPricing.SellCost(MakeItem(100), MakeCritter(), MakeMerchant(150)));
        }

        [Test]
        public void SellCost_OfAnUnidentifiedItem_ComesFromThreeHundred()
        {
            WorldObject ring = MakeItem(1200);
            ring.ItemComplexity = 30;
            Assert.AreEqual(165, BarterPricing.SellCost(ring, MakeCritter(), MakeMerchant(100))); // 300·55/100
        }

        [Test]
        public void BuyCost_MarkupHaggleAndReaction()
        {
            NpcCharacter pc = MakeCritter(); // haggle effectiveness 10
            WorldObject item = MakeItem(100);
            WorldObject merchant = MakeMerchant(150);
            // base = 100 + 100·150·(100−10)/10000 = 235, then the reaction multiplier:
            Assert.AreEqual(235, BarterPricing.BuyCost(item, pc, merchant, reaction: 50));  // ×100%
            Assert.AreEqual(470, BarterPricing.BuyCost(item, pc, merchant, reaction: 0));   // ×200%
            Assert.AreEqual(188, BarterPricing.BuyCost(item, pc, merchant, reaction: 100)); // ×80%
        }

        [Test]
        public void BuyCost_AtThreeHagglePoints_MatchesTheEngine()
        {
            // Worth 100, markup 110, reaction 50, Haggle level 12 → effectiveness 58:
            // 100 + 100·110·42/10000 = 146; the same character sells for 97·(29+50)/100 = 76.
            NpcCharacter pc = MakeCritter(haggle: 3);
            WorldObject merchant = MakeMerchant(110);
            Assert.AreEqual(146, BarterPricing.BuyCost(MakeItem(100), pc, merchant, reaction: 50));
            Assert.AreEqual(76, BarterPricing.SellCost(MakeItem(100), pc, merchant));
        }

        [Test]
        public void BuyCost_NeverAtOrBelowWorth()
        {
            // No markup + best reaction would give 80% of worth — the engine floors it at worth + 1.
            Assert.AreEqual(101, BarterPricing.BuyCost(MakeItem(100), MakeCritter(), MakeMerchant(0), reaction: 100));
        }

        [Test]
        public void ApplyReaction_LowReactionBucket()
        {
            Assert.AreEqual(150, BarterPricing.ApplyReaction(100, 25)); // r < 50: ×2·(100−r)%
            Assert.AreEqual(102, BarterPricing.ApplyReaction(100, 49));
            Assert.AreEqual(100, BarterPricing.ApplyReaction(100, 50)); // 50..100: ×(120 − 2r/5)%
        }

        [Test]
        public void MarkupPercent_IsThePriceOverWorth_NeverZero()
        {
            Assert.AreEqual(46, BarterPricing.MarkupPercent(MakeItem(100), 146));
            Assert.AreEqual(1, BarterPricing.MarkupPercent(MakeItem(1000), 1001)); // 0 → 1
        }

        [Test]
        public void CheckSell_RefusesWorthlessAndBrokenGoods_BeforeAnythingIsAsked()
        {
            NpcCharacter pc = MakeCritter();
            WorldObject merchant = MakeMerchant(100);
            int asked = 0;
            Assert.IsFalse(BarterPricing.CheckSell(MakeItem(0), pc, merchant, () => { asked++; return true; }, () => { asked++; return true; }));
            Assert.AreEqual(0, asked);
        }

        [Test]
        public void CheckSell_BelowExpert_AsksTheScript_ThenTheBuyList()
        {
            NpcCharacter pc = MakeCritter();
            WorldObject merchant = MakeMerchant(100);
            WorldObject item = MakeItem(50);
            string order = "";
            Assert.IsTrue(BarterPricing.CheckSell(item, pc, merchant, () => { order += "s"; return true; }, () => { order += "l"; return true; }));
            Assert.AreEqual("sl", order);
            Assert.IsFalse(BarterPricing.CheckSell(item, pc, merchant, () => true, () => false), "not on the buy list");
            Assert.IsFalse(BarterPricing.CheckSell(item, pc, merchant, () => false, () => true), "the script objects");
        }

        [Test]
        public void CheckSell_AnExpert_SkipsTheScriptAndTheBuyList()
        {
            NpcCharacter expert = MakeCritter(training: SkillTraining.Expert);
            int asked = 0;
            Assert.IsTrue(BarterPricing.CheckSell(MakeItem(50), expert, MakeMerchant(100),
                () => { asked++; return false; }, () => { asked++; return false; }));
            Assert.AreEqual(0, asked);
        }

        [Test]
        public void CheckSell_StolenGoods_OnlyToAFence_WhateverTheTraining()
        {
            NpcCharacter master = MakeCritter(training: SkillTraining.Master);
            WorldObject hot = MakeItem(50);
            hot.ItemFlags |= BarterPricing.OifStolen;
            Assert.IsFalse(BarterPricing.CheckSell(hot, master, MakeMerchant(100)));
            Assert.IsTrue(BarterPricing.CheckSell(hot, master, MakeMerchant(100, BarterPricing.OnfFence)));
        }

        [Test]
        public void CheckBuy_KeptAndWornGoods_OnlyToAMaster()
        {
            WorldObject kept = MakeItem(50);
            kept.ItemFlags |= BarterPricing.OifWontSell;
            WorldObject worn = MakeItem(50);
            worn.InvLocation = EquipmentSlots.LocOf(0);
            WorldObject plain = MakeItem(50);

            NpcCharacter expert = MakeCritter(training: SkillTraining.Expert);
            NpcCharacter master = MakeCritter(training: SkillTraining.Master);
            Assert.IsTrue(BarterPricing.CheckBuy(plain, expert));
            Assert.IsFalse(BarterPricing.CheckBuy(kept, expert));
            Assert.IsFalse(BarterPricing.CheckBuy(worn, expert));
            Assert.IsTrue(BarterPricing.CheckBuy(kept, master));
            Assert.IsTrue(BarterPricing.CheckBuy(worn, master));
        }
    }
}
