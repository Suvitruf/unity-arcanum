using Arcanum.Runtime.Character;
using NUnit.Framework;

namespace Arcanum.Formats.Tests
{
    /// <summary>Engine <c>critter_give_xp</c> (critter.c:1837): every award passes through the character's
    /// "xpgain" effects (<c>effect_adjust_xp_gain</c>).</summary>
    public sealed class ExperienceGainTests
    {
        private static PlayerCharacter Pc() => new PlayerCharacter(null, CritterStats.Default());

        [Test]
        public void AwardIsPaidInFullWithoutAnEffect()
        {
            PlayerCharacter pc = Pc();
            pc.GiveExperience(800);
            Assert.That(pc.Xp, Is.EqualTo(800));
        }

        [Test]
        public void XpGainEffectScalesTheAward()
        {
            PlayerCharacter pc = Pc();
            pc.Effects.Add(new Effect
            {
                Name = "effect.mes 339",
                Modifiers = new[]
                {
                    new EffectModifier
                    {
                        Attribute = "xpgain",
                        Operation = EffectOperation.Percent,
                        Value = 10,
                    },
                },
            });

            int reported = 0;
            pc.ExperienceAwarded += xp => reported = xp;
            pc.GiveExperience(800);
            Assert.That(pc.Xp, Is.EqualTo(880));
            Assert.That(reported, Is.EqualTo(880));
        }

        // Retail 0x45F143: easy adds a half of the award, hard takes a quarter of it away (arcanum-ce
        // takes a half), in whole numbers, and before the effects.
        [TestCase(GameDifficulty.Easy, 800, 1200)]
        [TestCase(GameDifficulty.Normal, 800, 800)]
        [TestCase(GameDifficulty.Hard, 800, 600)]
        [TestCase(GameDifficulty.Easy, 3, 4)]
        [TestCase(GameDifficulty.Hard, 3, 3)]
        [TestCase(GameDifficulty.Hard, 7, 6)]
        public void DifficultyScalesTheAward(GameDifficulty difficulty, int award, int expected)
        {
            PlayerCharacter pc = Pc();
            pc.DifficultySource = () => difficulty;
            pc.GiveExperience(award);
            Assert.That(pc.Xp, Is.EqualTo(expected));
        }

        [Test]
        public void DifficultyIsAppliedBeforeTheEffects()
        {
            PlayerCharacter pc = Pc();
            pc.DifficultySource = () => GameDifficulty.Hard;
            pc.Effects.Add(new Effect
            {
                Name = "effect.mes 339",
                Modifiers = new[]
                {
                    new EffectModifier
                    {
                        Attribute = "xpgain",
                        Operation = EffectOperation.Percent,
                        Value = 10,
                    },
                },
            });

            pc.GiveExperience(7); // 7 - 7/4 = 6, then +10 % of 6 in whole numbers
            Assert.That(pc.Xp, Is.EqualTo(pc.Effects.Adjust("xpgain", 6)));
        }

        [Test]
        public void TheDifficultyIsReadWhenTheAwardIsGiven()
        {
            PlayerCharacter pc = Pc();
            GameDifficulty difficulty = GameDifficulty.Normal;
            pc.DifficultySource = () => difficulty;
            pc.GiveExperience(100);
            difficulty = GameDifficulty.Easy;
            pc.GiveExperience(100);
            Assert.That(pc.Xp, Is.EqualTo(250));
        }

        [Test]
        public void NothingIsPaidForNothing()
        {
            PlayerCharacter pc = Pc();
            pc.GiveExperience(0);
            Assert.That(pc.Xp, Is.Zero);
        }
    }
}
