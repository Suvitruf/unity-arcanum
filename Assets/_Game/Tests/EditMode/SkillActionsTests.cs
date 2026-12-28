using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Arcanum.Formats.Tests
{
    public sealed class SkillActionsTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private sealed class Rolls : System.Random
        {
            private readonly Queue<int> _values;
            public Rolls(params int[] values) { _values = new Queue<int>(values); }
            public override int Next(int minValue, int maxValue)
            {
                Assert.That(_values, Is.Not.Empty, "Unexpected native roll");
                int value = _values.Dequeue();
                Assert.That(value, Is.InRange(minValue, maxValue - 1));
                return value;
            }
        }
        private WorldObject Body(ObjectType type = ObjectType.Npc)
        {
            var go = new GameObject(type.ToString()); _objects.Add(go);
            WorldObject body = go.AddComponent<WorldObject>(); body.Type = type; body.Oid = Guid.NewGuid().ToString();
            if (type == ObjectType.Npc)
            {
                Critter actor = body.EnsureCritter();
                for (int i = 0; i < 8; i++) actor.Stats.SetBase((Stat)i, 18);
            }
            return body;
        }
        [TearDown] public void TearDown() { foreach (GameObject go in _objects) if (go) Object.DestroyImmediate(go); _objects.Clear(); }

        [Test]
        public void ScriptModifierIsCountedTwiceAtNativeRollBoundary()
        {
            Critter source = Body().Critter; WorldObject target = Body();
            source.Skills.SetBasic(BasicSkill.Heal, 2); // level 8, effectiveness 40
            SkillActionResult result = SkillActions.Invoke(source, target, null, 10, 7, null, new Rolls(30, 100));
            Assert.IsTrue(result.Processed); Assert.IsFalse(result.Success);
            Assert.AreEqual(40, result.Effectiveness); Assert.AreEqual(14, result.Difficulty);
        }

        // skill.c:2008 — the trap payload runs only for an invocation flagged 0x04 (the skill bar).
        [Test]
        public void DisarmPayloadRunsOnlyForTheSkillBarsInvocation()
        {
            Critter source = Body().Critter; WorldObject chest = Body(ObjectType.Container);
            source.Skills.SetTech(TechSkill.DisarmTraps, 3); // level 12, effectiveness 4 * 12 + 20 = 68
            int handled = 0, reported = 0;
            var environment = new SkillActionEnvironment
            {
                Luminance = obj => null,
                DisarmTrap = (Critter who, WorldObject trap, ref bool success, ref bool critical) => handled++,
                DisarmAttempt = (who, trap, disarmed) => reported++,
            };
            SkillActions.Invoke(source, chest, null, 15, 0, environment, new Rolls(1, 100));
            Assert.AreEqual(0, handled);
            SkillActionResult result = SkillActions.Invoke(source, chest, null, 15, 0, environment, new Rolls(68, 100), disarm: true);
            Assert.IsTrue(result.Success); Assert.AreEqual(68, result.Effectiveness);
            Assert.AreEqual(1, handled); Assert.AreEqual(1, reported);
        }

        [Test]
        public void TheTrapMayOverruleTheDisarmRoll()
        {
            // trap_handle_disarm fails the use outright when it is no trap, or one nobody has spotted.
            Critter source = Body().Critter; WorldObject chest = Body(ObjectType.Container);
            source.Skills.SetTech(TechSkill.DisarmTraps, 3);
            bool reportedSuccess = true;
            var environment = new SkillActionEnvironment
            {
                Luminance = obj => null,
                DisarmTrap = (Critter who, WorldObject trap, ref bool success, ref bool critical) => success = critical = false,
                DisarmAttempt = (who, trap, disarmed) => reportedSuccess = disarmed,
            };
            SkillActionResult result = SkillActions.Invoke(source, chest, null, 15, 0, environment, new Rolls(1, 1), disarm: true);
            Assert.IsFalse(result.Success); Assert.IsFalse(result.Critical); Assert.IsFalse(reportedSuccess);
        }

        [Test]
        public void AMasterWhoFailsWithoutACriticalRollsOnceMore()
        {
            Critter source = Body().Critter; WorldObject chest = Body(ObjectType.Container);
            source.Skills.SetTech(TechSkill.DisarmTraps, 3); // effectiveness 68
            var environment = new SkillActionEnvironment { Luminance = obj => null };
            // 90 fails; the critical roll of 100 misses the failure chance (100 - 68) / 2 = 16.
            Assert.IsFalse(SkillActions.Invoke(source, chest, null, 15, 0, environment, new Rolls(90, 100), disarm: true).Success);
            source.Skills.SetTechTraining(TechSkill.DisarmTraps, SkillTraining.Master);
            Assert.IsTrue(SkillActions.Invoke(source, chest, null, 15, 0, environment, new Rolls(90, 100, 50), disarm: true).Success);
            // A critical failure gets no second roll.
            Assert.IsFalse(SkillActions.Invoke(source, chest, null, 15, 0, environment, new Rolls(90, 1), disarm: true).Success);
        }

        // skill_pick_best_follower (0x4C9050): strictly better only; ties keep the PC, then the earlier follower.
        [Test]
        public void TheBestOfThePartyTakesTheSkillOnlyWhenStrictlyBetter()
        {
            Critter pc = Body().Critter, equal = Body().Critter, better = Body().Critter, alsoBetter = Body().Critter;
            WorldObject chest = Body(ObjectType.Container);
            var environment = new SkillActionEnvironment { Luminance = obj => null };
            pc.Skills.SetTech(TechSkill.DisarmTraps, 2);
            equal.Skills.SetTech(TechSkill.DisarmTraps, 2);
            better.Skills.SetTech(TechSkill.DisarmTraps, 3);     // 68 against the PC's 52
            alsoBetter.Skills.SetTech(TechSkill.DisarmTraps, 3);
            Assert.AreSame(pc, SkillActions.PickBestFollower(pc, new[] { equal }, chest, null, 15, environment));
            Assert.AreSame(better, SkillActions.PickBestFollower(pc, new[] { equal, better, alsoBetter }, chest, null, 15, environment));
            // The difficulty of the use counts: blinded, 68 - 30 loses to the PC's 52.
            better.Body.CritterFlags |= 0x80; alsoBetter.Body.CritterFlags |= 0x80; // OCF_BLINDED: +30
            Assert.AreSame(pc, SkillActions.PickBestFollower(pc, new[] { better, alsoBetter }, chest, null, 15, environment));
        }

        // skill.c:825 and 1316 (retail 0x4C6389, 0x4C6A82): the local player's effectiveness gains a half
        // on easy and loses a quarter on hard, in whole numbers, before the cap at 95.
        [TestCase(GameDifficulty.Easy, 2, 60)]    // heal: 5 x 8 = 40
        [TestCase(GameDifficulty.Normal, 2, 40)]
        [TestCase(GameDifficulty.Hard, 2, 30)]
        [TestCase(GameDifficulty.Easy, 4, 95)]    // 80 becomes 120, capped
        [TestCase(GameDifficulty.Hard, 4, 60)]    // 80 loses 20
        public void DifficultyScalesTheLocalPlayersEffectiveness(GameDifficulty difficulty, int points, int expected)
        {
            WorldObject body = Body(ObjectType.Pc);
            var pc = new PlayerCharacter(body, CritterStats.Default()) { DifficultySource = () => difficulty };
            body.Critter = pc;
            for (int i = 0; i < 8; i++) pc.Stats.SetBase((Stat)i, 18);
            pc.Skills.SetBasic(BasicSkill.Heal, points);
            pc.Skills.SetTech(TechSkill.PickLocks, points);

            Assert.AreEqual(expected, SkillActions.Effectiveness(pc, 10, null));
            // A technological skill takes the same step: 6 x level, pick locks.
            int level = SkillActions.Level(pc, 14);
            Assert.AreEqual(Math.Min(95, GameDifficultyRules.Scale(6 * level, difficulty)), SkillActions.Effectiveness(pc, 14, null));
        }

        [Test]
        public void DifficultyLeavesOtherCharactersAlone()
        {
            Critter npc = Body().Critter;
            WorldObject body = Body(ObjectType.Pc);
            var remote = new PlayerCharacter(body, CritterStats.Default(), isLocal: false) { DifficultySource = () => GameDifficulty.Easy };
            body.Critter = remote;
            for (int i = 0; i < 8; i++) remote.Stats.SetBase((Stat)i, 18);
            npc.Skills.SetBasic(BasicSkill.Heal, 2);
            remote.Skills.SetBasic(BasicSkill.Heal, 2);

            Assert.AreEqual(40, SkillActions.Effectiveness(npc, 10, null));
            Assert.AreEqual(40, SkillActions.Effectiveness(remote, 10, null));
        }

        [Test]
        public void MissingLightOmitsOnlyUnavailableContributionAndStillExecutes()
        {
            Critter source = Body().Critter; WorldObject door = Body(ObjectType.Portal); door.Locked = true;
            source.Skills.SetTech(TechSkill.PickLocks, 3);
            var environment = new SkillActionEnvironment { Luminance = obj => null, SetLocked = (obj, value) => obj.Locked = value };
            SkillActionResult result = SkillActions.Invoke(source, door, null, 14, 0, environment, new Rolls(1, 100));
            Assert.IsTrue(result.Processed); Assert.IsTrue(result.Success); Assert.IsFalse(door.Locked);
            Assert.AreEqual(0, result.Difficulty);
        }

        [TestCase(SkillTraining.None, 30)]
        [TestCase(SkillTraining.Expert, 0)]
        public void AuthoredDarknessPenaltyAndExpertLockpickExemption(SkillTraining training, int expected)
        {
            Critter source = Body().Critter; WorldObject target = Body(ObjectType.Portal);
            source.Skills.SetTechTraining(TechSkill.PickLocks, training);
            Assert.IsTrue(SkillActions.TryDifficulty(source, target, null, 14, 0,
                new SkillActionEnvironment { Luminance = obj => 0 }, out int difficulty));
            Assert.AreEqual(expected, difficulty);
        }

        [Test]
        public void MasterLockpickHalvesPositiveDifficultyAndUsesToolBonus()
        {
            Critter source = Body().Critter; WorldObject door = Body(ObjectType.Portal), tool = Body(ObjectType.Generic);
            source.Skills.SetTechTraining(TechSkill.PickLocks, SkillTraining.Master);
            door.LockDifficulty = 31; tool.GenericFlags = 2; tool.GenericUsageBonus = 12;
            SkillActions.TryDifficulty(source, door, tool, 14, 4, null, out int difficulty);
            Assert.AreEqual(7, difficulty); // modifier4 + lock15 - tool12
        }

        [Test]
        public void ATrapOnTheGroundIsAsHardToDisarmAsItsDataSay()
        {
            Critter source = Body().Critter; WorldObject trap = Body(ObjectType.Trap), chest = Body(ObjectType.Container);
            trap.TrapDifficulty = chest.TrapDifficulty = 25;
            SkillActions.TryDifficulty(source, trap, null, 15, 4, null, out int onTheGround);
            SkillActions.TryDifficulty(source, chest, null, 15, 4, null, out int onAChest);
            Assert.AreEqual(new[] { 29, 4 }, new[] { onTheGround, onAChest });
        }

        [Test]
        public void CombatSkillInvocationAppliesArmorAndPerceptionDistance()
        {
            Critter source = Body().Critter; WorldObject target = Body();
            source.Stats.SetBase(Stat.Perception, 8); source.Skills.SetBasic(BasicSkill.Bow, 2);
            target.Tile = new Vector2Int(6, 0); // 6 - perception/2 = 2 -> 10 points
            SkillActions.TryDifficulty(source, target, null, 0, 0,
                new SkillActionEnvironment { TargetUnaware = (a, b) => false }, out int difficulty);
            Assert.AreEqual(12, difficulty); // effectiveness65 * (AC8/2) / 100 = 2
        }

        [TestCase(SkillTraining.None, 5, true)]
        [TestCase(SkillTraining.Expert, 1, false)]
        public void HealCriticalFailureUsesChargesAndExpertProtection(SkillTraining training, int spent, bool critical)
        {
            Critter source = Body().Critter; WorldObject patient = Body(), tool = Body(ObjectType.Generic);
            source.Skills.SetBasicTraining(BasicSkill.Heal, training);
            tool.GenericFlags = 8; tool.GenericUsageCountRemaining = 8;
            SkillActionResult result = SkillActions.Invoke(source, patient, tool, 10, 0, null, new Rolls(100, 1));
            Assert.IsFalse(result.Success); Assert.AreEqual(critical, result.Critical);
            Assert.AreEqual(8 - spent, tool.GenericUsageCountRemaining);
        }

        // Retail calls every repair a success as the case begins (0x4C7BDC): the roll decides nothing.
        [Test]
        public void RepairRestoresNativeAmountAndSucceedsWhateverTheRoll()
        {
            Critter source = Body().Critter; WorldObject item = Body(ObjectType.Weapon);
            source.Skills.SetTech(TechSkill.Repair, 2); item.HpPoints = 100; item.HpDamage = 60;
            var said = new List<bool>();
            var environment = new SkillActionEnvironment { RepairAttempt = (who, what, mended) => said.Add(mended) };
            SkillActionResult result = SkillActions.Invoke(source, item, null, 12, 0, environment, new Rolls(100, 100));
            Assert.IsTrue(result.Success); Assert.AreEqual(28, item.HpDamage); Assert.AreEqual(-10, item.HpAdjustment);
            Assert.AreEqual(new[] { true }, said);
        }

        // skill.c:1899: a repair of nothing is the one failure — and the item still loses of its most.
        [Test]
        public void RepairWithNoSkillFailsAndStillWearsTheItem()
        {
            Critter source = Body().Critter; WorldObject item = Body(ObjectType.Weapon);
            item.HpPoints = 100; item.HpDamage = 60;
            var said = new List<bool>();
            var environment = new SkillActionEnvironment { RepairAttempt = (who, what, mended) => said.Add(mended) };
            SkillActionResult result = SkillActions.Invoke(source, item, null, 12, 0, environment, new Rolls(1, 1));
            Assert.IsFalse(result.Success); Assert.AreEqual(60, item.HpDamage); Assert.AreEqual(-10, item.HpAdjustment);
            Assert.AreEqual(new[] { false }, said);
        }

        [TestCase(SkillTraining.Apprentice, -5)]
        [TestCase(SkillTraining.Expert, -1)]
        [TestCase(SkillTraining.Master, 0)]
        public void RepairWearsTheItemByTraining(SkillTraining training, int adjustment)
        {
            Critter source = Body().Critter; WorldObject item = Body(ObjectType.Weapon);
            source.Skills.SetTech(TechSkill.Repair, 2); source.Skills.SetTechTraining(TechSkill.Repair, training);
            item.HpPoints = 100; item.HpDamage = 60;
            SkillActions.Invoke(source, item, null, 12, 0, null, new Rolls(100, 1));
            Assert.AreEqual(adjustment, item.HpAdjustment);
        }

        // skill.c:1880: an undamaged item is refused; so is a broken one (its damage reads zero) for
        // anybody but a Master, who mends it at the cost of a twentieth of its most.
        [Test]
        public void RepairRefusesWhatNeedsNone()
        {
            Critter source = Body().Critter; WorldObject whole = Body(ObjectType.Weapon), broken = Body(ObjectType.Weapon);
            source.Skills.SetTech(TechSkill.Repair, 2);
            whole.HpPoints = 100; broken.HpPoints = 100;
            broken.ArtId = ObjectBreakage.WithItemArtDestroyed((uint)Arcanum.Formats.Art.ArtId.TypeItem << 28, true);
            int refused = 0, worked = 0;
            var environment = new SkillActionEnvironment
            {
                NoRepair = (who, what) => refused++,
                RepairAttempt = (who, what, mended) => worked++,
            };
            SkillActions.Invoke(source, whole, null, 12, 0, environment, new Rolls(1, 1));
            SkillActions.Invoke(source, broken, null, 12, 0, environment, new Rolls(1, 1));
            Assert.AreEqual(2, refused); Assert.AreEqual(0, worked);
            Assert.AreEqual(0, whole.HpAdjustment);
            Assert.IsTrue(ObjectBreakage.IsItemArtDestroyed(broken.ArtId));

            source.Skills.SetTechTraining(TechSkill.Repair, SkillTraining.Master);
            SkillActions.Invoke(source, broken, null, 12, 0, environment, new Rolls(1, 1));
            Assert.IsFalse(ObjectBreakage.IsItemArtDestroyed(broken.ArtId));
            Assert.AreEqual(-5, broken.HpAdjustment); Assert.AreEqual(1, worked);
        }

        [Test]
        public void HealingCannotRepairObjectsOrResurrectCorpses()
        {
            Critter source = Body().Critter; WorldObject item = Body(ObjectType.Weapon), corpse = Body();
            source.Skills.SetBasic(BasicSkill.Heal, 5); source.Skills.SetBasicTraining(BasicSkill.Heal, SkillTraining.Master);
            item.HpDamage = 20; corpse.IsDead = true; corpse.Critter.Stats.HpDamage = corpse.Critter.Stats.MaxHp;
            SkillActions.Invoke(source, item, null, 10, 0, null, new Rolls(1, 100));
            SkillActions.Invoke(source, corpse, null, 10, 0, null, new Rolls(1, 100));
            Assert.AreEqual(20, item.HpDamage); Assert.AreEqual(0, corpse.Critter.Stats.Hp);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void GoldTheftRequestsAtMost100AndMarksVictimOnlyAfterTransfer(bool allow)
        {
            Critter thief = Body().Critter; WorldObject victim = Body(), purse = Body(ObjectType.Gold);
            thief.Skills.SetBasic(BasicSkill.PickPocket, 5);
            victim.Critter.Stats.SetBase(Stat.Perception, 1);
            purse.ParentOid = victim.Oid; purse.GoldQuantity = 257;
            int requested = 0;
            var environment = new SkillActionEnvironment
            {
                TargetUnaware = (a, b) => false,
                TransferGold = (from, to, item, count) => { Assert.AreSame(purse, item); requested = count; return allow; }
            };
            SkillActionResult result = SkillActions.Invoke(thief, victim, purse, 5, 0, environment, new Rolls(1, 100));
            Assert.AreEqual(100, requested); Assert.AreEqual(allow, result.Success);
            Assert.AreEqual(allow ? 1u : 0u, victim.CritterFlags2 & 1u);
        }

        [TestCase(SkillTraining.None, 1)]
        [TestCase(SkillTraining.Apprentice, 0)]
        public void OrdinaryTheftFailureDetectionHonorsApprenticeTraining(SkillTraining training, int caught)
        {
            Critter thief = Body().Critter; WorldObject victim = Body(), purse = Body(ObjectType.Gold);
            thief.Skills.SetBasicTraining(BasicSkill.PickPocket, training);
            purse.ParentOid = victim.Oid; purse.GoldQuantity = 100;
            int calls = 0;
            var environment = new SkillActionEnvironment { TargetUnaware = (a, b) => false, CaughtStealing = (a, b, item) => calls++ };
            SkillActions.Invoke(thief, victim, purse, 5, 0, environment,
                training == SkillTraining.None ? new Rolls(100, 100, 1) : new Rolls(100, 100));
            Assert.AreEqual(caught, calls);
        }

        // skill.c:1700 (retail 0x4C7735): planting is the same roll with the item going the other way;
        // it leaves no mark on the victim and costs no alignment.
        [Test]
        public void PlantingSlipsThePlantersItemToTheTarget()
        {
            WorldObject thief = Body(), victim = Body(), item = Body(ObjectType.Generic);
            thief.Critter.Skills.SetBasic(BasicSkill.PickPocket, 5);
            victim.Critter.Stats.SetBase(Stat.Perception, 1);
            item.ParentOid = thief.Oid;
            WorldObject receiver = null;
            var said = new List<bool>();
            var environment = new SkillActionEnvironment
            {
                TargetUnaware = (a, b) => false,
                TransferItem = (what, holder) => { receiver = holder; return true; },
                TheftAttempt = (who, whom, what, done) => said.Add(done),
            };
            SkillActionResult result = SkillActions.Invoke(thief.Critter, victim, item, 5, 0, environment, new Rolls(1, 100), plant: true);
            Assert.IsTrue(result.Success); Assert.AreSame(victim, receiver);
            Assert.AreEqual(0u, victim.CritterFlags2 & 1u);
            Assert.AreEqual(new[] { true }, said);
        }

        // Retail 0x4C7759: an item that is not the planter's cannot be planted (arcanum-ce lets the
        // success stand).
        [Test]
        public void PlantingAnItemOfSomebodyElseFails()
        {
            WorldObject thief = Body(), victim = Body(), item = Body(ObjectType.Generic);
            thief.Critter.Skills.SetBasic(BasicSkill.PickPocket, 5);
            victim.Critter.Stats.SetBase(Stat.Perception, 1);
            item.ParentOid = victim.Oid;
            int moves = 0, caught = 0;
            var environment = new SkillActionEnvironment
            {
                TargetUnaware = (a, b) => false,
                TransferItem = (what, holder) => { moves++; return true; },
                CaughtStealing = (a, b, what) => caught++,
            };
            SkillActionResult result = SkillActions.Invoke(thief.Critter, victim, item, 5, 0, environment, new Rolls(1, 100), plant: true);
            Assert.IsFalse(result.Success); Assert.AreEqual(0, moves); Assert.AreEqual(0, caught);
        }

        // skill.c:1745: a Master is never caught planting — a critical failure included; taking is
        // another matter.
        [TestCase(true, 0)]
        [TestCase(false, 1)]
        public void MasterIsNeverCaughtPlanting(bool plant, int caught)
        {
            WorldObject thief = Body(), victim = Body(), item = Body(ObjectType.Generic);
            thief.Critter.Skills.SetBasicTraining(BasicSkill.PickPocket, SkillTraining.Master);
            item.ParentOid = plant ? thief.Oid : victim.Oid;
            int calls = 0;
            var environment = new SkillActionEnvironment { TargetUnaware = (a, b) => false, CaughtStealing = (a, b, what) => calls++ };
            SkillActions.Invoke(thief.Critter, victim, item, 5, 0, environment, new Rolls(100, 1), plant: plant);
            Assert.AreEqual(caught, calls);
        }

        [TestCase(800, 500, 775)]
        [TestCase(-590, 500, -600)]
        [TestCase(-700, 500, -700)]
        [TestCase(0, -500, 0)]
        [TestCase(-500, -500, -525)]
        [TestCase(-550, -500, -575)]
        [TestCase(20, 19, 20)]
        public void KillAdjustmentDependsOnBothAlignmentsAndStopsAtTheVictimLimit(int own, int other, int result)
        {
            var pc = new PlayerCharacter(Body(ObjectType.Pc), CritterStats.Default());
            pc.Story.Alignment = own;
            WorldObject victim = Body();
            victim.StatBase = new int[20];
            victim.StatBase[19] = other;
            SkillActions.AdjustAlignment(pc, victim.Critter, kill: true);
            Assert.AreEqual(result, pc.Story.Alignment);
        }

        // sub_45DC90 (retail 0x45DCE2): robbing the good costs a fortieth of the victim's alignment, and
        // the fall stops at -100 less that alignment — not, as in arcanum-ce, at the alignment less 100,
        // which would leave a thief of 800 untouched.
        [Test]
        public void TheftFromTheGoodLowersTheThief()
        {
            WorldObject thief = Body(), victim = Body(), item = Body(ObjectType.Generic);
            thief.Critter.Skills.SetBasic(BasicSkill.PickPocket, 5);
            victim.Critter.Stats.SetBase(Stat.Perception, 1);
            var alignment = new int[20];
            alignment[19] = 800; thief.StatBase = (int[])alignment.Clone();
            alignment[19] = 500; victim.StatBase = (int[])alignment.Clone();
            item.ParentOid = victim.Oid;
            var environment = new SkillActionEnvironment { TargetUnaware = (a, b) => false, TransferItem = (what, holder) => true };
            SkillActions.Invoke(thief.Critter, victim, item, 5, 0, environment, new Rolls(1, 100));
            Assert.AreEqual(788, thief.StatBase[19]);
        }
    }
}
