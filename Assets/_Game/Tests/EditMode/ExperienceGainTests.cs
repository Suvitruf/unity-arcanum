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

        [Test]
        public void NothingIsPaidForNothing()
        {
            PlayerCharacter pc = Pc();
            pc.GiveExperience(0);
            Assert.That(pc.Xp, Is.Zero);
        }
    }
}
