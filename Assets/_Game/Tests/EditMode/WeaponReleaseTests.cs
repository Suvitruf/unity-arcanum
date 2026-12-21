using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class WeaponReleaseTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("weapon tests");

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private WorldObject Body(ObjectType type = ObjectType.Npc)
        {
            var obj = new GameObject("body");
            obj.transform.SetParent(_root.transform);
            var body = obj.AddComponent<WorldObject>();
            body.Type = type;
            return body;
        }

        [TestCase(SkillTraining.None, 1, false)]
        [TestCase(SkillTraining.Apprentice, 10, true)]
        [TestCase(SkillTraining.Apprentice, 11, false)]
        [TestCase(SkillTraining.Expert, 50, true)]
        [TestCase(SkillTraining.Expert, 51, false)]
        [TestCase(SkillTraining.Master, 100, true)]
        public void CriticalDodgeCanMakeTheAttackerFumble(SkillTraining training, int counterRoll, bool expectedFumble)
        {
            Critter actor = Body().EnsureCritter(), defender = Body().EnsureCritter();
            defender.Stats.SetBase(Stat.Dexterity, 20);
            defender.Skills.SetBasic(BasicSkill.Dodge, 5);
            defender.Skills.SetBasicTraining(BasicSkill.Dodge, training);
            var rolls = new Queue<int>(new[] { 1, 1, 1, 95, 4, counterRoll });
            AttackResult result = CombatMath.ResolveAttack(actor, defender, Weapon.Unarmed(),
                rng: (low, high) => rolls.Dequeue(), rollDamage: false);
            Assert.IsTrue(result.Dodged);
            Assert.IsFalse(result.Hit);
            Assert.AreEqual(expectedFumble, result.Critical);
            Assert.AreEqual(0, rolls.Count);
        }

        [TestCase(0, 0, true)]
        [TestCase(0x20, 0, false)]
        [TestCase(0x40, 0, false)]
        [TestCase(0, 0x10000, false)]
        public void StunParalysisAndStonePreventDodge(int flags, int spells, bool expectedDodge)
        {
            Critter actor = Body().EnsureCritter(), defender = Body().EnsureCritter();
            defender.Skills.SetBasic(BasicSkill.Dodge, 1);
            defender.Body.CritterFlags = flags;
            defender.Body.SpellFlags = (uint)spells;
            AttackResult result = CombatMath.ResolveAttack(actor, defender, Weapon.Unarmed(),
                rng: (low, high) => 1, rollDamage: false);
            Assert.AreEqual(expectedDodge, result.Dodged);
            Assert.AreEqual(!expectedDodge, result.Hit);
        }

        [Test]
        public void ExpertBowReleasesTwoMissilesForOneAmmoCharge()
        {
            var pc = Body(ObjectType.Pc);
            Critter actor = pc.EnsureCritter();
            var weapon = new Weapon { Skill = WeaponSkill.Bow, Range = 8, AmmoType = 0 };
            WorldObject stack = Body(ObjectType.Ammo);
            stack.AmmoItemType = 0;
            stack.AmmoQuantity = 2;
            pc.Inventory = new List<WorldObject> { stack };
            actor.Skills.SetBasicTraining(BasicSkill.Bow, SkillTraining.Apprentice);
            Assert.AreEqual(1, WeaponProjectile.MissileCount(weapon, actor));
            actor.Skills.SetBasicTraining(BasicSkill.Bow, SkillTraining.Expert);
            Assert.AreEqual(2, WeaponProjectile.MissileCount(weapon, actor));
            Assert.IsTrue(Ammunition.TryConsume(pc, weapon));
            Assert.AreEqual(1, stack.AmmoQuantity);
            weapon.Skill = WeaponSkill.Firearms;
            Assert.AreEqual(1, WeaponProjectile.MissileCount(weapon, actor));
        }

        [Test]
        public void UnaffiliatedNpcFiresFreelyButThePlayerPartyConsumesItsActualStack()
        {
            var world = new WorldState();
            WorldObject npc = Body(), leader = Body();
            var weapon = new Weapon { AmmoType = 1, AmmoConsumption = 2 };
            npc.Oid = "npc";
            leader.Oid = "leader";
            world.Register(npc);
            world.Register(leader);
            world.RegisterByOid(leader);
            npc.LeaderOid = leader.Oid;
            Assert.IsTrue(Ammunition.TryConsume(npc, weapon));
            Assert.AreEqual(0, Ammunition.Quantity(npc, 1));
            WorldObject ammo = Body(ObjectType.Ammo);
            ammo.AmmoItemType = 1;
            ammo.AmmoQuantity = 4;
            npc.Inventory = new List<WorldObject> { ammo };
            Assert.IsTrue(Ammunition.TryConsume(npc, weapon));
            Assert.AreEqual(4, ammo.AmmoQuantity);
            leader.LeaderOid = "PLAYER";
            Assert.IsTrue(Ammunition.TryConsume(npc, weapon));
            Assert.AreEqual(2, ammo.AmmoQuantity);
            WorldObject removed = null;
            Assert.IsTrue(Ammunition.TryConsume(npc, weapon, stack => { removed = stack; npc.Inventory.Remove(stack); }));
            Assert.AreSame(ammo, removed);
            Assert.IsFalse(Ammunition.Has(npc, weapon));
        }
    }
}
