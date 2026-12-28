using NUnit.Framework;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The engine's follower levelling (level.c): which level a follower moves to when the player
    /// levels, and how its auto-level scheme spends the points.</summary>
    public class AutoLevelTests
    {
        private const int NecroGood = 12;
        private const string Virgil =
            "necro_good 1, Heal 4, MaxHPS 36, Dodge 4, Melee 4, Picklock 4, Dodge 4, Melee 8, necro_good 2";

        private static AutoLevelSchemes Schemes(string own, string standard = null)
        {
            string text = "{91}Own {" + own + "}\n";
            if (standard != null) text += "{70}Standard {" + standard + "}\n";
            return new AutoLevelSchemes(MesReader.Read(text));
        }

        [Test]
        public void SchemeNamesUseTheSameNamespacesAsRules()
        {
            var schemes = new AutoLevelSchemes(MesReader.Read("{50}{st 10}"), MesReader.Read("{1}{in 11}"),
                MesReader.Read("{0}{Off}\n{1}{Ignored}\n{50}{Warrior}\n{199}{Last}\n{200}{Invalid}"),
                MesReader.Read("{1}{Custom}\n{50}{Ignored}"));
            CollectionAssert.AreEqual(new[] { 0, 1, 50, 199 }, schemes.Named);
            Assert.AreEqual("Custom", schemes.Name(1));
            Assert.AreEqual("Warrior", schemes.Name(50));
            Assert.AreEqual("in 11", schemes.RuleText(1));
            Assert.IsNull(schemes.Rule(0));
            Assert.IsNull(schemes.Rule(200));
            Assert.IsNull(schemes.Rule(199));
        }

        [Test]
        public void PlayerSchemeLearnsSpellsOnceAndKeepsSparePointsAndChoice()
        {
            var go = new GameObject("pc");
            try
            {
                var pc = new PlayerCharacter(go.AddComponent<WorldObject>(), CritterStats.Default());
                pc.Body.Critter = pc;
                pc.Body.PrototypeNumber = 16087;
                pc.BaseAge = 45;
                pc.Body.AutoLevelScheme = 91;
                pc.UnspentPoints = 3;
                var spells = new AutoLevelSpells
                {
                    CollegeLevel = college => Advancement.SpellCollegeLevel(pc, (Magick.MagickCollege)college),
                    ResolvePlayerSpell = id => new Magick.Spell { Id = id, Level = 1, MinWillpower = 6 },
                    MinWillpower = (college, rank) => 6
                };
                var rules = Schemes("conveyance 1", "st 20");
                Assert.IsFalse(AutoLevel.Apply(pc, 0, rules, spells, false));
                Assert.IsFalse(AutoLevel.Apply(pc, 999, rules, spells, false));
                Assert.IsTrue(AutoLevel.Apply(pc, 91, rules, spells, false));
                Assert.IsTrue(AutoLevel.Apply(pc, 91, rules, spells, false));
                Assert.AreEqual(2, pc.UnspentPoints);
                Assert.IsTrue(pc.Spells.Knows(0));
                Assert.AreEqual(1, pc.Body.SpellCollegeLevel(0));
                Assert.AreEqual(1, pc.BaseMagickPoints);
                var save = new PlayerSaveData();
                PlayerSaveMapper.Capture(pc, save);
                PlayerSaveMapper.Apply(new PlayerSaveData(), pc);
                Assert.AreEqual(0, pc.Body.AutoLevelScheme);
                Assert.AreEqual(0, pc.Body.PrototypeNumber);
                Assert.AreEqual(20, pc.BaseAge);
                PlayerSaveMapper.Apply(save.Clone(), pc);
                Assert.AreEqual(91, pc.Body.AutoLevelScheme);
                Assert.AreEqual(16087, pc.Body.PrototypeNumber);
                Assert.AreEqual(45, pc.BaseAge);
                Assert.IsTrue(pc.Spells.Knows(0));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [TestCase(499, 49, 499, 0, 49)]
        [TestCase(500, 50, 500, 2, 50)]
        [TestCase(509, 50, 509, 2, 50)]
        [TestCase(510, 50, 500, 2, 51)]
        [TestCase(999, 50, 500, 2, 51)]
        public void LastRowResetsExperienceWithoutAwardingAnotherLevel(int xp, int level, int retained, int points, int cursor)
        {
            var mes = new System.Text.StringBuilder();
            for (int i = 1; i <= 52; i++) mes.Append("{").Append(i).Append("}{").Append(i * 10).Append("}\n");
            var table = new LevelTable(MesReader.Read(mes.ToString()));
            var pc = new PlayerCharacter(null, CritterStats.Default()) { Level = 49, Xp = xp, UnspentPoints = 0 };
            int purchases = 0;
            Assert.AreEqual(level - 49, table.LevelUp(pc, out int followerLevel, _ => purchases++));
            Assert.AreEqual(50, table.MaxLevel);
            Assert.AreEqual(0, table.Threshold(1));
            Assert.AreEqual(level, pc.Level);
            Assert.AreEqual(level - 49, purchases);
            Assert.AreEqual(retained, pc.Xp);
            Assert.AreEqual(points, pc.UnspentPoints);
            Assert.AreEqual(cursor, followerLevel);
            Assert.AreEqual(table.Threshold(level + 1) - retained, table.Remaining(level, retained));
        }

        // The stock file's last rows: 49, 50 and the row the engine never awards.
        private static LevelTable StockEnd()
        {
            var mes = new System.Text.StringBuilder();
            for (int level = 1; level <= 48; level++) mes.Append($"{{{level}}}{{{(level == 48 ? 1161100 : level)}}}\n");
            return new LevelTable(MesReader.Read(mes.Append("{49}{1229000}\n{50}{1300000}\n{51}{1380000}").ToString()));
        }

        [TestCase(2100, 2600)] // the file has 2500 for level 3
        [TestCase(14700, 15700)] // 15800 for 21
        [TestCase(26800, 28300)] // 28300 for 31
        [TestCase(44600, 46800)] // 46900 for 41
        [TestCase(67900, 71000)] // 71000 for 50
        [TestCase(80000, 83600)]
        public void TheNextLevelCostsFourPercentMoreAndFourHundredTwelve(int cost, int next)
            => Assert.AreEqual(next, LevelTable.NextCost(cost));

        [Test]
        public void TheTableGoesOnPastItsLastRow()
        {
            LevelTable table = StockEnd();
            Assert.AreEqual(1300000, table.Threshold(50));
            Assert.AreEqual(1380000, table.Threshold(51), "a row of the file stays as it is");
            Assert.AreEqual(1463600, table.Threshold(52));
            Assert.AreEqual(1551000, table.Threshold(53));
            Assert.AreEqual(2281600, table.Threshold(60));
            Assert.AreEqual(14572800, table.Threshold(100));
            for (int level = 51; level <= table.LastLevel; level++)
                Assert.Greater(table.Threshold(level), table.Threshold(level - 1));
            Assert.AreEqual(223, table.LastLevel, "the last total the experience stat can hold");
            Assert.LessOrEqual(table.Threshold(table.LastLevel), 2000000000);
            Assert.AreEqual(50, table.MaxLevel);
        }

        [TestCase(1379999, 50, 2)]
        [TestCase(1380000, 51, 3)]
        [TestCase(1737700, 55, 8)] // 51 to 55 and the extra point of the 55th
        [TestCase(2000000000, 223, 0)]
        public void WithoutTheLimitLevelsGoOnAndNoExperienceIsLost(int xp, int level, int points)
        {
            LevelTable table = StockEnd();
            var pc = new PlayerCharacter(null, CritterStats.Default()) { Level = 49, Xp = xp, UnspentPoints = 0 };
            Assert.AreEqual(level - 49, table.LevelUp(pc, out int followerLevel, null, true));
            Assert.AreEqual(level, pc.Level);
            Assert.AreEqual(xp, pc.Xp);
            Assert.AreEqual(level, followerLevel);
            if (points > 0) Assert.AreEqual(points, pc.UnspentPoints);
            Assert.AreEqual(level == table.LastLevel ? 999999 : table.Threshold(level + 1) - xp, table.Remaining(level, xp, true));
        }

        [Test]
        public void ALevelPastTheLimitStaysWhenTheLimitComesBack()
        {
            LevelTable table = StockEnd();
            var pc = new PlayerCharacter(null, CritterStats.Default()) { Level = 53, Xp = 5000000, UnspentPoints = 0 };
            Assert.AreEqual(0, table.LevelUp(pc, out int followerLevel));
            Assert.AreEqual((53, 5000000, 53), (pc.Level, pc.Xp, followerLevel));
            Assert.AreEqual(999999, table.Remaining(53, 5000000));
        }

        [Test]
        public void ATableWithoutRowsHasNoSecondLevel()
        {
            Assert.AreEqual(1, new LevelTable(null).LastLevel);
            Assert.AreEqual(1, new LevelTable(MesReader.Read("{1}{0}")).LastLevel);
        }

        [Test]
        public void PlayerSpendsEachLevelsPointsBeforeReceivingTheNext()
        {
            var pc = new PlayerCharacter(null, CritterStats.Default()) { Level = 1, Xp = 30, UnspentPoints = 0 };
            var table = new LevelTable(MesReader.Read("{1}{0}\n{2}{10}\n{3}{20}\n{4}{30}"));
            var rules = Schemes("in 20");
            Assert.AreEqual(3, table.LevelUp(pc, c =>
            {
                Assert.AreEqual(1, c.UnspentPoints);
                AutoLevel.Apply(c, 91, rules, null, false);
            }));
            Assert.AreEqual(11, pc.Stats.Base(Stat.Intelligence));
            Assert.AreEqual(0, pc.UnspentPoints);
        }

        // A bodiless level-1 NPC with every stat at 8, and its college levels in a plain array.
        private static NpcCharacter Npc(out int[] colleges, out AutoLevelSpells spells)
        {
            var levels = new int[16];
            colleges = levels;
            spells = new AutoLevelSpells
            {
                CollegeLevel = college => levels[college],
                SetCollegeLevel = (college, level) => levels[college] = level,
                MinWillpower = (college, rank) => new[] { 6, 9, 12, 15, 18 }[rank - 1],
            };
            return new NpcCharacter(null, CritterStats.Default(), 0);
        }

        [Test]
        public void FollowerKeepsItsGapToThePlayer()
        {
            Assert.AreEqual(2, AutoLevel.FollowerLevel(1, 10, 11), "below the player: gains what the player gained");
            Assert.AreEqual(10, AutoLevel.FollowerLevel(1, 1, 10), "several levels at once");
            Assert.AreEqual(11, AutoLevel.FollowerLevel(10, 10, 11), "equal: stays equal");
        }

        [Test]
        public void HigherFollowerWaitsUntilOvertaken()
        {
            Assert.AreEqual(12, AutoLevel.FollowerLevel(12, 10, 11), "still above the player: no change");
            Assert.AreEqual(13, AutoLevel.FollowerLevel(12, 10, 13), "overtaken: set equal to the player");
        }

        [Test]
        public void FollowerLevelStopsAtFifty()
        {
            Assert.AreEqual(50, AutoLevel.FollowerLevel(49, 49, 51));
            Assert.AreEqual(51, AutoLevel.FollowerLevel(51, 10, 11), "already at the maximum: untouched");
        }

        [Test]
        public void WithoutTheLimitAFollowerGoesOnWithThePlayer()
        {
            Assert.AreEqual(51, AutoLevel.FollowerLevel(49, 49, 51, true));
            Assert.AreEqual(58, AutoLevel.FollowerLevel(55, 57, 60, true), "the gap is kept");
            Assert.AreEqual(60, AutoLevel.FollowerLevel(59, 57, 60, true), "overtaken: set equal to the player");
            Assert.AreEqual(62, AutoLevel.FollowerLevel(62, 57, 60, true), "still above the player: no change");
        }

        [Test]
        public void NoSchemeKeepsThePoints()
        {
            NpcCharacter npc = Npc(out _, out AutoLevelSpells spells);
            Assert.IsTrue(AutoLevel.LevelFollower(npc, 1, 5, 0, Schemes(Virgil), spells));
            Assert.AreEqual(5, npc.Level);
            Assert.AreEqual(5, npc.UnspentPoints, "levels 2-5: one point each, plus one at level 5");
            Assert.AreEqual(0, npc.Skills.Basic(BasicSkill.Heal));
        }

        [Test]
        public void VirgilSpendsOnePointPerLevelInSchemeOrder()
        {
            AutoLevelSchemes schemes = Schemes(Virgil);
            NpcCharacter npc = Npc(out int[] colleges, out AutoLevelSpells spells);

            AutoLevel.LevelFollower(npc, 1, 2, 91, schemes, spells);
            Assert.AreEqual(1, colleges[NecroGood], "level 2: the first white-necromancy spell");
            Assert.AreEqual(1, npc.BaseMagickPoints);
            Assert.AreEqual(0, npc.UnspentPoints);

            AutoLevel.LevelFollower(npc, 2, 3, 91, schemes, spells);
            Assert.AreEqual(4, Advancement.SkillLevel(npc, BasicSkill.Heal), "level 3: Heal 4");

            // Level 4: max hit points are already 36 (8 + 2·(8 + 4) + 4), so the point goes to Dodge.
            AutoLevel.LevelFollower(npc, 3, 4, 91, schemes, spells);
            Assert.AreEqual(36, npc.Stats.MaxHp);
            Assert.AreEqual(0, npc.Stats.HpPts);
            Assert.AreEqual(4, Advancement.SkillLevel(npc, BasicSkill.Dodge));
            Assert.AreEqual(0, npc.UnspentPoints);
        }

        [Test]
        public void SkillBlockedByItsStatBuysTheStatFirst()
        {
            // Dexterity 8 allows skill level 7: the second Melee point needs Dexterity 9.
            NpcCharacter npc = Npc(out _, out AutoLevelSpells spells);
            npc.UnspentPoints = 3;
            Assert.IsTrue(AutoLevel.Apply(npc, 91, Schemes("melee 8"), spells, isNpc: true));
            Assert.AreEqual(9, npc.Stats.Base(Stat.Dexterity));
            Assert.AreEqual(2, npc.Skills.Basic(BasicSkill.Melee));
            Assert.AreEqual(8, Advancement.SkillLevel(npc, BasicSkill.Melee));
            Assert.AreEqual(0, npc.UnspentPoints);
        }

        [Test]
        public void SpellAboveTheCritterLevelIsSkippedNotBlocking()
        {
            // The third spell of a college needs level 5; a level-1 critter skips it and buys the next entry.
            NpcCharacter npc = Npc(out int[] colleges, out AutoLevelSpells spells);
            colleges[NecroGood] = 2;
            npc.UnspentPoints = 1;
            AutoLevel.Apply(npc, 91, Schemes("necro_good 3, dodge 4"), spells, isNpc: true);
            Assert.AreEqual(2, colleges[NecroGood]);
            Assert.AreEqual(1, npc.Skills.Basic(BasicSkill.Dodge));
        }

        [Test]
        public void SpellNeedingWillpowerBuysWillpower()
        {
            // The second spell needs willpower 9; the point buys willpower and the rule then runs dry.
            NpcCharacter npc = Npc(out int[] colleges, out AutoLevelSpells spells);
            colleges[NecroGood] = 1;
            npc.UnspentPoints = 1;
            Assert.IsFalse(AutoLevel.Apply(npc, 91, Schemes("necro_good 2"), spells, isNpc: true));
            Assert.AreEqual(9, npc.Stats.Base(Stat.Willpower));
            Assert.AreEqual(1, colleges[NecroGood]);
            Assert.AreEqual(0, npc.UnspentPoints);
        }

        [Test]
        public void HitPointPurchaseAddsFourPerPoint()
        {
            NpcCharacter npc = Npc(out _, out AutoLevelSpells spells); // level 1: 30 max hit points
            npc.UnspentPoints = 5;
            AutoLevel.Apply(npc, 91, Schemes("maxhps 36"), spells, isNpc: true);
            Assert.AreEqual(2, npc.Stats.HpPts);
            Assert.AreEqual(38, npc.Stats.MaxHp);
            Assert.AreEqual(3, npc.UnspentPoints);
        }

        [Test]
        public void TechDegreeBlockedByIntelligenceBuysIntelligence()
        {
            // Degree 1 needs intelligence 5 (met at 8); degree 2 needs 8 (met); degree 3 needs 11.
            NpcCharacter npc = Npc(out _, out AutoLevelSpells spells);
            npc.UnspentPoints = 4;
            Assert.IsFalse(AutoLevel.Apply(npc, 91, Schemes("smithy 3"), spells, isNpc: true));
            Assert.AreEqual(2, npc.TechDegrees[(int)TechDiscipline.Smithy]);
            Assert.AreEqual(10, npc.Stats.Base(Stat.Intelligence));
            Assert.AreEqual(2, npc.BaseTechPoints);
        }

        [Test]
        public void FinishedNpcSchemeContinuesWithTheStandardOne()
        {
            NpcCharacter npc = Npc(out _, out AutoLevelSpells spells);
            npc.UnspentPoints = 2;
            AutoLevel.Apply(npc, 91, Schemes("dodge 4", "melee 4"), spells, isNpc: true);
            Assert.AreEqual(1, npc.Skills.Basic(BasicSkill.Dodge));
            Assert.AreEqual(1, npc.Skills.Basic(BasicSkill.Melee), "the standard NPC scheme takes over");

            NpcCharacter pc = Npc(out _, out spells);
            pc.UnspentPoints = 2;
            AutoLevel.Apply(pc, 91, Schemes("dodge 4", "melee 4"), spells, isNpc: false);
            Assert.AreEqual(0, pc.Skills.Basic(BasicSkill.Melee), "only NPCs fall through to it");
        }

        [Test]
        public void StatWithAPenaltyIsBoughtByItsBaseValue()
        {
            NpcCharacter npc = Npc(out _, out AutoLevelSpells spells);
            npc.Stats.SetAdjustment(Stat.Strength, -3);
            npc.UnspentPoints = 5;
            Assert.IsTrue(AutoLevel.Apply(npc, 91, Schemes("st 10, dodge 4"), spells, isNpc: true));
            Assert.AreEqual(10, npc.Stats.Base(Stat.Strength), "retail walks the base value, not the effective one");
            Assert.AreEqual(1, npc.Skills.Basic(BasicSkill.Dodge));
            Assert.AreEqual(2, npc.UnspentPoints);
        }

        [Test]
        public void StatAtItsCapIsSkipped()
        {
            NpcCharacter npc = Npc(out _, out AutoLevelSpells spells);
            npc.Stats.SetBase(Stat.Strength, 20);
            npc.UnspentPoints = 2;
            Assert.IsTrue(AutoLevel.Apply(npc, 91, Schemes("st 22, dodge 4"), spells, isNpc: true));
            Assert.AreEqual(20, npc.Stats.Base(Stat.Strength));
            Assert.AreEqual(1, npc.Skills.Basic(BasicSkill.Dodge));
            Assert.AreEqual(1, npc.UnspentPoints);
        }

        [Test]
        public void GrowthSurvivesASaveAndLeavesThePrototypeArraysAlone()
        {
            // The instance shares its arrays with the prototype it was created from.
            int[] protoStats = { 8, 8, 8, 8, 8, 8, 8, 8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 20, 1, 0 };
            int[] protoSpells = new int[25];
            var go = new GameObject("follower");
            var restoredGo = new GameObject("follower-restored");
            try
            {
                var body = go.AddComponent<WorldObject>();
                body.Type = ObjectType.Npc;
                body.StatBase = protoStats;
                body.SpellTech = protoSpells;
                body.AutoLevelScheme = 91;
                Critter critter = body.EnsureCritter();
                var spells = new AutoLevelSpells
                {
                    CollegeLevel = body.SpellCollegeLevel,
                    SetCollegeLevel = body.SetSpellCollegeLevel,
                    MinWillpower = (college, rank) => 6,
                };
                Assert.IsNull(CritterGrowthRecord.Capture(body), "an NPC that never levelled saves nothing");

                AutoLevel.LevelFollower(critter, 1, 4, body.AutoLevelScheme, Schemes(Virgil), spells);
                body.StoreCritterGrowth();
                Assert.AreEqual(1, protoStats[17], "the prototype's level is untouched");
                Assert.AreEqual(0, protoSpells[NecroGood], "the prototype's spells are untouched");
                Assert.AreEqual(4, body.StatBase[17]);
                Assert.AreEqual(1, body.SpellCollegeLevel(NecroGood));

                CritterGrowthRecord saved = CritterGrowthRecord.Capture(body);
                Assert.IsNotNull(saved);

                var restoredBody = restoredGo.AddComponent<WorldObject>();
                restoredBody.Type = ObjectType.Npc;
                restoredBody.StatBase = protoStats;
                restoredBody.SpellTech = protoSpells;
                saved.Restore(restoredBody);
                Critter restored = restoredBody.EnsureCritter();
                Assert.AreEqual(4, restored.Level);
                Assert.AreEqual(critter.Stats.MaxHp, restored.Stats.MaxHp);
                Assert.AreEqual(4, Advancement.SkillLevel(restored, BasicSkill.Heal));
                Assert.AreEqual(4, Advancement.SkillLevel(restored, BasicSkill.Dodge));
                Assert.AreEqual(1, restoredBody.SpellCollegeLevel(NecroGood));
                Assert.AreEqual(critter.UnspentPoints, restored.UnspentPoints);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(restoredGo);
            }
        }
    }
}
