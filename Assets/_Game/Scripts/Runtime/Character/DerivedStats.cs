namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// The engine's derived secondary stats (stat.c <c>stat_level_get</c> 0x4B0000, cases at :557–603) —
    /// computed from the primaries, displayed on the character sheet. Item/effect adjustments to these
    /// aren't modelled (the engine adds <c>stat_base_get</c> adjustments on top); these are the base rules.
    /// </summary>
    public static class DerivedStats
    {
        // Beauty → reaction modifier lookup (stat.c:179 stat_reaction_tbl, indexed by beauty−1).
        private static readonly int[] ReactionTbl =
        {
            -65, -52, -42, -33, -25, -18, -12, -7, -3, 0, 3, 7, 12, 18, 25, 33, 42, 52, 65, 75,
        };

        public static int CarryWeight(CritterStats s) => CarryWeight(s, s.Effective(Stat.Strength));

        /// <summary>STAT_CARRY_WEIGHT (stat.c:557) at a given effective strength: 500 a point, the
        /// "carry" effects, and the stat's limits 300…10000.</summary>
        public static int CarryWeight(CritterStats s, int strength)
        {
            int value = 500 * strength;
            if (s.EffectSource != null) value = s.EffectSource.Adjust("carry", value);
            return System.Math.Max(300, System.Math.Min(10000, value));
        }

        /// <summary>STR − 10, halved when negative (a weakling swings softly, not catastrophically).</summary>
        public static int DamageBonus(CritterStats s)
        {
            int v = s.Effective(Stat.Strength) - 10;
            return v < 0 ? v / 2 : v;
        }

        public static int AcAdjustment(CritterStats s) => s.Effective(Stat.Dexterity) - 10;

        /// <summary>DEX, +5 for extraordinary (≥20) dexterity.</summary>
        public static int Speed(CritterStats s)
            => s.Effective(Stat.Dexterity) + (s.Effective(Stat.Dexterity) >= 20 ? 5 : 0);

        public static int HealRate(CritterStats s) => (s.Effective(Stat.Constitution) + 1) / 3;

        /// <summary>STAT_HEAL_RATE as the engine reads it for a critter (stat_level_get): the base rate,
        /// the "healrate" effect adjustment, and the stat's limits 0…6.</summary>
        public static int HealRate(Critter c)
        {
            if (c == null) return 0;
            int rate = c.Effects.Adjust("healrate", HealRate(c.Stats));
            return rate < 0 ? 0 : rate > MaxHealRate ? MaxHealRate : rate;
        }

        private const int MaxHealRate = 6;

        public static int PoisonRecovery(CritterStats s) => s.Effective(Stat.Constitution);

        /// <summary>Beauty through the reaction table; extraordinary beauty switches to
        /// <c>2·(5·BEA − 50)</c> (stat.c:590–599).</summary>
        public static int ReactionModifier(Critter c)
        {
            if (c == null) return 0;
            int modifier = c.Effects.Adjust("beautyreaction", ReactionModifier(c.Stats));
            return modifier < -65 ? -65 : modifier > 200 ? 200 : modifier; // the stat's limits (stat.c:58, 94)
        }

        /// <summary>The same from the bare stats — no effects, no limits.</summary>
        public static int ReactionModifier(CritterStats s)
        {
            int beauty = s.Effective(Stat.Beauty);
            if (beauty >= 20) return 2 * (5 * beauty - 50);
            if (beauty < 1) beauty = 1;
            if (beauty > ReactionTbl.Length) beauty = ReactionTbl.Length;
            return ReactionTbl[beauty - 1];
        }

        /// <summary>Effective STAT_MAX_FOLLOWERS: charisma / 4, expert persuasion's bonus, effects,
        /// then native stat bounds 1..7 (stat.c:376,601). The stats-only overload has no training bonus.</summary>
        public static int MaxFollowers(CritterStats s) => MaxFollowers(s, SkillTraining.None);

        public static int MaxFollowers(Critter critter) => critter == null ? 0
            : MaxFollowers(critter.Stats, critter.Skills.BasicTraining(BasicSkill.Persuasion));

        private static int MaxFollowers(CritterStats stats, SkillTraining persuasion)
        {
            int value = stats.Effective(Stat.Charisma) / 4;
            if (persuasion >= SkillTraining.Expert) value++;
            if (stats.EffectSource != null) value = stats.EffectSource.Adjust("maxfollowers", value);
            return System.Math.Max(1, System.Math.Min(7, value));
        }
    }
}
