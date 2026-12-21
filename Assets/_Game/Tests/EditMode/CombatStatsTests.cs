using NUnit.Framework;
using UnityEngine;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks combat resistance: the damage→resistance mapping (engine
    /// <c>combat_damage_to_resistance_tbl</c>, where Fire/Poison swap between the two enums) and the
    /// reduction formula + CON poison bonus from <c>object_get_resistance</c>.</summary>
    public class CombatStatsTests
    {
        // RESISTANCE_TYPE order: {Normal=0, Fire=1, Electrical=2, Poison=3, Magic=4}.
        private static NpcCharacter MakeNpc(out GameObject go, int[] resist = null, int con = 8)
        {
            go = new GameObject("test-critter");
            var body = go.AddComponent<WorldObject>();
            body.Resistances = resist;
            var stats = CritterStats.Default();
            stats.SetBase(Stat.Constitution, con);
            return new NpcCharacter(body, stats, 0);
        }

        [Test]
        public void InventoryRatingsTruncateBeforeWeightingAndBeforeDoubling()
        {
            NpcCharacter wearer = MakeNpc(out GameObject go, new[] { 10, 20, 30, 40, 50 }, 4);
            try
            {
                wearer.Stats.SetBase(Stat.Strength, 10);
                wearer.Stats.SetBase(Stat.Dexterity, 10);
                var weapon = new Weapon();
                for (int i = 0; i < 5; i++)
                {
                    weapon.DamageMin[i] = 2 * i + 2;
                    weapon.DamageMax[i] = 2 * i + 3;
                }
                int hit = CombatMath.ToHitEffectiveness(wearer, weapon);
                Assert.AreEqual((15 * hit + 420) / 90, CombatStats.TotalAttack(wearer, weapon));
                Assert.AreEqual(40, CombatStats.TotalDefence(wearer));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void UnidentifiedArmourHidesItsScaledAdjustmentsOnlyInTheDisplay()
        {
            NpcCharacter wearer = MakeNpc(out GameObject go);
            try
            {
                var armor = new GameObject("armor").AddComponent<WorldObject>();
                armor.transform.SetParent(go.transform);
                armor.Type = ObjectType.Armor;
                armor.InvLocation = 1006;
                armor.ItemComplexity = 20;
                armor.ArmorAc = 15;
                armor.ArmorMagicAc = 6;
                armor.ArmorResist = new[] { 20, 15, 10, 5, 0 };
                armor.ArmorMagicResist = new[] { 10, 5, 5, 0, 20 };
                wearer.Body.EnsureInventory().Add(armor);
                int physical = CombatStats.AcAdjustment(wearer) + 15;
                Assert.AreEqual(physical, CombatStats.ArmorClass(wearer, true));
                Assert.AreEqual(physical + 3, CombatStats.ArmorClass(wearer));
                Assert.AreEqual(20, CombatStats.Resistance(wearer, 0, true));
                Assert.AreEqual(25, CombatStats.Resistance(wearer, 0));
                armor.ItemFlags |= 1;
                Assert.AreEqual(physical + 3, CombatStats.ArmorClass(wearer, true));
                Assert.AreEqual(25, CombatStats.Resistance(wearer, 0, true));
                armor.ArmorResist[0] = 100;
                Assert.AreEqual(95, CombatStats.Resistance(wearer, 0));
                armor.ItemComplexity = -20;
                armor.ArmorMagicResist[4] = -20;
                Assert.AreEqual(0, CombatStats.Resistance(wearer, 4));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void WeaponConditionAndMagicPrecedeCriticalModifiersAndTheFailureFloor()
        {
            NpcCharacter attacker = MakeNpc(out GameObject source);
            var held = new GameObject("weapon");
            try
            {
                WorldObject item = held.AddComponent<WorldObject>();
                item.Type = ObjectType.Weapon;
                item.HpPoints = 20;
                item.HpDamage = 10;
                item.WeaponData = new WeaponFields { MagicCritHitChance = 7, MagicCritMissChance = 3, MagicHitAdjustment = 6 };
                Weapon weapon = WeaponResolver.FromItem(item, attacker);
                Assert.AreEqual(6, weapon.BonusToHit);
                attacker.Effects.Add(new Effect
                {
                    Modifiers = new[]
                    {
                        new EffectModifier { Attribute = "crithitchance", Operation = EffectOperation.Multiply, Value = 2 },
                        new EffectModifier { Attribute = "critfailchance", Value = -5 },
                    },
                });
                Assert.IsTrue(CombatMath.IsCriticalHit(60, weapon, default, (_, _) => 20, attacker));
                Assert.IsFalse(CombatMath.IsCriticalHit(60, weapon, default, (_, _) => 21, attacker));
                Assert.IsTrue(CombatMath.IsFumble(60, (_, _) => 10, attacker, weapon));
                Assert.IsFalse(CombatMath.IsFumble(60, (_, _) => 11, attacker, weapon));
                Assert.IsTrue(CombatMath.IsFumble(100, (_, _) => 2, attacker));
                Assert.IsFalse(CombatMath.IsFumble(100, (_, _) => 3, attacker));
            }
            finally
            {
                Object.DestroyImmediate(held);
                Object.DestroyImmediate(source);
            }
        }

        [TestCase(HitLocation.Head, 50, 33, 10)]
        [TestCase(HitLocation.Arm, 30, 20, 6)]
        [TestCase(HitLocation.Leg, 30, 20, 6)]
        public void CalledShotsUseTheOrderedLocationAndExpertFirearmsRelief(HitLocation location, int penalty, int expert, int bonus)
        {
            NpcCharacter attacker = MakeNpc(out GameObject source);
            NpcCharacter target = MakeNpc(out GameObject victim);
            try
            {
                var weapon = new Weapon { Skill = WeaponSkill.Firearms };
                var options = new CombatMath.AttackOptions { Aimed = true, AimLocation = location };
                int Difficulty() => CombatMath.ToHitDifficulty(attacker, target, weapon, options, 60)
                    - CombatMath.ToHitDifficulty(attacker, target, weapon, default, 60);
                attacker.Skills.SetTechTraining(TechSkill.Firearms, SkillTraining.Apprentice);
                Assert.AreEqual(penalty, Difficulty());
                attacker.Skills.SetTechTraining(TechSkill.Firearms, SkillTraining.Expert);
                Assert.AreEqual(expert, Difficulty());
                Assert.IsTrue(CombatMath.IsCriticalHit(60, weapon, options, (_, _) => 3 + bonus));
                Assert.IsFalse(CombatMath.IsCriticalHit(60, weapon, options, (_, _) => 4 + bonus));
                weapon.Skill = WeaponSkill.Bow;
                Assert.AreEqual(penalty, Difficulty());
                Assert.AreEqual(location, CombatMath.ResolveAttack(attacker, target, weapon, true, location, (_, max) => max).Location);
            }
            finally
            {
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(victim);
            }
        }

        [TestCase(4, 11)]
        [TestCase(8, 17)]
        [TestCase(16, 23)]
        [TestCase(30, 30)]
        public void NativeWalkPacing_UsesIntegerSpeedKnots(int speed, int expectedFps)
        {
            uint walk = 0x20000000u | (1u << 6);
            Assert.AreEqual(expectedFps, CombatAnimationRate.FramesPerSecond(walk, 17, speed, 0));
            Assert.AreEqual(17, CombatAnimationRate.FramesPerSecond(walk, 17, speed, 0x10)); // body form exception
            int normal = CombatAnimationRate.FrameMilliseconds(walk, 17, speed, 0);
            Assert.AreEqual(normal * 2, CombatAnimationRate.FrameMilliseconds(walk, 17, speed, 0x80000));
        }

        [Test]
        public void NativeAttackPacing_UsesWeaponAndBodySpecificRules()
        {
            uint swordAttack = 0x20000003u | (20u << 6);
            uint daggerAttack = 0x20000002u | (20u << 6);
            uint dwarfWalk = 0x21000000u | (1u << 6);
            Assert.AreEqual(19, CombatAnimationRate.FramesPerSecond(swordAttack, 15, 16, 0));
            Assert.AreEqual(12, CombatAnimationRate.FramesPerSecond(daggerAttack, 10, 16, 0));
            Assert.AreEqual(15, CombatAnimationRate.FramesPerSecond(dwarfWalk, 21, 4, 0));
            Assert.AreEqual(12, CombatAnimationRate.FramesPerSecond(swordAttack, 12, 8, 0)); // authored at speed8
            Assert.AreEqual(123, CombatAnimationRate.AttackFrameMilliseconds(swordAttack, 12, 8, 0, 6));
            Assert.AreEqual(30, CombatAnimationRate.AttackFrameMilliseconds(swordAttack, 12, 8, 0, 24));
            Assert.AreEqual(800, CombatAnimationRate.AttackFrameMilliseconds(swordAttack, 1, 8, 0, 1));
        }

        [TestCase(0, 8)]
        [TestCase(20, 2)]
        [TestCase(21, 2)]
        [TestCase(24, 2)]
        [TestCase(25, 1)]
        public void AttackCostUsesAuthoredSpeedIncludingZero(int speed, int cost)
        {
            Weapon weapon = Weapon.FromFields(new WeaponFields { SpeedFactor = speed });
            Assert.AreEqual(cost, CombatAction.AttackCost(weapon));
        }

        [Test]
        public void WeaponSpeedUsesAptitudeAndTrainingForItsAmmoSkill()
        {
            var npc = MakeNpc(out var go);
            try
            {
                npc.MagickAptitudeBase = 20;
                var fields = new WeaponFields { SpeedFactor = 10, MagicSpeedAdjustment = 8, MagicTechComplexity = 40, Range = 6, AmmoType = 0 };
                Weapon bow = Weapon.FromFields(fields);
                npc.Skills.SetBasicTraining(BasicSkill.Bow, SkillTraining.Apprentice);
                Assert.AreEqual(21, CombatStats.WeaponSpeed(bow, npc)); // 10 + 8*(40+20)/2/40 + 5
                Assert.AreEqual(2, CombatAction.AttackCost(bow, npc));
                fields.MagicTechComplexity = -40;
                fields.AmmoType = 2;
                Weapon gun = Weapon.FromFields(fields);
                Assert.AreEqual(16, CombatStats.WeaponSpeed(gun, npc)); // 10 + (8 - 2)
                npc.Skills.SetTechTraining(TechSkill.Firearms, SkillTraining.Master);
                Assert.AreEqual(21, CombatStats.WeaponSpeed(gun, npc));
                fields.AmmoType = 10000;
                Assert.AreEqual(WeaponSkill.Melee, Weapon.FromFields(fields).Skill);
                npc.Skills.SetBasicTraining(BasicSkill.Melee, SkillTraining.Master);
                Assert.AreEqual(10, CombatStats.WeaponSpeed(Weapon.Unarmed(), npc));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(0x20)]
        [TestCase(0x40)]
        [TestCase(0x1000)]
        public void SpellIncapacitation_PreventsActing(int flag)
        {
            var npc = MakeNpc(out var go);
            npc.Body.CritterFlags = flag;
            Assert.IsFalse(CombatStats.CanAct(npc));
            Assert.IsFalse(CombatStats.CanMove(npc));
            Assert.IsFalse(CombatStats.CanAttack(npc));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Entangled_StopsMovementButPermitsActing()
        {
            var npc = MakeNpc(out var go);
            npc.Body.SpellFlags = 0x01000000;
            Assert.IsTrue(CombatStats.CanAct(npc));
            Assert.IsTrue(CombatStats.CanAttack(npc));
            Assert.IsFalse(CombatStats.CanMove(npc));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void StoneForm_PreventsActionsAndDamageButDoesNotOverrideMechanicalImmunityBranch()
        {
            var npc = MakeNpc(out var go);
            npc.Body.SpellFlags = 0x10000;
            Assert.IsFalse(CombatStats.CanAct(npc));
            Assert.AreEqual(0, CombatStats.ApplyDamage(npc, new[] { 10, 0, 0, 0, 0 }));
            npc.Body.CritterFlags = WorldObject.OcfMechanical;
            Assert.AreEqual(10, CombatStats.ApplyDamage(npc, new[] { 10, 0, 0, 0, 0 }));
            Object.DestroyImmediate(go);
        }

        [Test]
        public void AirForm_PreventsAttacksExceptForElementals()
        {
            var npc = MakeNpc(out var go);
            var oldReader = Casting.ReadObjectFlags;
            try
            {
                npc.Body.SpellFlags = 4;
                Casting.ReadObjectFlags = (body, field) => body.CritterFlags2;
                Assert.IsFalse(CombatStats.CanAttack(npc));
                Assert.IsTrue(CombatStats.CanMove(npc));
                npc.Body.CritterFlags2 = 0x400;
                Assert.IsTrue(CombatStats.CanAttack(npc));
            }
            finally
            {
                Casting.ReadObjectFlags = oldReader;
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TempusSpeed_UsesEnvironmentFlagAndIndividualMembershipBeforeEffects()
        {
            var npc = MakeNpc(out var go);
            var oldEnvironment = CombatStats.EnvironmentSpellFlags;
            try
            {
                npc.Stats.SetBase(Stat.Dexterity, 15);
                CombatStats.EnvironmentSpellFlags = () => 0x04000000;
                Assert.AreEqual(5, CombatStats.Speed(npc));
                npc.Body.SpellFlags = 0x04000000;
                Assert.AreEqual(25, CombatStats.Speed(npc));
                npc.Body.CritterFlags = 0x400;
                Assert.AreEqual(20, CombatStats.Speed(npc));
                CombatStats.EnvironmentSpellFlags = () => 0;
                Assert.AreEqual(10, CombatStats.Speed(npc));
            }
            finally
            {
                CombatStats.EnvironmentSpellFlags = oldEnvironment;
                Object.DestroyImmediate(go);
            }
        }

        [TestCase(0x80000000u, 0, 2)]
        [TestCase(0x80000008u, 0, 5)]
        [TestCase(0x80000010u, 3, 15)]
        [TestCase(0x80000020u, 4, 15)]
        public void UnarmedForms_UseNativeDamageTypeAndOverrideHardenedHands(uint flags, int type, int bonus)
        {
            var npc = MakeNpc(out var go);
            npc.Body.SpellFlags = flags;
            var damage = new int[5];
            CombatAction.ApplyUnarmedSpellBonus(npc, Weapon.Unarmed(), damage);
            Assert.AreEqual(bonus, damage[type]);
            Assert.AreEqual(bonus, damage[0] + damage[1] + damage[2] + damage[3] + damage[4]);
            var armedDamage = new int[5];
            CombatAction.ApplyUnarmedSpellBonus(npc, new Weapon(), armedDamage);
            CollectionAssert.AreEqual(new int[5], armedDamage);
            Object.DestroyImmediate(go);
        }

        [TestCase(0, 0, 0, 1, 5)]
        [TestCase(30, 0, 0, 1, 5)]
        [TestCase(30, 1007, 0, 5, 35)]
        [TestCase(2, 1007, -4, 1, 3)]
        [TestCase(0, 1007, 20, 10, 10)]
        public void HumanoidFistsApplyWornGauntletAndStrengthToNormalAndFatigue(
            int gloveBonus, int location, int strengthBonus, int min, int max)
        {
            var attacker = MakeNpc(out var go);
            try
            {
                var glove = new GameObject("Gauntlet").AddComponent<WorldObject>();
                glove.transform.SetParent(go.transform);
                glove.Type = ObjectType.Armor;
                glove.InvLocation = location;
                glove.UnarmedBonusDamage = gloveBonus;
                attacker.Body.EnsureInventory().Add(glove);
                var weapon = WeaponResolver.For(attacker.Body, Weapon.Unarmed());
                var options = new CombatMath.AttackOptions { AttackerDamageBonus = strengthBonus };
                var damage = new int[Weapon.DamageTypeCount];
                CombatMath.ComputeDamage(attacker, attacker, weapon, options, false, (low, high) => low, damage);
                CollectionAssert.AreEqual(new[] { min, 0, 0, 0, min }, damage);
                CombatMath.ComputeDamage(attacker, attacker, weapon, options, false, (low, high) => high, damage);
                CollectionAssert.AreEqual(new[] { max, 0, 0, 0, max }, damage);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase(4)]
        [TestCase(8)]
        [TestCase(0x8000)]
        [TestCase(0x20000000)]
        public void NaturalAttackUsesTheMonstersFivePairsEvenWithGauntlets(int flags)
        {
            var attacker = MakeNpc(out var go);
            try
            {
                var glove = new GameObject("Gauntlet").AddComponent<WorldObject>();
                glove.transform.SetParent(go.transform);
                glove.Type = ObjectType.Armor;
                glove.InvLocation = EquipmentSlots.LocOf(EquipmentSlots.Gauntlet);
                glove.UnarmedBonusDamage = 30;
                attacker.Body.Type = ObjectType.Npc;
                attacker.Body.CritterFlags = flags;
                attacker.Body.NaturalDamage = new[] { 4, 6, 1, 2, 1, 3, 4, 7, 2, 5 };
                attacker.Body.EnsureInventory().Add(glove);
                var damage = new int[Weapon.DamageTypeCount];
                var options = new CombatMath.AttackOptions { AttackerDamageBonus = 3 };
                var fists = WeaponResolver.For(attacker.Body, Weapon.Unarmed());
                CombatMath.ComputeDamage(attacker, attacker, fists, options, false, (low, high) => low, damage);
                CollectionAssert.AreEqual(new[] { 7, 1, 1, 4, 5 }, damage);
                CombatMath.ComputeDamage(attacker, attacker, fists, options, false, (low, high) => high, damage);
                CollectionAssert.AreEqual(new[] { 9, 2, 3, 7, 8 }, damage);

                attacker.Body.NaturalDamage = null;
                CombatMath.ComputeDamage(attacker, attacker, fists, options, false, (low, high) => high, damage);
                CollectionAssert.AreEqual(new int[5], damage);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void NativeBlindnessAndBothCrippledArms_AffectAttackDifficulty()
        {
            var attacker = MakeNpc(out var aGo);
            var target = MakeNpc(out var tGo);
            var weapon = Weapon.Unarmed();
            var options = new CombatMath.AttackOptions();
            int baseline = CombatMath.ToHitDifficulty(attacker, target, weapon, options, 50);
            attacker.Body.CritterFlags = 0x80 | 0x200;
            Assert.AreEqual(baseline + 80, CombatMath.ToHitDifficulty(attacker, target, weapon, options, 50));
            target.Body.CritterFlags = 0x40;
            Assert.AreEqual(baseline + 30, CombatMath.ToHitDifficulty(attacker, target, weapon, options, 50));
            Object.DestroyImmediate(aGo);
            Object.DestroyImmediate(tGo);
        }

        [Test]
        public void InvisibleTargets_RequireDetectionOrExtraordinaryPerception()
        {
            var observer = MakeNpc(out var oGo);
            var target = MakeNpc(out var tGo);
            target.Body.SpellFlags = 1;
            Assert.IsFalse(AiKos.CanSeeSpellTarget(observer.Body, target.Body, 8));
            Assert.IsTrue(AiKos.CanSeeSpellTarget(observer.Body, target.Body, 20));
            observer.Body.SpellFlags = 0x200;
            Assert.IsTrue(AiKos.CanSeeSpellTarget(observer.Body, target.Body, 8));
            observer.Body.CritterFlags = 0x80;
            Assert.IsFalse(AiKos.CanSeeSpellTarget(observer.Body, target.Body, 20));
            Object.DestroyImmediate(oGo);
            Object.DestroyImmediate(tGo);
        }

        [Test]
        public void ApplyDamage_NormalResistance_ReducesByPercent()
        {
            var npc = MakeNpc(out var go, new[] { 50, 0, 0, 0, 0 }); // 50% NORMAL (res index 0)
            // DamageType {Normal=0,...}: 100 Normal damage.
            int dealt = CombatStats.ApplyDamage(npc, new[] { 100, 0, 0, 0, 0 });
            Assert.AreEqual(50, dealt); // 100 − 50%
            Object.DestroyImmediate(go);
        }

        [Test]
        public void ApplyDamage_FireDamage_UsesFireResistance_ProvingTheSwap()
        {
            // DamageType.Fire = index 3; it must map to RESISTANCE_TYPE_FIRE = index 1 (NOT poison=3).
            var npc = MakeNpc(out var go, new[] { 0, 80, 0, 0, 0 }); // 80% FIRE
            int dealt = CombatStats.ApplyDamage(npc, new[] { 0, 0, 0, 100, 0 }); // 100 Fire
            Assert.AreEqual(20, dealt); // 100 − 80%  → wrong mapping would give 100 (no reduction)
            Object.DestroyImmediate(go);
        }

        [Test]
        public void Resistance_Poison_AddsConBonus()
        {
            // object.c object_get_resistance: poison += 5·(CON−4) when positive. CON 14 → +50.
            var npc = MakeNpc(out var go, null, con: 14);
            Assert.AreEqual(50, CombatStats.Resistance(npc, 3)); // RESISTANCE_TYPE_POISON
            Object.DestroyImmediate(go);
        }

        [Test]
        public void EnsureCritter_AppliesHpDamage_SpawnsWoundedButAlive()
        {
            var go = new GameObject("wounded");
            var body = go.AddComponent<WorldObject>();
            body.Type = ObjectType.Npc; // null StatBase → CritterStats.Default(), MaxHp 30
            body.HpDamage = 10;

            var c = body.EnsureCritter();

            Assert.AreEqual(30, c.Stats.MaxHp);
            Assert.AreEqual(20, c.Stats.Hp); // MaxHp − HpDamage
            Object.DestroyImmediate(go);
        }

        [Test]
        public void EnsureCritter_DeadCorpse_HasZeroHp()
        {
            var go = new GameObject("corpse");
            var body = go.AddComponent<WorldObject>();
            body.Type = ObjectType.Npc;
            body.IsDead = true;
            body.HpDamage = 32000; // the kill sentinel — clamped to MaxHp so current HP reads 0

            var c = body.EnsureCritter();

            Assert.AreEqual(0, c.Stats.Hp);
            Object.DestroyImmediate(go);
        }

        [Test]
        public void RecomputeDerived_DeadCritter_NotRevived()
        {
            var go = new GameObject("dead");
            var body = go.AddComponent<WorldObject>();
            body.IsDead = true;
            var npc = new NpcCharacter(body, CritterStats.Default(), 0);
            npc.Stats.HpDamage = npc.Stats.MaxHp; // dead: 0 HP

            npc.RecomputeDerived(); // must NOT clamp a corpse back to 1 HP

            Assert.AreEqual(0, npc.Stats.Hp);
            Object.DestroyImmediate(go);
        }
    }
}
