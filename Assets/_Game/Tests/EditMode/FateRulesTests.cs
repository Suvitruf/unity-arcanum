using System;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Fate points (fate.c 0x4F50C0…0x4F52D0) and the consumers that are pure arithmetic: the
    /// attack (combat.c:964) and the save against magick (magictech.c:3369).</summary>
    public sealed class FateRulesTests
    {
        private static PlayerCharacter Pc(int points)
        {
            var pc = new PlayerCharacter(null, CritterStats.Default());
            pc.Story.FatePoints = points;
            return pc;
        }

        private static NpcCharacter Npc() => new NpcCharacter(null, CritterStats.Default(), 0);

        [Test]
        public void ArmingSpendsThePointAndSwitchingOffReturnsIt()
        {
            PlayerCharacter pc = Pc(2);
            Assert.IsTrue(FateRules.Activate(pc, Fate.CritHit));
            Assert.AreEqual(1, pc.Story.FatePoints);
            Assert.IsTrue(FateRules.IsArmed(pc, Fate.CritHit));
            Assert.IsFalse(FateRules.Activate(pc, Fate.CritHit), "one of each at a time");
            Assert.AreEqual(1, pc.Story.FatePoints);

            Assert.IsTrue(FateRules.Activate(pc, Fate.SaveAgainstMagick), "any number of different fates together");
            Assert.IsFalse(FateRules.Activate(pc, Fate.CritMiss), "no point left");

            Assert.IsTrue(FateRules.Deactivate(pc, Fate.CritHit));
            Assert.AreEqual(1, pc.Story.FatePoints);
            Assert.IsFalse(FateRules.Deactivate(pc, Fate.CritHit));
        }

        [Test]
        public void ResolvingUsesTheFateUpWithoutReturningThePoint()
        {
            PlayerCharacter pc = Pc(1);
            FateRules.Activate(pc, Fate.CritSuccessRepair);
            int told = 0;
            void Count(PlayerCharacter who, Fate what) => told++;
            FateRules.Resolved += Count;
            try
            {
                Assert.IsTrue(FateRules.Resolve(pc, Fate.CritSuccessRepair));
                Assert.IsFalse(FateRules.Resolve(pc, Fate.CritSuccessRepair));
            }
            finally { FateRules.Resolved -= Count; }

            Assert.AreEqual(0, pc.Story.FatePoints);
            Assert.AreEqual(1, told);
            Assert.IsFalse(FateRules.Resolve(Npc(), Fate.CritHit), "fate is a player's");
        }

        [Test]
        public void TheFullHealIsAtOnceAndNeverArmed()
        {
            PlayerCharacter pc = Pc(1);
            pc.Stats.HpDamage = 7;
            pc.Stats.FatigueDamage = 5;
            pc.Stats.PoisonLevel = 40;
            Assert.IsTrue(FateRules.Activate(pc, Fate.FullHeal));
            Assert.AreEqual(0, pc.Stats.HpDamage);
            Assert.AreEqual(0, pc.Stats.FatigueDamage);
            Assert.AreEqual(0, pc.Stats.PoisonLevel);
            Assert.IsFalse(FateRules.IsArmed(pc, Fate.FullHeal));
            Assert.AreEqual(0, pc.Story.FatePoints);
        }

        [Test]
        public void EachSkillHasItsFate()
        {
            Assert.AreEqual(Fate.CritSuccessPickPocket, FateRules.ForSkill(5));
            Assert.AreEqual(Fate.CritSuccessGambling, FateRules.ForSkill(8));
            Assert.AreEqual(Fate.CritSuccessHeal, FateRules.ForSkill(10));
            Assert.AreEqual(Fate.CritSuccessRepair, FateRules.ForSkill(12));
            Assert.AreEqual(Fate.CritSuccessPickLocks, FateRules.ForSkill(14));
            Assert.AreEqual(Fate.CritSuccessDisarmTraps, FateRules.ForSkill(15));
            Assert.IsNull(FateRules.ForSkill(6), "none for Prowling");
            Assert.IsNull(FateRules.ForSkill(2), "none for the weapon skills: any attack has its own");
        }

        // combat.c:964: the fate comes after the roll, the critical and the dodge — a miss becomes a
        // critical hit; and the first attack on the player by anybody else a critical miss.
        [Test]
        public void TheAttackFates()
        {
            PlayerCharacter pc = Pc(2);
            NpcCharacter npc = Npc();
            Func<int, int, int> worst = (min, max) => max; // every roll as high as it goes: a miss
            FateRules.Activate(pc, Fate.CritHit);
            AttackResult struck = CombatMath.ResolveAttack(pc, npc, Weapon.Unarmed(), rng: worst, rollDamage: false);
            Assert.IsTrue(struck.Hit && struck.Critical && !struck.Dodged);
            Assert.IsFalse(FateRules.IsArmed(pc, Fate.CritHit));
            AttackResult plain = CombatMath.ResolveAttack(pc, npc, Weapon.Unarmed(), rng: worst, rollDamage: false);
            Assert.IsFalse(plain.Hit, "the next attack is rolled as ever");

            FateRules.Activate(pc, Fate.CritMiss);
            Func<int, int, int> best = (min, max) => min; // every roll as low as it goes: a hit
            AttackResult onPlayer = CombatMath.ResolveAttack(npc, pc, Weapon.Unarmed(), rng: best, rollDamage: false);
            Assert.IsTrue(!onPlayer.Hit && onPlayer.Critical);
            Assert.IsFalse(FateRules.IsArmed(pc, Fate.CritMiss));
        }

        [Test]
        public void ExtraordinaryWillpowerRejectsMaintainedMagickBeforeTheD20()
        {
            var spell = new Spell { ResistStat = (int)Stat.Willpower, MaintainPeriod = 5 };
            var dice = new CountingRandom();
            Assert.IsFalse(SpellRules.ResistRoll(spell, false, false, 0, 0, 19, true, dice).Resisted);
            Assert.AreEqual(2, dice.Rolls);
            Assert.IsTrue(SpellRules.ResistRoll(spell, false, false, 0, 0, 20, true, dice).Resisted);
            Assert.AreEqual(3, dice.Rolls);
            Assert.IsTrue(SpellRules.ResistRoll(spell, false, false, 0, 0, 20, true, dice, true).Resisted);
            Assert.AreEqual(3, dice.Rolls);
        }

        [Test]
        public void TheSaveAgainstMagickSeedsTenPercentWithoutAD100()
        {
            var spell = new Spell { ResistStat = -1 };
            var dice = new CountingRandom();
            SpellResistOutcome saved = SpellRules.ResistRoll(spell, false, false, 0, 0, 0, true, dice, fatedSave: true);
            Assert.AreEqual(10, saved.DamageReductionPercent);
            Assert.AreEqual(36, SpellRules.ReduceDamage(40, saved.DamageReductionPercent));
            Assert.AreEqual(0, dice.Rolls, "no resistance roll, and this spell has no saving throw");
            SpellResistOutcome plain = SpellRules.ResistRoll(spell, false, false, 0, 0, 0, true, dice);
            Assert.AreEqual(0, plain.DamageReductionPercent);
            Assert.AreEqual(1, dice.Rolls);
        }

        private sealed class CountingRandom : Random
        {
            public int Rolls;

            public override int Next(int minValue, int maxValue)
            {
                Rolls++;
                return maxValue - 1;
            }
        }
    }
}
