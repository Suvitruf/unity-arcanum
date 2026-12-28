using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The critical hit and miss tables, retail 0x4B5F40 and 0x4B6410.</summary>
    public sealed class CriticalRulesTests
    {
        private static readonly Func<int, int, int> Best = (min, max) => min; // every chance comes off, every save holds
        private static readonly Func<int, int, int> Never = (min, max) => max;

        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("critical tests");

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_root);

        private WorldObject Body(ObjectType type)
        {
            var obj = new GameObject(type.ToString());
            obj.transform.SetParent(_root.transform);
            var body = obj.AddComponent<WorldObject>();
            body.Type = type;
            body.Inventory = new List<WorldObject>();
            return body;
        }

        [TestCase(20, HitLocation.Head, 0u, 7)]
        [TestCase(21, HitLocation.Head, 0u, 17)]
        [TestCase(21, HitLocation.Torso, 0u, 18)]
        [TestCase(21, HitLocation.Arm, 0u, 18)]
        [TestCase(21, HitLocation.Leg, 0u, 19)]
        [TestCase(500, HitLocation.Head, 0x4u, 7)]
        public void TheKillingBlowPicksTheDeathClip(int damage, HitLocation location, uint flags, int clip)
            => Assert.AreEqual(clip, CombatAnim.DeathClip(damage, location, (DamageFlags)flags));

        [Test]
        public void OnlyALethalBlowLeavesADeathClip()
        {
            Critter target = Npc();
            var strike = new AttackResult { Hit = true, Location = HitLocation.Leg };
            CombatStats.TryApplyDamage(target, new[] { 1, 0, 0, 0, 0 }, out _, strike: strike);
            Assert.AreEqual(0, target.Status.DeathClip);
            CombatStats.TryApplyDamage(target, new[] { 5000, 0, 0, 0, 0 }, out _, strike: strike);
            Assert.AreEqual(19, target.Status.DeathClip);
        }

        private Critter Npc() => Body(ObjectType.Npc).EnsureCritter();

        private PlayerCharacter Pc()
        {
            WorldObject body = Body(ObjectType.Pc);
            var pc = new PlayerCharacter(body, CritterStats.Default());
            body.Critter = pc;
            return pc;
        }

        private Weapon Give(Critter owner, WeaponFields fields, int complexity = 0)
        {
            WorldObject item = Body(ObjectType.Weapon);
            item.WeaponData = fields;
            item.ItemComplexity = complexity;
            item.InvLocation = EquipmentSlots.LocOf(EquipmentSlots.Weapon);
            owner.Body.Inventory.Add(item);
            return WeaponResolver.FromItem(item, owner);
        }

        // d100 comes from the queue, a saving throw (any other range) always fails.
        private static Func<int, int, int> Rolls(int d100) => (min, max) => max == 100 ? d100 : max;

        [TestCase(10, DamageFlags.Bonus200)]
        [TestCase(30, DamageFlags.Bonus100)]
        [TestCase(60, DamageFlags.Bonus50)]
        [TestCase(61, DamageFlags.Bonus50)] // nothing came of it: the least bonus is given
        public void DamageBonusStepsDownThroughThreeChances(int roll, DamageFlags expected)
        {
            Critter target = Npc();
            target.Body.CritHitChart = (int)CriticalBodyChart.Amorphous;
            Assert.AreEqual(expected, CriticalRules.Hit(Npc(), target, Weapon.Unarmed(), default, Rolls(roll)));
        }

        [Test]
        public void AnNpcGetsNoDamageBonusOnAPlayer()
        {
            PlayerCharacter pc = Pc();
            pc.Body.CritHitChart = (int)CriticalBodyChart.Amorphous;
            // Only the fallback is left.
            Assert.AreEqual(DamageFlags.Bonus50, CriticalRules.Hit(Npc(), pc, Weapon.Unarmed(), default, Best));
        }

        [Test]
        public void ACrushingBlowToTheHeadNeverBlinds()
        {
            Critter attacker = Npc(), target = Npc();
            var strike = new AttackResult { Location = HitLocation.Head };
            Assert.AreEqual(DamageFlags.None, CriticalRules.Hit(attacker, target, Weapon.Unarmed(), strike, Rolls(1)) & DamageFlags.Blind);
            Weapon blade = Give(attacker, new WeaponFields { CritHitChart = (int)CriticalHitChart.Cutting });
            Assert.AreNotEqual(DamageFlags.None, CriticalRules.Hit(attacker, target, blade, strike, Rolls(1)) & DamageFlags.Blind);
        }

        [TestCase(CriticalBodyChart.Biped, HitLocation.Arm, DamageFlags.CrippleArm)]
        [TestCase(CriticalBodyChart.Quadruped, HitLocation.Leg, DamageFlags.CrippleLeg)]
        [TestCase(CriticalBodyChart.Avian, HitLocation.Arm, DamageFlags.None)]
        [TestCase(CriticalBodyChart.Avian, HitLocation.Leg, DamageFlags.CrippleLeg)]
        [TestCase(CriticalBodyChart.Snake, HitLocation.Arm, DamageFlags.None)]
        [TestCase(CriticalBodyChart.Snake, HitLocation.Leg, DamageFlags.None)]
        [TestCase(CriticalBodyChart.Amorphous, HitLocation.Leg, DamageFlags.None)]
        public void TheBodyDecidesWhichLimbCanBeCrippled(CriticalBodyChart shape, HitLocation location, DamageFlags expected)
        {
            Critter target = Npc();
            target.Body.CritHitChart = (int)shape;
            DamageFlags result = CriticalRules.Hit(Npc(), target, Weapon.Unarmed(), new AttackResult { Location = location }, Rolls(1));
            Assert.AreEqual(expected, result & (DamageFlags.CrippleArm | DamageFlags.CrippleLeg));
            Assert.AreEqual(shape == CriticalBodyChart.Biped, (result & DamageFlags.Knockdown) != 0, "only a biped is knocked down");
        }

        [Test]
        public void TheUndeadTakeNoWoundsButCanBeKnockedDown()
        {
            Critter target = Npc();
            target.Body.CritterFlags = WorldObject.OcfUndead;
            DamageFlags result = CriticalRules.Hit(Npc(), target, Weapon.Unarmed(), new AttackResult { Location = HitLocation.Leg }, Rolls(1));
            Assert.AreEqual(DamageFlags.Bonus200 | DamageFlags.Knockdown, result);
        }

        [Test]
        public void SeverityComesFromTheWeaponTheAttackerAndTheAim()
        {
            Critter attacker = Npc(), target = Npc();
            target.Body.CritHitChart = (int)CriticalBodyChart.Amorphous;
            Weapon blade = Give(attacker, new WeaponFields { MagicCritHitEffect = 5 });
            bool Tripled(AttackResult strike, int roll) => CriticalRules.Hit(attacker, target, blade, strike, Rolls(roll)) == DamageFlags.Bonus200;
            Assert.IsTrue(Tripled(default, 15));
            Assert.IsFalse(Tripled(default, 16));
            Assert.IsFalse(Tripled(new AttackResult { NoMagic = true }, 11), "the target cancelled the weapon's share");
            Assert.IsTrue(Tripled(new AttackResult { Aimed = true }, 25));
        }

        [Test]
        public void AMissTurnsOnItsAttackerAndIsCriticalHalfTheTime()
        {
            Critter attacker = Npc();
            var strike = new AttackResult { Critical = true, Aimed = true };
            CriticalRules.TurnOnAttacker(ref strike, attacker, Weapon.Unarmed(), Rolls(51));
            Assert.IsTrue(strike.Hit && strike.Fumble);
            Assert.IsFalse(strike.Critical || strike.Aimed);
            Assert.AreEqual(DamageFlags.None, strike.Flags);

            strike = new AttackResult { Critical = true };
            CriticalRules.TurnOnAttacker(ref strike, attacker, Weapon.Unarmed(), Rolls(50));
            Assert.IsTrue(strike.Critical);
        }

        [Test]
        public void OnlyAVolatileWeaponExplodesAndOnlyAHeldOneIsDestroyed()
        {
            const DamageFlags risks = DamageFlags.DestroyWeapon | DamageFlags.ExplodeWeapon | DamageFlags.DestroyAmmo | DamageFlags.LoseAmmo;
            DamageFlags Fumbled(Weapon weapon, Critter owner, int roll)
            {
                var strike = new AttackResult();
                CriticalRules.TurnOnAttacker(ref strike, owner, weapon, Rolls(roll));
                return strike.Flags & risks;
            }

            Critter bare = Npc(), swordsman = Npc(), gunner = Npc();
            Assert.AreEqual(DamageFlags.None, Fumbled(Weapon.Unarmed(), bare, 1));
            Assert.AreEqual(DamageFlags.DestroyWeapon, Fumbled(Give(swordsman, new WeaponFields()), swordsman, 1));
            Weapon gun = Give(gunner, new WeaponFields { CritMissChart = (int)CriticalMissChart.Explosive, AmmoType = 1 });
            Assert.AreEqual(DamageFlags.DestroyWeapon | DamageFlags.ExplodeWeapon | DamageFlags.DestroyAmmo, Fumbled(gun, gunner, 1));
            Assert.AreEqual(DamageFlags.LoseAmmo, Fumbled(gun, gunner, 11));
        }

        [Test]
        public void CriticalBonusMultipliesTheDamageAfterResistance()
        {
            Func<int, int, int> rng = CriticalRules.Rng;
            try
            {
                Critter target = Npc();
                target.Body.CritHitChart = (int)CriticalBodyChart.Amorphous;
                target.Body.Resistances = new[] { 50, 0, 0, 0, 0 };
                CriticalRules.Rng = Rolls(1);
                CombatStats.TryApplyDamage(target, new[] { 7, 0, 0, 0, 2 }, out int dealt, Npc(), critical: true);
                // 7 less half (3) is 4, three times over; the fatigue (2, less nothing) is not multiplied.
                Assert.AreEqual(12, target.Stats.HpDamage);
                Assert.AreEqual(14, dealt);
            }
            finally { CriticalRules.Rng = rng; }
        }

        [Test]
        public void ATechnologicalWeaponFailsInAMagickalHand()
        {
            Assert.AreEqual(40, ItemPower.MisfireChance(-80, 50));
            Assert.AreEqual(0, ItemPower.MisfireChance(-80, -50));
            Assert.AreEqual(0, ItemPower.MisfireChance(80, 50));
            Assert.AreEqual(0, ItemPower.MisfireChance(-80, null));

            Critter mage = Npc();
            mage.MagickAptitudeBase = 50;
            Weapon gun = Give(mage, new WeaponFields(), complexity: -80);
            AttackResult result = CombatMath.ResolveAttack(mage, Npc(), gun, rng: Rolls(40), rollDamage: false);
            Assert.IsTrue(!result.Hit && result.Critical);
        }

        [Test]
        public void AMisfireAgainstAnObjectKeepsItsLocationAndYieldsToTheFate()
        {
            PlayerCharacter mage = Pc();
            mage.MagickAptitudeBase = 50;
            Weapon gun = Give(mage, new WeaponFields(), complexity: -80);
            AttackResult calm = CombatMath.ResolveObjectAttack(mage, gun, HitLocation.Torso, Never);
            Assert.IsTrue(calm.Hit);
            Assert.IsFalse(calm.Critical);
            Assert.AreEqual(HitLocation.Head, calm.Location); // 100 on the location roll
            Assert.IsFalse(calm.Aimed);

            AttackResult failed = CombatMath.ResolveObjectAttack(mage, gun, HitLocation.Leg, Best);
            Assert.IsTrue(!failed.Hit && failed.Critical);
            Assert.AreEqual(HitLocation.Leg, failed.Location);

            mage.Story.FatePoints = 1;
            Assert.IsTrue(FateRules.Activate(mage, Fate.CritHit));
            AttackResult fated = CombatMath.ResolveObjectAttack(mage, gun, HitLocation.Arm, Best);
            Assert.IsTrue(fated.Hit && fated.Critical && fated.Aimed);
            Assert.AreEqual(HitLocation.Arm, fated.Location);
            Assert.IsFalse(FateRules.IsArmed(mage, Fate.CritHit));
        }

        [Test]
        public void AStonedBodyTakesNoPointsButIsStillWounded()
        {
            Critter target = Npc();
            target.Body.SpellFlags = 0x10000;
            target.Body.CritHitChart = (int)CriticalBodyChart.Biped;
            var strike = new AttackResult { Flags = DamageFlags.CrippleLeg };
            Assert.IsTrue(CombatStats.TryApplyDamage(target, new[] { 9, 9, 9, 9, 9 }, out int dealt, Npc(), strike: strike));
            Assert.AreEqual(0, dealt);
            Assert.AreEqual(0, target.Stats.HpDamage);
            Assert.AreEqual(0, target.Stats.PoisonLevel);
            Assert.AreEqual(0x400, target.Body.CritterFlags & 0x400);
        }

        [TestCase(0, 0, 8)]
        [TestCase(0x8, 0, 32)]
        [TestCase(0, unchecked((int)0x80000000), 2)]
        public void FatigueDamageFollowsTheTargetsOwnFlags(int flags2, int flags, int expected)
        {
            Critter target = Npc();
            target.Body.CritterFlags2 = (uint)flags2;
            target.Body.CritterFlags = flags;
            Critter owner = Npc();
            Weapon staff = Give(owner, new WeaponFields());
            staff.DamageMin[4] = staff.DamageMax[4] = 8;
            var damage = new int[Weapon.DamageTypeCount];
            CombatMath.ComputeDamage(owner, target, staff, default, Never, damage);
            Assert.AreEqual(expected, damage[4]);
        }

        [TestCase(0, 0, 4)]     // stone
        [TestCase(1, 0, 3)]     // brick
        [TestCase(4, 0, 0)]     // flesh
        [TestCase(5, 0, 5)]     // metal
        [TestCase(6, 0, 0)]     // glass wears fists only
        [TestCase(12, 0, 5)]    // fire
        [TestCase(5, 50, 3)]    // 5 - 5 * 50 / 100, truncated
        [TestCase(5, -150, 0)]  // nothing wears a wholly technological weapon
        public void AWeaponWearsByTheMaterialItStrikes(int material, int complexity, int expected)
        {
            WorldObject sword = Body(ObjectType.Weapon);
            sword.ItemComplexity = complexity;
            Assert.AreEqual(expected, WeaponWear.ForWeapon(material, sword));
        }

        [Test]
        public void HeavyWeaponsWearLessAndFistsNeverKill()
        {
            WorldObject weapon = Body(ObjectType.Weapon);
            weapon.ArtId = 0x60000000u | (4u << 6);
            Assert.AreEqual(3, WeaponWear.ForWeapon(5, weapon));
            weapon.ArtId = 0x60000000u | (13u << 6);
            Assert.AreEqual(4, WeaponWear.ForWeapon(5, weapon));
            Assert.AreEqual(5, WeaponWear.ForFists(6, 30));
            Assert.AreEqual(2, WeaponWear.ForFists(5, 3));
            Assert.AreEqual(0, WeaponWear.ForFists(5, 1));
        }

        [Test]
        public void ATechnologicalTargetCancelsMagickOrMakesTheShotMiss()
        {
            Critter attacker = Npc(), target = Npc();
            target.MagickAptitudeBase = -60;
            target.Body.SpellFlags = 0x10000; // cannot dodge
            Weapon blade = Give(attacker, new WeaponFields { BonusToHit = 3, MagicHitAdjustment = 20 }, complexity: 50);
            Assert.IsTrue(CombatMath.ResolveAttack(attacker, target, blade, rng: Rolls(1), rollDamage: false).NoMagic);
            Assert.AreEqual(3, blade.WithoutMagic().BonusToHit);

            Critter archer = Npc();
            Weapon bow = Give(archer, new WeaponFields { AmmoType = 0, Range = 8 }, complexity: 50);
            AttackResult shot = CombatMath.ResolveAttack(archer, target, bow, rng: Rolls(1), rollDamage: false);
            Assert.IsFalse(shot.Hit || shot.Critical || shot.NoMagic);
        }

        [Test]
        public void NothingRollsNothing()
        {
            // The highest roll of all leaves the engine's least bonus and no wound.
            Assert.AreEqual(DamageFlags.Bonus50, CriticalRules.Hit(Npc(), Pc(), Weapon.Unarmed(), default, Never));
        }
    }
}
