using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SpellTargetMatcherTests
    {
        private GameObject _casterGo, _targetGo;
        private WorldObject _caster, _target;

        [SetUp]
        public void SetUp()
        {
            _casterGo = new GameObject("caster");
            _targetGo = new GameObject("target");
            _caster = _casterGo.AddComponent<WorldObject>();
            _target = _targetGo.AddComponent<WorldObject>();
            _caster.Type = ObjectType.Pc;
            _target.Type = ObjectType.Npc;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_casterGo);
            Object.DestroyImmediate(_targetGo);
        }

        [Test]
        public void RequiredFlagsRequireEveryBitAndForbiddenFlagsRejectAnyBit()
        {
            var rule = new SpellTargetParameters { Flags = SpellTargetFlags.Object, RequiredSpellFlags = 5, ExcludedSpellFlags = 8 };
            _target.SpellFlags = 1;
            Assert.IsFalse(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
            _target.SpellFlags = 5;
            Assert.IsTrue(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
            _target.SpellFlags = 13;
            Assert.IsFalse(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
        }

        [Test]
        public void NoSelfChecksActualCasterAndItemSource()
        {
            var rule = new SpellTargetParameters { Flags = SpellTargetFlags.Object | SpellTargetFlags.ObjNoSelf };
            Assert.IsFalse(SpellTargetMatcher.Matches(rule, _target, _target, _caster));
            Assert.IsFalse(SpellTargetMatcher.Matches(rule, _caster, _target, _caster));
            Assert.IsTrue(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
        }

        [Test]
        public void CorpseAndAnimalFiltersUseHpAndNativeCritterBits()
        {
            var rule = new SpellTargetParameters
            {
                Flags = SpellTargetFlags.Object | SpellTargetFlags.ObjTCritter
                | SpellTargetFlags.ObjStCritterDead | SpellTargetFlags.ObjNoStCritterAnimal
            };
            _target.EnsureCritter().Stats.HpDamage = _target.Critter.Stats.MaxHp;
            Assert.IsFalse(_target.IsDead); // Damage can precede the world's death finalization.
            Assert.IsTrue(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
            _target.CritterFlags = WorldObject.OcfAnimal;
            Assert.IsFalse(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
        }

        [Test]
        public void AlignmentAndPartyFiltersAreDataDriven()
        {
            var rule = new SpellTargetParameters
            {
                Flags = SpellTargetFlags.Object | SpellTargetFlags.ObjTCritter
                | SpellTargetFlags.ObjStCritterGood | SpellTargetFlags.NonPartyCritters
            };
            _target.StatBase = new int[28];
            _target.StatBase[19] = -1;
            Assert.IsFalse(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
            _target.StatBase[19] = 0;
            Assert.IsTrue(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
            Assert.IsFalse(SpellTargetMatcher.Matches(rule, _target, _caster, _caster, sameParty: true, isParty: true));
        }

        [Test]
        public void PortalOrContainerFilterAcceptsBothAndRejectsCritters()
        {
            var rule = new SpellTargetParameters { Flags = SpellTargetFlags.Object | SpellTargetFlags.ObjTPortal | SpellTargetFlags.ObjTContainer };
            Assert.IsFalse(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
            _target.Type = ObjectType.Portal;
            Assert.IsTrue(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
            _target.Type = ObjectType.Container;
            Assert.IsTrue(SpellTargetMatcher.Matches(rule, _target, _caster, _caster));
        }
    }
}
