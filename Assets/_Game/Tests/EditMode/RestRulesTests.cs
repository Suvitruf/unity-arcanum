using Arcanum.Runtime.Character;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>The pieces of the engine's sleep loop (sleep_ui.c 0x57B7F0): the heal rate with its
    /// effect adjustment and limits, and what an hour's jump of the clock does to poison.</summary>
    public sealed class RestRulesTests
    {
        private static PlayerCharacter Pc(int constitution)
        {
            var pc = new PlayerCharacter(null, CritterStats.Default());
            pc.Stats.SetBase(Stat.Constitution, constitution);
            return pc;
        }

        private static Effect HealRateEffect(EffectOperation operation, int value) => new Effect
        {
            Modifiers = new[]
            {
                new EffectModifier
                {
                    Attribute = "healrate",
                    Operation = operation,
                    Value = value,
                },
            },
        };

        [Test]
        public void HealRateIsAThirdOfConstitutionPlusOne()
        {
            Assert.That(DerivedStats.HealRate(Pc(8)), Is.EqualTo(3));
            Assert.That(DerivedStats.HealRate(Pc(11)), Is.EqualTo(4));
        }

        [Test]
        public void HealRateTakesItsEffectAndStaysWithinTheStatsLimits()
        {
            PlayerCharacter pc = Pc(8);
            pc.Effects.Add(HealRateEffect(EffectOperation.Add, 2));
            Assert.That(DerivedStats.HealRate(pc), Is.EqualTo(5));
            pc.Effects.Add(HealRateEffect(EffectOperation.Add, 10));
            Assert.That(DerivedStats.HealRate(pc), Is.EqualTo(6), "the stat stops at 6");

            PlayerCharacter cursed = Pc(8);
            cursed.Effects.Add(HealRateEffect(EffectOperation.Add, -10));
            Assert.That(DerivedStats.HealRate(cursed), Is.EqualTo(0), "and never goes below nothing");
        }

        [Test]
        public void AClockJumpFiresEachPoisonEventOnce()
        {
            // The engine reschedules from the new time: one damage tick and one recovery tick per jump,
            // however many would have come due in the hour.
            PlayerCharacter pc = Pc(8);
            pc.Stats.PoisonLevel = 100;
            pc.Stats.PoisonDamageSeconds = 3f;
            pc.Stats.PoisonRecoverySeconds = 40f;
            int damageBefore = pc.Stats.HpDamage;

            int dealt = PoisonEffects.FireOverdue(pc);
            Assert.That(dealt, Is.EqualTo(1));
            Assert.That(pc.Stats.HpDamage, Is.EqualTo(damageBefore + 1));
            Assert.That(pc.Stats.PoisonLevel, Is.EqualTo(100 - 8), "recovery is the constitution, once");
            Assert.That(pc.Stats.PoisonDamageSeconds, Is.EqualTo(15f));
            Assert.That(pc.Stats.PoisonRecoverySeconds, Is.EqualTo(120f));
        }

        [Test]
        public void AClockJumpDoesNothingToTheUnpoisoned()
        {
            PlayerCharacter pc = Pc(8);
            int damageBefore = pc.Stats.HpDamage;
            Assert.That(PoisonEffects.FireOverdue(pc), Is.Zero);
            Assert.That(pc.Stats.HpDamage, Is.EqualTo(damageBefore));
        }
    }
}
