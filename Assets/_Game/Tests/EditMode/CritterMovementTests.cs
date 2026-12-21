using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class CritterMovementTests
    {
        private WorldObject _actor, _item;
        private Critter _critter;

        [SetUp]
        public void SetUp()
        {
            _actor = new GameObject("walker").AddComponent<WorldObject>();
            _actor.Type = ObjectType.Npc;
            _critter = _actor.EnsureCritter();
            _critter.Stats.SetBase(Stat.Strength, 10);
            _item = new GameObject("load").AddComponent<WorldObject>();
            _item.transform.SetParent(_actor.transform);
            _actor.EnsureInventory().Add(_item);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_actor.gameObject);

        [Test]
        public void SixtyPercentOfCapacitySwitchesToWalking()
        {
            _item.Type = ObjectType.Armor;
            _item.Weight = 2999;
            Assert.IsTrue(CritterMovement.CanRun(_actor, _critter));
            _item.Weight++;
            Assert.IsFalse(CritterMovement.CanRun(_actor, _critter));
            _item.Type = ObjectType.Gold;
            Assert.IsTrue(CritterMovement.CanRun(_actor, _critter));
        }

        [Test]
        public void AmmunitionRoundsDownInGroupsOfFourAfterWeightAdjustment()
        {
            _item.Type = ObjectType.Ammo;
            _item.AmmoItemType = 1;
            _item.Weight = 1700;
            _item.ItemComplexity = 50;
            _item.MagicWeightAdjustment = -400;
            _item.AmmoQuantity = 7;
            Assert.IsTrue(CritterMovement.CanRun(_actor, _critter));
            _item.AmmoQuantity++;
            Assert.IsFalse(CritterMovement.CanRun(_actor, _critter));
            _critter.MagickAptitudeBase = 50;
            Assert.IsTrue(CritterMovement.CanRun(_actor, _critter));
        }

        [Test]
        public void ConcealedCritterNeedsMasterTrainingToRun()
        {
            _actor.CritterFlags |= 1;
            Assert.AreEqual(CritterMovement.StealthWalk, CritterMovement.Gait(_actor, _critter, true));
            _critter.Skills.SetBasicTraining(BasicSkill.Prowling, SkillTraining.Expert);
            Assert.AreEqual(CritterMovement.Walk, CritterMovement.Gait(_actor, _critter, true));
            _critter.Skills.SetBasicTraining(BasicSkill.Prowling, SkillTraining.Master);
            Assert.AreEqual(CritterMovement.Run, CritterMovement.Gait(_actor, _critter, true));
            Assert.AreEqual(CritterMovement.Walk, CritterMovement.Gait(_actor, _critter, false));
        }
    }
}
