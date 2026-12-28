using System;
using System.Collections.Generic;
using Arcanum.Magick;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>One thing is aimed at a time: whatever is taken up puts the last one away, all of it.</summary>
    public class TargetingTests
    {
        private readonly List<GameObject> _made = new List<GameObject>();
        private Targeting _targeting;

        [SetUp]
        public void SetUp() => _targeting = new Targeting();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject made in _made)
                if (made) UnityEngine.Object.DestroyImmediate(made);
            _made.Clear();
        }

        private WorldObject Thing()
        {
            var made = new GameObject("thing");
            _made.Add(made);
            return made.AddComponent<WorldObject>();
        }

        private static Spell SpellOf(ulong flags = SpellTargetFlags.Object, SpellTarget target = SpellTarget.Other, int radius = 0)
        {
            var spell = new Spell
            {
                Target = target,
                AoeRadius = radius,
            };
            spell.StageTargets[(int)SpellStage.Begin] = new SpellTargetParameters { Flags = flags };
            return spell;
        }

        private void Aim(AimMode mode)
        {
            switch (mode)
            {
                case AimMode.Spell: _targeting.AimSpell(SpellOf(), Thing()); break;
                case AimMode.Throw: _targeting.AimThrow(Thing(), 3); break;
                case AimMode.Item: _targeting.AimItem(Thing()); break;
                case AimMode.Skill: _targeting.AimSkill(2); break;
                case AimMode.Repair: _targeting.AimRepair(); break;
                case AimMode.Order: _targeting.AimOrder(Thing(), FollowerCommand.Attack, true); break;
                default: throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        [Test]
        public void WhatIsTakenUpPutsTheLastOneAway(
            [Values(AimMode.Spell, AimMode.Throw, AimMode.Item, AimMode.Skill, AimMode.Repair, AimMode.Order)] AimMode first,
            [Values(AimMode.Spell, AimMode.Throw, AimMode.Item, AimMode.Skill, AimMode.Repair, AimMode.Order)] AimMode second)
        {
            Aim(first);
            Assert.AreEqual(first, _targeting.Mode);
            Aim(second);

            Assert.AreEqual(second, _targeting.Mode);
            Assert.IsTrue(_targeting.IsOn);
            Assert.AreEqual(second == AimMode.Spell, _targeting.Spell != null);
            Assert.AreEqual(second == AimMode.Spell || second == AimMode.Throw || second == AimMode.Item, (bool)_targeting.Item);
            Assert.AreEqual(second == AimMode.Throw ? 3 : 0, _targeting.Quantity);
            Assert.AreEqual(second == AimMode.Skill ? 2 : -1, _targeting.SkillButton);
            Assert.AreEqual(second == AimMode.Order, (bool)_targeting.Follower);
            Assert.AreEqual(second == AimMode.Order, _targeting.TakesAnyObject);
            Assert.AreEqual(second == AimMode.Repair, _targeting.IsAtPack);
        }

        [Test]
        public void CancellingLeavesNothing(
            [Values(AimMode.Spell, AimMode.Throw, AimMode.Item, AimMode.Skill, AimMode.Repair, AimMode.Order)] AimMode mode)
        {
            Aim(mode);
            _targeting.Cancel();
            Assert.AreEqual(AimMode.None, _targeting.Mode);
            Assert.IsFalse(_targeting.IsOn);
            Assert.IsNull(_targeting.Spell);
            Assert.IsFalse(_targeting.Item || _targeting.Follower);
        }

        // An item used up, or a follower who died away, while the pointer waits.
        [TestCase(AimMode.Spell)]
        [TestCase(AimMode.Throw)]
        [TestCase(AimMode.Item)]
        [TestCase(AimMode.Order)]
        public void TheAimIsOverWithWhatItHangsOn(AimMode mode)
        {
            Aim(mode);
            UnityEngine.Object.DestroyImmediate(_made[0]);
            Assert.AreEqual(AimMode.None, _targeting.Mode);
        }

        [Test]
        public void ASpellOfTheCasterHangsOnNothing()
        {
            _targeting.AimSpell(SpellOf(), null);
            Assert.AreEqual(AimMode.Spell, _targeting.Mode);
        }

        [Test]
        public void NothingAimedLeavesTheLastOne()
        {
            Aim(AimMode.Skill);
            _targeting.AimSpell(null, null);
            _targeting.AimItem(null);
            _targeting.AimThrow(null, 1);
            _targeting.AimOrder(null, FollowerCommand.Walk, false);
            Assert.AreEqual(AimMode.Skill, _targeting.Mode);
        }

        [TestCase(2, 2, true)]
        [TestCase(2, 3, false)]
        [TestCase(0, 0, true)]
        public void ASpellReachesAsFarAsItsRange(int range, int distance, bool isReached)
        {
            Spell spell = SpellOf();
            spell.Range = range;
            _targeting.AimSpell(spell, null);
            Assert.AreEqual(isReached, _targeting.Reaches(Vector2Int.one, Vector2Int.one + new Vector2Int(-distance, distance)));
            _targeting.Cancel();
            Assert.IsFalse(_targeting.Reaches(Vector2Int.one, Vector2Int.one));
        }

        [Test]
        public void ASpellSaysWhatItLandsOn()
        {
            _targeting.AimSpell(SpellOf(), null);
            Assert.IsFalse(_targeting.TakesGround || _targeting.IsAtPack);
            _targeting.AimSpell(SpellOf(target: SpellTarget.Location), null);
            Assert.IsTrue(_targeting.TakesGround);
            _targeting.AimSpell(SpellOf(radius: 2), null);
            Assert.IsTrue(_targeting.TakesGround);
            _targeting.AimSpell(SpellOf(SpellTargetFlags.ObjInven), null);
            Assert.IsTrue(_targeting.IsSpellAtPack && _targeting.IsAtPack);
            _targeting.AimRepair();
            Assert.IsTrue(_targeting.IsAtPack);
            Assert.IsFalse(_targeting.IsSpellAtPack || _targeting.TakesGround);
        }
    }
}
