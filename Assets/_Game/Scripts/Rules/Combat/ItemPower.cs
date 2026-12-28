namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// Ports item.c's magick/tech item-effectiveness math: how well a critter's aptitude (positive =
    /// magickal, negative = technological) drives an item of the given complexity (the item field
    /// <c>OBJ_F_ITEM_MAGIC_TECH_COMPLEXITY</c>, same sign convention), and the counter-aptitude ratio a
    /// target imposes. Aptitudes are nullable: null = not a critter (the engine's obj-type guard).
    /// </summary>
    public static class ItemPower
    {
        /// <summary>item_effective_power (item.c 0x4614A0): the usable share of the item's complexity —
        /// the average of complexity and the owner's aptitude, clamped between 0 and the complexity
        /// (an opposing-aptitude owner gets 0). A non-critter owner uses the full complexity.</summary>
        public static int EffectivePower(int complexity, int? ownerAptitude)
        {
            if (ownerAptitude == null) return complexity;
            int power = (complexity + ownerAptitude.Value) / 2;
            if (complexity < 0)
                return power > 0 ? 0 : (power < complexity ? complexity : power);
            return power < 0 ? 0 : (power > complexity ? complexity : power);
        }

        /// <summary>item_effective_power_ratio (0x461540): the percentage of the item's power the owner
        /// realises (100 for a neutral item).</summary>
        public static int EffectivePowerRatio(int complexity, int? ownerAptitude)
            => complexity == 0 ? 100 : 100 * EffectivePower(complexity, ownerAptitude) / complexity;

        /// <summary>item_adjust_magic (item.c:482), including the inverse adjustment for tech items.</summary>
        public static int AdjustMagic(int value, int complexity, int? ownerAptitude)
        {
            if (value == 0 || complexity == 0) return value;
            int scaled = value * EffectivePower(complexity, ownerAptitude) / complexity;
            return complexity > 0 ? scaled : value - scaled;
        }

        /// <summary>item_aptitude_crit_failure_chance (0x461700): a technological item fails in the hands of
        /// a magickal owner. Checked before the attack is rolled.</summary>
        public static int MisfireChance(int complexity, int? ownerAptitude)
            => complexity >= 0 || ownerAptitude == null || ownerAptitude.Value <= 0 ? 0 : -complexity * ownerAptitude.Value / 100;

        /// <summary>sub_461620 (0x461620): the resistance ratio a target's OPPOSING aptitude imposes on an
        /// item's effect — a tech-y target shrugs off a magick item (and vice versa), softened when the
        /// source leans the same way as the item. 0 when either side isn't a critter.</summary>
        public static int AdjustmentRatio(int complexity, int? sourceAptitude, int? targetAptitude)
        {
            if (sourceAptitude == null || targetAptitude == null) return 0;
            int source = sourceAptitude.Value, target = targetAptitude.Value;
            if (complexity > 0 && target < 0)
                return source < 0 ? -target : -target * (100 - source) / 100;
            if (complexity < 0 && target > 0)
                return source > 0 ? target : target * (100 + source) / 100;
            return 0;
        }
    }
}
