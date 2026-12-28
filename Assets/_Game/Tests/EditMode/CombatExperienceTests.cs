using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Retail damage XP uses an exhaustible NPC pool and two-stage integer rounding.
    /// These tests exercise damage attribution; the separate world death path owns kill credit.</summary>
    public sealed class CombatExperienceTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("combat-experience-tests");
            _root.SetActive(false);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root) Object.DestroyImmediate(_root);
        }

        private WorldObject Body(ObjectType type)
        {
            var go = new GameObject(type.ToString());
            go.transform.SetParent(_root.transform, false);
            WorldObject body = go.AddComponent<WorldObject>();
            body.Type = type;
            return body;
        }

        private PlayerCharacter Player()
        {
            WorldObject body = Body(ObjectType.Pc);
            var pc = new PlayerCharacter(body, CritterStats.Default());
            body.Critter = pc;
            return pc;
        }

        private NpcCharacter Victim(int worth = 100, int pool = 100, int maxHp = 100)
        {
            WorldObject body = Body(ObjectType.Npc);
            body.ExperienceWorth = worth;
            body.ExperiencePool = pool;
            CritterStats stats = CritterStats.Default();
            stats.HpAdj = maxHp - stats.MaxHp;
            stats.RecalculateDerived();
            var npc = new NpcCharacter(body, stats, 0);
            body.Critter = npc;
            return npc;
        }

        [TestCase(157, 157, 37, 1, 3)] // floor(100/37)=2, then floor(157*2/100)=3; one division gives 4
        [TestCase(157, 2, 37, 1, 2)]
        [TestCase(157, 157, 37, 100, 157)]
        [TestCase(100, 100, 1000, 1, 0)] // damage below one percent cannot earn fractional XP
        [TestCase(0, 100, 100, 50, 0)]
        [TestCase(-1, 100, 100, 50, 0)]
        [TestCase(100, 0, 100, 50, 0)]
        [TestCase(100, 100, 0, 50, 0)]
        [TestCase(100, 100, 100, 0, 0)]
        public void DamageAward_PreservesRoundingAndPoolBounds(int worth, int pool, int maxHp, int damage, int expected)
        {
            Assert.That(CombatExperience.DamageAward(worth, pool, maxHp, damage), Is.EqualTo(expected));
        }

        // combat.c:1477 (retail 0x4B45BB): the hit point damage a player's character deals gains a half on
        // easy and loses a quarter on hard, after the resistances; fatigue and poison are left alone.
        [TestCase(GameDifficulty.Easy, 21, 31)]
        [TestCase(GameDifficulty.Normal, 21, 21)]
        [TestCase(GameDifficulty.Hard, 21, 16)]
        [TestCase(GameDifficulty.Hard, 3, 3)]
        public void DifficultyScalesTheHitPointDamageOfThePlayer(GameDifficulty difficulty, int damage, int expected)
        {
            PlayerCharacter pc = Player();
            pc.DifficultySource = () => difficulty;
            NpcCharacter victim = Victim();

            CombatStats.ApplyDamage(victim, new[] { damage, 0, 0, 0, 10 }, pc, ignoreResistance: true);

            Assert.That(victim.Stats.HpDamage, Is.EqualTo(expected));
            Assert.That(victim.Stats.FatigueDamage, Is.EqualTo(10));
        }

        [Test]
        public void DifficultyScalesTheSumOfTheThreeHitPointKinds()
        {
            PlayerCharacter pc = Player();
            pc.DifficultySource = () => GameDifficulty.Hard;
            NpcCharacter victim = Victim();

            // normal 3, electrical 3, fire 3: nine in all, less two; kind by kind nothing would be taken.
            CombatStats.ApplyDamage(victim, new[] { 3, 0, 3, 3, 0 }, pc, ignoreResistance: true);

            Assert.That(victim.Stats.HpDamage, Is.EqualTo(7));
        }

        [Test]
        public void DifficultyLeavesTheDamageOfOthersAlone()
        {
            PlayerCharacter pc = Player();
            pc.DifficultySource = () => GameDifficulty.Hard;
            NpcCharacter attacker = Victim(), victim = Victim();

            CombatStats.ApplyDamage(pc, new[] { 20, 0, 0, 0, 0 }, attacker, ignoreResistance: true);
            CombatStats.ApplyDamage(victim, new[] { 20, 0, 0, 0, 0 }, attacker, ignoreResistance: true);
            // Credited to the player, dealt by nobody (a script) or by another object (a trap).
            NpcCharacter scripted = Victim(), trapped = Victim();
            CombatStats.ApplyDamage(scripted, new[] { 20, 0, 0, 0, 0 }, pc, ignoreResistance: true, creditOnly: true);
            CombatStats.TryApplyDamage(trapped, new[] { 20, 0, 0, 0, 0 }, out _, pc, ignoreResistance: true,
                damageSource: Body(ObjectType.Trap));

            Assert.That(pc.Stats.HpDamage, Is.EqualTo(20));
            Assert.That(victim.Stats.HpDamage, Is.EqualTo(20));
            Assert.That(scripted.Stats.HpDamage, Is.EqualTo(20));
            Assert.That(trapped.Stats.HpDamage, Is.EqualTo(20));
        }

        [Test]
        public void ExperienceFollowsTheScaledDamage()
        {
            PlayerCharacter pc = Player();
            pc.DifficultySource = () => GameDifficulty.Easy;
            NpcCharacter victim = Victim(worth: 100, pool: 100, maxHp: 100);

            CombatStats.ApplyDamage(victim, new[] { 20, 0, 0, 0, 0 }, pc, ignoreResistance: true);

            // 30 damage is 30 % of the worth, and the award itself gains a half on easy.
            Assert.That(victim.Stats.HpDamage, Is.EqualTo(30));
            Assert.That(victim.Body.ExperiencePool, Is.EqualTo(70));
            Assert.That(pc.Xp, Is.EqualTo(45));
        }

        [TestCase(157, 31)]
        [TestCase(4, 0)]
        [TestCase(5, 1)]
        [TestCase(0, 0)]
        [TestCase(-100, 0)]
        public void KillAward_IsSeparateTwentyPercentWithIntegerRounding(int worth, int expected)
        {
            Assert.That(CombatExperience.KillAward(worth), Is.EqualTo(expected));
        }

        [Test]
        public void PlayerDamage_GrantsTheRoundedAward_AndDrainsTheSameAmount()
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim(157, 157, 37);

            int dealt = CombatStats.ApplyDamage(target, new[] { 1, 0, 0, 0, 0 }, pc);

            Assert.That(dealt, Is.EqualTo(1));
            Assert.That(target.Stats.HpDamage, Is.EqualTo(1));
            Assert.That(pc.Xp, Is.EqualTo(3));
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(154));
            Assert.That(target.Body.ExperienceWorth, Is.EqualTo(157), "damage does not consume the separate kill worth");
        }

        [Test]
        public void MixedEligibleDamage_IsSummedBeforeTheExperienceRatioIsRounded()
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim(157, 157, 37);

            CombatStats.ApplyDamage(target, new[] { 1, 0, 1, 1, 0 }, pc);

            Assert.That(target.Stats.HpDamage, Is.EqualTo(3));
            Assert.That(pc.Xp, Is.EqualTo(12), "rounding three damage types separately would incorrectly award 9");
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(145));
        }

        [Test]
        public void Overkill_CanAwardForIncomingDamage_ButCannotExceedTheRemainingPool()
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim(pool: 70);
            target.Stats.HpDamage = 99; // one HP remains; retail does not clamp the XP ratio to that HP

            CombatStats.ApplyDamage(target, new[] { 200, 0, 0, 0, 0 }, pc);

            Assert.That(pc.Xp, Is.EqualTo(70));
            Assert.That(target.Body.ExperiencePool, Is.Zero);
        }

        [Test]
        public void Healing_DoesNotRefillThePool_AndRepeatedDamageCannotFarmMoreExperience()
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim(pool: 15);
            CombatStats.ApplyDamage(target, new[] { 10, 0, 0, 0, 0 }, pc);
            Assert.That(pc.Xp, Is.EqualTo(10));
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(5));

            target.Stats.HpDamage = 0;
            CombatStats.ApplyDamage(target, new[] { 10, 0, 0, 0, 0 }, pc);
            Assert.That(pc.Xp, Is.EqualTo(15));
            Assert.That(target.Body.ExperiencePool, Is.Zero);

            target.Stats.HpDamage = 0;
            CombatStats.ApplyDamage(target, new[] { 10, 0, 0, 0, 0 }, pc);
            Assert.That(pc.Xp, Is.EqualTo(15));
            Assert.That(target.Body.ExperiencePool, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NpcDamage_DrainsThePool_WithoutAwardingAnNpcOrThePlayer(bool isFollower)
        {
            PlayerCharacter pc = Player();
            NpcCharacter attacker = Victim();
            attacker.Body.IsFollower = isFollower;
            NpcCharacter target = Victim();

            CombatStats.ApplyDamage(target, new[] { 20, 0, 0, 0, 0 }, attacker);

            Assert.That(target.Body.ExperiencePool, Is.EqualTo(80));
            Assert.That(attacker.Xp, Is.Zero);
            Assert.That(pc.Xp, Is.Zero);
        }

        [Test]
        public void AnonymousDamage_ChangesHp_WithoutDrainingExperience()
        {
            NpcCharacter target = Victim();

            CombatStats.ApplyDamage(target, new[] { 20, 0, 0, 0, 0 });

            Assert.That(target.Stats.HpDamage, Is.EqualTo(20));
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(100));
        }

        [TestCase(false, 10)]
        [TestCase(true, 20)]
        public void Experience_UsesPostResistanceDamage_OrFullUnresistableDamage(bool ignoreResistance, int expected)
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim();
            target.Body.Resistances = new[] { 50, 0, 0, 0, 0 };

            CombatStats.ApplyDamage(target, new[] { 20, 0, 0, 0, 0 }, pc, ignoreResistance);

            Assert.That(target.Stats.HpDamage, Is.EqualTo(expected));
            Assert.That(pc.Xp, Is.EqualTo(expected));
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(100 - expected));
        }

        [TestCase(DamageType.Poison)]
        [TestCase(DamageType.Fatigue)]
        public void PoisonAndFatigueDamage_NeverDrainOrAwardExperience(DamageType damageType)
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim();
            var damage = new int[5];
            damage[(int)damageType] = 20;

            Assert.That(CombatStats.ApplyDamage(target, damage, pc, ignoreResistance: true), Is.EqualTo(20));
            Assert.That(pc.Xp, Is.Zero);
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(100));
        }

        [Test]
        public void ZeroAuthoredWorth_DoesNotInventALevelBasedAward()
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim(worth: 0, pool: 500);
            target.Level = 50;

            CombatStats.ApplyDamage(target, new[] { 50, 0, 0, 0, 0 }, pc);

            Assert.That(pc.Xp, Is.Zero);
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(500));
        }

        [Test]
        public void PlayerVictim_HasNoNpcExperiencePoolToDrain()
        {
            PlayerCharacter attacker = Player(), target = Player();
            target.Body.ExperienceWorth = 100;
            target.Body.ExperiencePool = 100;

            CombatStats.ApplyDamage(target, new[] { 10, 0, 0, 0, 0 }, attacker);

            Assert.That(attacker.Xp, Is.Zero);
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(100));
        }

        [TestCase(100)]
        [TestCase(101)]
        public void HpDeadVictim_RejectsFurtherDamageAndExperience_BeforeTheBodyDeathFlagIsSet(int hpDamage)
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim();
            target.Stats.HpDamage = hpDamage;
            Assert.That(target.Body.IsDead, Is.False, "the corpse/death-script pipeline has not run yet");

            int dealt = CombatStats.ApplyDamage(target, new[] { 20, 0, 0, 0, 10 }, pc);

            Assert.That(dealt, Is.Zero);
            Assert.That(target.Stats.HpDamage, Is.EqualTo(hpDamage));
            Assert.That(target.Stats.FatigueDamage, Is.Zero);
            Assert.That(pc.Xp, Is.Zero);
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(100));
        }

        [Test]
        public void FullyResistedDamage_DoesNotDrainOrAwardExperience()
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim();
            target.Body.CritterFlags |= WorldObject.OcfAnimal; // Only monstrous NPCs can fully resist damage.
            target.Body.Resistances = new[] { 100, 100, 100, 0, 0 };

            int dealt = CombatStats.ApplyDamage(target, new[] { 10, 0, 10, 10, 0 }, pc);

            Assert.That(dealt, Is.Zero);
            Assert.That(target.Stats.HpDamage, Is.Zero);
            Assert.That(pc.Xp, Is.Zero);
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(100));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InvulnerableVictim_RejectsDamageAndExperience_EvenForUnresistableDamage(bool ignoreResistance)
        {
            PlayerCharacter pc = Player();
            NpcCharacter target = Victim();
            target.Body.Invulnerable = true;

            int dealt = CombatStats.ApplyDamage(target, new[] { 20, 0, 0, 0, 10 }, pc, ignoreResistance);

            Assert.That(dealt, Is.Zero);
            Assert.That(target.Stats.HpDamage, Is.Zero);
            Assert.That(target.Stats.FatigueDamage, Is.Zero);
            Assert.That(pc.Xp, Is.Zero);
            Assert.That(target.Body.ExperiencePool, Is.EqualTo(100));
        }

        [Test]
        public void PlayerSpell_AttributesPrimaryAndSecondaryDamageToTheCaster()
        {
            PlayerCharacter pc = Player();
            NpcCharacter primary = Victim(), secondary = Victim();
            var spell = new Spell
            {
                Id = 55,
                Name = "Test damage spell",
                FatigueCost = 5,
                Target = SpellTarget.Other,
                NoResist = true,
                DamageScaled = true,
                DamageMin = new[] { 20, 0, 0, 0, 0 },
                DamageMax = new[] { 20, 0, 0, 0, 0 },
            };
            pc.Spells.Learn(spell);
            int fatigueBefore = pc.Stats.Fatigue;

            Assert.That(Casting.Cast(pc, spell, primary).Result, Is.EqualTo(CastResult.Ok));
            Assert.That(Casting.ApplyToSecondary(pc, spell, secondary).Resisted, Is.False);

            Assert.That(primary.Stats.HpDamage, Is.EqualTo(20));
            Assert.That(secondary.Stats.HpDamage, Is.EqualTo(20));
            Assert.That(primary.Body.ExperiencePool, Is.EqualTo(80));
            Assert.That(secondary.Body.ExperiencePool, Is.EqualTo(80));
            Assert.That(pc.Xp, Is.EqualTo(40));
            Assert.That(pc.Stats.Fatigue, Is.EqualTo(fatigueBefore - spell.FatigueCost));
        }
    }
}
