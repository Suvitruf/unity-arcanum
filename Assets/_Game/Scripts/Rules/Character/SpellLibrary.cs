using System.Collections.Generic;
using Arcanum.Magick;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// A small FALLBACK spell set for when the real data isn't mounted (no install found) — the live catalog
    /// comes from <see cref="SpellRulesResolver"/> (rules/spelllist.mes) and replaces this at boot. Values
    /// mirror the real entries: <i>Minor Healing</i> heals 5–30 scaled, <i>Harm</i> deals 3–40 Normal scaled,
    /// <i>Strength of Earth</i> is a MAINTAINED +4 ST buff (effect.mes #161 × 4, upkeep 1 fatigue / 10 s).
    /// Ids are the real spell numbers so eye-candy and script checks line up.
    /// </summary>
    public static class SpellLibrary
    {
        public static readonly Spell MinorHealing = new Spell
        {
            Id = 60,
            Name = "Minor Healing",
            College = MagickCollege.NecromanticWhite,
            Level = 1,
            FatigueCost = 5,
            Target = SpellTarget.Other,
            HealMin = 5,
            HealMax = 30,
            HealScaled = true,
        };

        public static readonly Spell Harm = new Spell
        {
            Id = 55,
            Name = "Harm",
            College = MagickCollege.NecromanticBlack,
            Level = 1,
            FatigueCost = 5,
            Target = SpellTarget.Other,
            Offensive = true,
            DamageMin = new[] { 3, 0, 0, 0, 0 },
            DamageMax = new[] { 40, 0, 0, 0, 0 },
            DamageScaled = true,
        };

        public static readonly Spell StrengthOfEarth = new Spell
        {
            Id = 15,
            Name = "Strength of Earth",
            College = MagickCollege.Earth,
            Level = 1,
            FatigueCost = 5,
            Target = SpellTarget.Other,
            EffectNum = 161,
            EffectCount = 4,        // rules/effect.mes #161 = +1 ST, applied 4×
            MaintainCost = 1,
            MaintainPeriod = 10,   // maintained: 1 fatigue / 10 s until dropped
        };

        /// <summary>Spells a fresh mage starts with — enough to show every payload path.</summary>
        public static IEnumerable<Spell> Starter => new[] { MinorHealing, StrengthOfEarth, Harm };
    }
}
