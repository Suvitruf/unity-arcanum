using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Spending character points — engine <c>auto_level_attribute</c>/<c>auto_level_basic_skill</c>:
    /// 1 point per increment, caps at 20, a stat raise re-derives MaxHp.</summary>
    public class AdvancementTests
    {
        [Test]
        public void SheetTintExcludesInnateEffectsEvenWhenTheTotalLooksNeutral()
        {
            var pc = new PlayerCharacter(null, CritterStats.Default());
            foreach (var cause in new[] { EffectCause.Race, EffectCause.Background, EffectCause.Class, EffectCause.Gender })
                pc.Effects.Add(Effect.StatMod(cause.ToString(), Stat.Strength, 1, cause));
            Assert.AreEqual(12, pc.Stats.Effective(Stat.Strength));
            Assert.AreEqual(0, pc.Stats.SheetAdjustment(Stat.Strength));
            pc.Effects.Add(Effect.StatMod("temporary", Stat.Strength, -4));
            Assert.AreEqual(8, pc.Stats.Effective(Stat.Strength));
            Assert.AreEqual(-4, pc.Stats.SheetAdjustment(Stat.Strength));
        }

        [Test]
        public void XpNextUsesTheRemainingAmountAndRetailCapSentinel()
        {
            var levels = new LevelTable(Text.MesReader.Read("{1}{0}\n{2}{2100}"));
            Assert.AreEqual(2000, levels.Remaining(1, 100));
            Assert.AreEqual(999999, levels.Remaining(2, 2100));
        }

        [Test]
        public void ProgressPermilleMatchesTheRetailWorkedExample()
        {
            // level.c:380-388's own example: level 2 (2100xp) to level 3 (4600xp) needs 2500xp; at 4000xp
            // 600 remain, which is 76% of the way there.
            var levels = new LevelTable(Text.MesReader.Read("{1}{0}\n{2}{2100}\n{3}{4600}"));
            Assert.AreEqual(760, levels.ProgressPermille(2, 4000));
        }

        [Test]
        public void ProgressPermilleIsZeroAtTheLevelCap()
        {
            var levels = new LevelTable(Text.MesReader.Read("{1}{0}\n{2}{2100}"));
            Assert.AreEqual(0, levels.ProgressPermille(2, 2100));
        }

        [Test]
        public void EducatorRespectsGatesTrainsBothKindsAndKeepsPriorTraining()
        {
            var pc = new PlayerCharacter(null, CritterStats.Default());
            var npc = new NpcCharacter(null, CritterStats.Default(), 0);
            pc.Skills.SetBasicTraining(BasicSkill.Dodge, SkillTraining.Master);
            pc.Skills.SetTechTraining(TechSkill.Repair, SkillTraining.Expert);
            pc.Skills.SetBasicTraining(BasicSkill.Heal, SkillTraining.Apprentice);
            npc.Skills.SetBasic(BasicSkill.Heal, 1);
            Assert.IsFalse(Advancement.EducateFollower(pc, npc));
            npc.Skills.SetBasic(BasicSkill.Dodge, 3);
            npc.Skills.SetTech(TechSkill.Repair, 1);
            Assert.IsTrue(Advancement.EducateFollower(pc, npc));
            Assert.AreEqual(SkillTraining.Apprentice, npc.Skills.BasicTraining(BasicSkill.Dodge));
            Assert.AreEqual(SkillTraining.Apprentice, npc.Skills.TechTraining(TechSkill.Repair));
            Assert.AreEqual(SkillTraining.None, npc.Skills.BasicTraining(BasicSkill.Heal));
            npc.Stats.SetBase(Stat.Dexterity, 9);
            Assert.IsTrue(Advancement.EducateFollower(pc, npc));
            Assert.AreEqual(SkillTraining.Expert, npc.Skills.BasicTraining(BasicSkill.Dodge));
            pc.Skills.SetBasicTraining(BasicSkill.Dodge, SkillTraining.None);
            Assert.IsFalse(Advancement.EducateFollower(pc, npc));
            Assert.AreEqual(SkillTraining.Expert, npc.Skills.BasicTraining(BasicSkill.Dodge));
            Assert.AreEqual(3, npc.Skills.Basic(BasicSkill.Dodge));
        }

        private static NpcCharacter MakeNpc(out GameObject go, int points)
        {
            go = new GameObject("pc");
            var npc = new NpcCharacter(go.AddComponent<WorldObject>(), CritterStats.Default(), 0);
            npc.UnspentPoints = points;
            return npc;
        }

        [Test]
        public void EffectiveCapPreventsBuyingAnInvisiblePoint()
        {
            var c = MakeNpc(out var go, 2);
            try
            {
                c.Race = Race.HalfOgre;
                c.Stats.SetBase(Stat.Strength, 20);
                c.Stats.SetAdjustment(Stat.Strength, 4);
                Assert.IsFalse(Advancement.TryRaiseStat(c, Stat.Strength));
                Assert.AreEqual(20, c.Stats.Base(Stat.Strength));
                Assert.AreEqual(2, c.UnspentPoints);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EverySkillProtectsItsGoverningStatAndKeepsTraining(bool tech)
        {
            int count = tech ? CritterSkills.TechCount : CritterSkills.BasicCount;
            for (int i = 0; i < count; i++)
            {
                var c = MakeNpc(out var go, 3);
                try
                {
                    var basicSkill = (BasicSkill)i;
                    var techSkill = (TechSkill)i;
                    Stat stat = tech ? Advancement.GoverningStat(techSkill) : Advancement.GoverningStat(basicSkill);
                    c.Stats.SetBase(stat, 5);
                    var opening = new AdvancementSnapshot(c);
                    Assert.IsTrue(Advancement.TryRaiseStat(c, stat));
                    Assert.IsTrue(tech ? Advancement.TryRaiseTechSkill(c, techSkill) : Advancement.TryRaiseBasicSkill(c, basicSkill));
                    Assert.IsFalse(opening.TryUndoStat(stat));
                    Assert.AreEqual(1, c.UnspentPoints);
                    Assert.AreEqual(6, c.Stats.Base(stat));
                    if (tech) c.Skills.SetTechTraining(techSkill, SkillTraining.Apprentice);
                    else c.Skills.SetBasicTraining(basicSkill, SkillTraining.Apprentice);
                    Assert.IsTrue(tech ? opening.TryUndoTechSkill(techSkill) : opening.TryUndoBasicSkill(basicSkill));
                    Assert.IsFalse(tech ? opening.TryUndoTechSkill(techSkill) : opening.TryUndoBasicSkill(basicSkill));
                    Assert.AreEqual(SkillTraining.Apprentice, tech ? c.Skills.TechTraining(techSkill) : c.Skills.BasicTraining(basicSkill));
                    Assert.IsTrue(opening.TryUndoStat(stat));
                    Assert.IsFalse(opening.TryUndoStat(stat));
                    Assert.AreEqual(3, c.UnspentPoints);
                    Assert.AreEqual(0, c.BaseTechPoints);
                }
                finally { Object.DestroyImmediate(go); }
            }
        }

        [Test]
        public void AdjustedBasicRefundStopsAtItsFloorAndTechRefundMovesOnce()
        {
            var c = MakeNpc(out var go, 4);
            try
            {
                c.Stats.SetBase(Stat.Dexterity, 15);
                c.Skills.SetBasic(BasicSkill.Dodge, 1);
                c.Skills.AddBasicAdjustment(BasicSkill.Dodge, 20);
                c.Skills.AddTechAdjustment(TechSkill.PickLocks, 20);
                var opening = new AdvancementSnapshot(c);
                for (int i = 0; i < 2; i++)
                {
                    Assert.IsTrue(Advancement.TryRaiseBasicSkill(c, BasicSkill.Dodge));
                    Assert.IsTrue(Advancement.TryRaiseTechSkill(c, TechSkill.PickLocks));
                }
                Assert.IsTrue(opening.TryUndoBasicSkill(BasicSkill.Dodge));
                Assert.AreEqual(1, c.Skills.Basic(BasicSkill.Dodge));
                Assert.IsTrue(opening.TryUndoTechSkill(TechSkill.PickLocks));
                Assert.AreEqual(1, c.Skills.Tech(TechSkill.PickLocks));
                Assert.AreEqual(1, c.BaseTechPoints);
                Assert.AreEqual(3, c.UnspentPoints);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void DegreeAndSpellPrerequisitesAreCheckedBeforeRefunding()
        {
            var c = MakeNpc(out var go, 5);
            try
            {
                c.Stats.SetBase(Stat.Intelligence, 4);
                c.Stats.SetBase(Stat.Willpower, 5);
                var opening = new AdvancementSnapshot(c);
                Assert.IsTrue(Advancement.TryRaiseStat(c, Stat.Intelligence));
                Assert.IsTrue(Advancement.TryRaiseTechDegree(c, TechDiscipline.Chemistry));
                Assert.IsFalse(opening.TryUndoStat(Stat.Intelligence));
                Assert.IsTrue(opening.TryUndoDegree(TechDiscipline.Chemistry));
                Assert.IsFalse(opening.TryUndoDegree(TechDiscipline.Chemistry));
                Assert.AreEqual(0, c.BaseTechPoints);
                Assert.AreEqual(0, Advancement.TechLevelPct(c, TechDiscipline.Chemistry));
                Assert.IsTrue(Advancement.TryRaiseStat(c, Stat.Willpower));
                var spell = new Spell { Id = 0, Level = 1, MinWillpower = 6 };
                Assert.IsTrue(Advancement.TryLearnSpell(c, spell));
                Assert.IsFalse(opening.TryUndoStat(Stat.Intelligence));
                Assert.IsFalse(opening.TryUndoStat(Stat.Willpower));
                Assert.AreEqual(2, c.UnspentPoints);
                Assert.IsTrue(Advancement.TryUndoSpell(c, spell, 0));
                Assert.IsTrue(opening.TryUndoStat(Stat.Willpower));
                Assert.IsTrue(opening.TryUndoStat(Stat.Intelligence));
                Assert.AreEqual(5, c.UnspentPoints);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void PoolInvestmentsAndDamageRoundTripIndependently()
        {
            var go = new GameObject("player");
            try
            {
                var pc = new PlayerCharacter(go.AddComponent<WorldObject>(), CritterStats.Default());
                pc.Body.Critter = pc;
                pc.UnspentPoints = 2;
                pc.Stats.HpDamage = 3;
                pc.Stats.FatigueDamage = 4;
                int hp = pc.Stats.MaxHp, fatigue = pc.Stats.MaxFatigue;
                var opening = new AdvancementSnapshot(pc);
                Assert.IsTrue(Advancement.TryRaisePool(pc, false));
                Assert.IsTrue(Advancement.TryRaisePool(pc, true));
                Assert.IsFalse(Advancement.TryRaisePool(pc, false));
                var save = new PlayerSaveData();
                PlayerSaveMapper.Capture(pc, save);
                string json = JsonConvert.SerializeObject(save.Clone());
                Assert.IsTrue(opening.TryUndoPool(true));
                Assert.IsTrue(opening.TryUndoPool(false));
                Assert.IsFalse(opening.TryUndoPool(false));
                Assert.AreEqual(2, pc.UnspentPoints);
                PlayerSaveMapper.Apply(JsonConvert.DeserializeObject<PlayerSaveData>(json), pc);
                Assert.AreEqual(hp + 4, pc.Stats.MaxHp);
                Assert.AreEqual(fatigue + 4, pc.Stats.MaxFatigue);
                Assert.AreEqual(3, pc.Stats.HpDamage);
                Assert.AreEqual(4, pc.Stats.FatigueDamage);
                Assert.IsFalse(new AdvancementSnapshot(pc).TryUndoPool(true));
                PlayerSaveMapper.Apply(JsonConvert.DeserializeObject<PlayerSaveData>("{}"), pc);
                Assert.AreEqual(hp, pc.Stats.MaxHp);
                Assert.AreEqual(fatigue, pc.Stats.MaxFatigue);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void TryRaiseStat_SpendsPoint_RaisesStat_AndGrowsMaxHp()
        {
            var c = MakeNpc(out var go, 2);
            int hp0 = c.Stats.MaxHp; // STR 8 → MaxHp 30

            Assert.IsTrue(Advancement.TryRaiseStat(c, Stat.Strength));

            Assert.AreEqual(9, c.Stats.Base(Stat.Strength));
            Assert.AreEqual(1, c.UnspentPoints);
            Assert.AreEqual(hp0 + 2, c.Stats.MaxHp); // +2·STR
            Object.DestroyImmediate(go);
        }

        [Test]
        public void TryRaiseStat_NoPoints_Fails()
        {
            var c = MakeNpc(out var go, 0);
            Assert.IsFalse(Advancement.TryRaiseStat(c, Stat.Strength));
            Assert.AreEqual(8, c.Stats.Base(Stat.Strength));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void TryRaiseStat_AtCap_Fails_AndKeepsPoints()
        {
            var c = MakeNpc(out var go, 5);
            c.Stats.SetBase(Stat.Strength, 20);
            Assert.IsFalse(Advancement.TryRaiseStat(c, Stat.Strength));
            Assert.AreEqual(5, c.UnspentPoints);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void TryRaiseBasicSkill_SpendsPoint_ThenRunsOut()
        {
            var c = MakeNpc(out var go, 1);
            Assert.IsTrue(Advancement.TryRaiseBasicSkill(c, BasicSkill.Melee));
            Assert.AreEqual(1, c.Skills.Basic(BasicSkill.Melee));
            Assert.AreEqual(0, c.UnspentPoints);
            Assert.IsFalse(Advancement.TryRaiseBasicSkill(c, BasicSkill.Melee)); // out of points
            Object.DestroyImmediate(go);
        }

        [Test]
        public void TryRaiseTechSkill_SpendsPoint()
        {
            var c = MakeNpc(out var go, 1);
            Assert.IsTrue(Advancement.TryRaiseTechSkill(c, TechSkill.Firearms));
            Assert.AreEqual(1, c.Skills.Tech(TechSkill.Firearms));
            Assert.AreEqual(0, c.UnspentPoints);
            Object.DestroyImmediate(go);
        }
        // ── skill points, stat caps and training tiers (skill.c) ─────────────────────────────────────

        [Test]
        public void SkillRaise_CappedByGoverningStat()
        {
            var c = MakeNpc(out var go, 10);
            // Default DX 8 → max level 7 (max_skill_level_tbl) → only ONE Melee point (4·2 = 8 > 7).
            Assert.IsTrue(Advancement.TryRaiseBasicSkill(c, BasicSkill.Melee));
            Assert.IsFalse(Advancement.CanRaiseBasicSkill(c, BasicSkill.Melee));

            c.Stats.SetBase(Stat.Dexterity, 12); // max level 15 → up to 3 points
            Assert.IsTrue(Advancement.TryRaiseBasicSkill(c, BasicSkill.Melee));
            Assert.IsTrue(Advancement.TryRaiseBasicSkill(c, BasicSkill.Melee));
            Assert.IsFalse(Advancement.CanRaiseBasicSkill(c, BasicSkill.Melee));
            Assert.AreEqual(3, c.Skills.Basic(BasicSkill.Melee));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void SkillPoints_CapAtFive_WithHighStat()
        {
            var c = MakeNpc(out var go, 10);
            c.Stats.SetBase(Stat.Dexterity, 20); // max level 20 → all 5 points allowed
            for (int i = 0; i < 5; i++) Assert.IsTrue(Advancement.TryRaiseBasicSkill(c, BasicSkill.Dodge));
            Assert.IsFalse(Advancement.CanRaiseBasicSkill(c, BasicSkill.Dodge));
            Assert.AreEqual(20, Advancement.SkillLevel(c, BasicSkill.Dodge));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Training_SequentialAndLevelGated()
        {
            var c = MakeNpc(out var go, 10);
            c.Stats.SetBase(Stat.Dexterity, 20);

            // Untrained, no skill: Apprentice needs level ≥ 1.
            Assert.IsFalse(Advancement.TrySetTraining(c, BasicSkill.Melee, SkillTraining.Apprentice));

            c.Skills.SetBasic(BasicSkill.Melee, 3); // level 12
            Assert.IsTrue(Advancement.TrySetTraining(c, BasicSkill.Melee, SkillTraining.Apprentice));
            Assert.IsFalse(Advancement.TrySetTraining(c, BasicSkill.Melee, SkillTraining.Master)); // no skipping
            Assert.IsTrue(Advancement.TrySetTraining(c, BasicSkill.Melee, SkillTraining.Expert));  // level 12 ≥ 9
            Assert.IsFalse(Advancement.TrySetTraining(c, BasicSkill.Melee, SkillTraining.Master)); // needs level 18

            c.Skills.SetBasic(BasicSkill.Melee, 5); // level 20
            Assert.IsTrue(Advancement.TrySetTraining(c, BasicSkill.Melee, SkillTraining.Master));
            Assert.AreEqual(SkillTraining.Master, c.Skills.BasicTraining(BasicSkill.Melee));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void PackedSkills_RoundTrip_AndDecodeEngineBits()
        {
            var c = MakeNpc(out var go, 0);
            c.Skills.SetBasic(BasicSkill.Bow, 4);
            c.Skills.SetBasicTraining(BasicSkill.Bow, SkillTraining.Expert);

            int[] packed = c.Skills.PackedBasic();
            Assert.AreEqual(4 | (2 << 6), packed[(int)BasicSkill.Bow]);

            var c2 = MakeNpc(out var go2, 0);
            c2.Skills.LoadBasic(packed);
            Assert.AreEqual(4, c2.Skills.Basic(BasicSkill.Bow));
            Assert.AreEqual(SkillTraining.Expert, c2.Skills.BasicTraining(BasicSkill.Bow));

            // Legacy saves stored 0–20 "ranks" — they clamp to the 5-point scale.
            c2.Skills.LoadBasic(new[] { 20 });
            Assert.AreEqual(5, c2.Skills.Basic(BasicSkill.Bow));
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(go2);
        }

    }
}
