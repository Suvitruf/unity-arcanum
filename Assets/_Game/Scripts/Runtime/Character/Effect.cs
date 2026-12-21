namespace Arcanum.Runtime.Character
{
    public enum EffectOperation { Add, Percent, Minimum, Maximum, Multiply, Divide }

    /// <summary>A native effect.mes modifier. The engine applies them in a fixed order
    /// (<c>effect_adjust_func</c>, effect.c:741): percent, multiply, divide, add, minimum, maximum.</summary>
    [System.Serializable]
    public sealed class EffectModifier
    {
        public string Attribute;
        public EffectOperation Operation;
        public int Value;
    }

    /// <summary>What produced an effect (engine <c>EFFECT_CAUSE_*</c>, effect.h). Used to remove the right
    /// effects when their source goes away — e.g. unequipping an item removes its <see cref="Item"/> effects.</summary>
    public enum EffectCause { Race, Background, Class, Bless, Curse, Item, Spell, Injury, Tech, Gender }

    /// <summary>
    /// A modifier bundle applied to a critter — the data half of Arcanum's effect system (engine
    /// <c>effect_adjust_stat_level</c> / <c>_resistance</c> / <c>_max_hit_points</c>). An effect contributes
    /// additive deltas that <see cref="CritterEffects.Recompute"/> folds into the critter's adjustment layers;
    /// behavioural effects (damage-over-time, invisibility) are a later extension. <see cref="Duration"/> ≤ 0 ⇒
    /// permanent until removed (worn items, race) — a positive value counts down (spells) via
    /// <see cref="CritterEffects.Tick"/>.
    /// </summary>
    public sealed class Effect
    {
        public int Id;
        public string Name;
        public EffectCause Cause;
        public object Source;        // the item/spell that caused it — for targeted removal (RemoveBySource)
        public long SpellInstanceId; // stable invocation identity; effect.mes ids are not unique spell instances
        public float Duration;       // seconds remaining; ≤ 0 ⇒ permanent (removed explicitly, not by ticking)

        /// <summary>The effect is part of what the critter IS — its race, class or gender, laid on from
        /// the object's authored effect list (<c>OBJ_F_CRITTER_EFFECTS_IDX</c>) whenever the critter is
        /// built. It is not written to a save: the next build lays it on again.</summary>
        public bool IsAuthored;

        public int[] StatDeltas;     // additive per Stat (Strength..Charisma); null ⇒ none
        public int[] ResistDeltas;   // additive per RESISTANCE_TYPE_* (5); null ⇒ none
        public int[] BasicSkillDeltas; // additive per BasicSkill (12); null ⇒ none
        public int[] TechSkillDeltas;  // additive per TechSkill (4); null ⇒ none
        public int AcDelta;          // flat AC bonus (effect_adjust_ac)
        public int MaxHpDelta;       // direct MaxHp bonus (effect_adjust_max_hit_points)
        public int MagickPointsDelta; // STAT_MAGICK_POINTS; feeds aptitude before the 50/55 conversion
        public int TechPointsDelta;   // STAT_TECH_POINTS; feeds aptitude before the 50/55 conversion
        public int AptitudeDelta;     // direct STAT_MAGICK_TECH_APTITUDE adjustment, after point conversion
        public EffectModifier[] Modifiers;

        public bool Permanent => Duration <= 0f;

        /// <summary>Convenience: a single-stat buff/curse (e.g. a +2 STR ring, a −3 DEX curse).</summary>
        public static Effect StatMod(string name, Stat stat, int amount, EffectCause cause = EffectCause.Spell,
            float duration = 0f, object source = null)
        {
            var deltas = new int[CritterStats.BasicCount];
            deltas[(int)stat] = amount;
            return new Effect { Name = name, Cause = cause, Duration = duration, Source = source, StatDeltas = deltas };
        }
    }
}
