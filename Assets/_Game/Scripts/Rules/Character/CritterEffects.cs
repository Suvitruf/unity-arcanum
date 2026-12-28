using System.Collections.Generic;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// The active <see cref="Effect"/>s on a critter and the aggregation that turns them into the critter's
    /// stat/resistance/AC adjustment layers (engine effect.c). On any change it re-sums every active effect:
    /// stat deltas go into <see cref="CritterStats.AddAdjustment"/>, max-HP into <see cref="CritterStats.MaxHpAdjust"/>,
    /// resistance/AC and aptitude into local totals read by combat and the critter — then calls <see cref="Critter.RecomputeDerived"/>
    /// (recalc MaxHp/fatigue + clamp-if-living), so adding/removing an effect can never passively kill the owner.
    ///
    /// Permanent effects (worn items, race; <see cref="Effect.Permanent"/>) are removed explicitly when their
    /// source goes away; timed effects (spells) count down in <see cref="Tick"/>, which a per-frame caller drives.
    /// </summary>
    public sealed class CritterEffects
    {
        private readonly Critter _owner;
        private readonly List<Effect> _active = new List<Effect>();
        private readonly int[] _resist = new int[5]; // RESISTANCE_TYPE_COUNT — aggregated effect resist deltas

        public CritterEffects(Critter owner)
        {
            _owner = owner;
            owner.Stats.EffectSource = this;
            owner.Skills.EffectSource = this;
        }

        /// <summary>Native effect_adjust_func (effect.c:741): percentages accumulate, then the product of
        /// the multipliers, the product of the divisors, the additions, and the strongest lower and upper
        /// bounds — in that order. The supplied addition is the legacy additive adjustment layer.</summary>
        public int Adjust(string attribute, int value, int addition = 0)
            => Adjust(attribute, value, addition, -1);

        // charedit_refresh_stat colors a second calculation with innate causes excluded.
        internal int WithoutInnate(string attribute, Stat stat, int value)
            => Adjust(attribute, value, 0, (int)stat);

        private int Adjust(string attribute, int value, int addition, int nonInnateStat)
        {
            int percent = 0, minimum = -1, maximum = -1, multiply = 1, divide = 1;
            foreach (Effect effect in _active)
            {
                if (nonInnateStat >= 0)
                {
                    if (effect.Cause is EffectCause.Race or EffectCause.Class or EffectCause.Background or EffectCause.Gender)
                        continue;
                    if (effect.StatDeltas != null && nonInnateStat < effect.StatDeltas.Length)
                        addition += effect.StatDeltas[nonInnateStat];
                }
                if (effect.Modifiers == null) continue;
                foreach (EffectModifier modifier in effect.Modifiers)
                {
                    if (modifier == null || !string.Equals(modifier.Attribute, attribute, System.StringComparison.OrdinalIgnoreCase)) continue;
                    switch (modifier.Operation)
                    {
                        case EffectOperation.Add: addition += modifier.Value; break;
                        case EffectOperation.Percent: percent += modifier.Value; break;
                        case EffectOperation.Multiply: multiply *= modifier.Value; break;
                        case EffectOperation.Divide: divide *= modifier.Value; break;
                        case EffectOperation.Minimum:
                            if (minimum == -1 || minimum < modifier.Value) minimum = modifier.Value;
                            break;
                        case EffectOperation.Maximum:
                            if (maximum == -1 || maximum > modifier.Value) maximum = modifier.Value;
                            break;
                    }
                }
            }
            if (percent != 0) value = value * (100 + percent) / 100;
            if (multiply != 1) value *= multiply;
            if (divide != 1 && divide != 0) value /= divide;
            value += addition;
            if (minimum != -1 && value < minimum) value = minimum;
            if (maximum != -1 && value > maximum) value = maximum;
            return value;
        }

        private static readonly string[] ResistanceCodes =
            { "resistdamage", "resistfire", "resistelectrical", "resistpoison", "resistmagic" };

        public int AdjustResistance(int resistanceType, int value) =>
            resistanceType >= 0 && resistanceType < ResistanceCodes.Length
                ? Adjust(ResistanceCodes[resistanceType], value, ResistDelta(resistanceType)) : value;

        public IReadOnlyList<Effect> Active => _active;
        /// <summary>Aggregated flat AC bonus from all active effects (read by <c>CombatStats.ArmorClass</c>).</summary>
        public int AcDelta { get; private set; }
        public int MagickPointsDelta { get; private set; }
        public int TechPointsDelta { get; private set; }
        public int AptitudeDelta { get; private set; }
        /// <summary>Aggregated resistance bonus for a <c>RESISTANCE_TYPE_*</c> (read by <c>CombatStats.Resistance</c>).</summary>
        public int ResistDelta(int resistanceType) =>
            resistanceType >= 0 && resistanceType < _resist.Length ? _resist[resistanceType] : 0;

        /// <summary>Lays an effect on (engine <c>effect_add</c>, effect.c:488-535). When it moves the
        /// maximum of the hit points or of the fatigue, the damage moves by as much, so what the
        /// critter HAS stays as it was: a strength bonus raises the ceiling and heals nothing.</summary>
        public void Add(Effect e)
        {
            if (e == null) return;
            Pools before = Before();
            _active.Add(e);
            Changed(before);
        }

        /// <summary>Takes an effect off (engine <c>effect_remove_internal</c>, effect.c:709-724): the
        /// damage follows the maximum again, never below zero.</summary>
        public bool Remove(Effect e)
        {
            Pools before = Before();
            if (!_active.Remove(e)) return false;
            Changed(before);
            return true;
        }

        // The pools as they stand before the list changes.
        private readonly struct Pools
        {
            public readonly int MaxHp, MaxFatigue, HpDamage, FatigueDamage;

            public Pools(CritterStats stats)
            {
                MaxHp = stats.MaxHp;
                MaxFatigue = stats.MaxFatigue;
                HpDamage = stats.HpDamage;
                FatigueDamage = stats.FatigueDamage;
            }
        }

        private Pools Before() => new Pools(_owner.Stats);

        // The list changed in play: the layers are summed anew, and the damage is moved by what the
        // maxima moved (object_hp_damage_set / critter_fatigue_damage_set floor it at zero). Nothing
        // is moved while the critter is being built or loaded — see Rebuilding.
        private void Changed(Pools before)
        {
            Recompute();
            if (_rebuilding > 0) return;
            CritterStats stats = _owner.Stats;
            int diff = stats.MaxHp - before.MaxHp;
            if (diff != 0) stats.HpDamage = System.Math.Max(0, before.HpDamage + diff);
            diff = stats.MaxFatigue - before.MaxFatigue;
            if (diff != 0) stats.FatigueDamage = System.Math.Max(0, before.FatigueDamage + diff);
        }

        private int _rebuilding;

        /// <summary>For the time a critter is put together — built from its object, loaded from a
        /// save, given its race and background — effects are laid on and taken off without touching
        /// the damage: the engine reads those lists from the object and adds nothing. Dispose ends it.</summary>
        public RebuildScope Rebuilding()
        {
            _rebuilding++;
            return new RebuildScope(this);
        }

        public readonly struct RebuildScope : System.IDisposable
        {
            private readonly CritterEffects _effects;

            internal RebuildScope(CritterEffects effects) => _effects = effects;

            public void Dispose()
            {
                if (_effects != null && _effects._rebuilding > 0) _effects._rebuilding--;
            }
        }

        private void RemoveAt(int index)
        {
            Pools before = Before();
            _active.RemoveAt(index);
            Changed(before);
        }

        /// <summary>Removes the FIRST effect whose <see cref="Effect.Id"/> matches — one stacked instance
        /// per call (engine <c>effect_remove_one_typed</c>). False when absent.</summary>
        public bool RemoveFirstById(int id)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].Id != id) continue;
                RemoveAt(i);
                return true;
            }
            return false;
        }

        /// <summary>Leaves exactly <paramref name="count"/> effects of an id on the critter — the engine's
        /// <c>effect_remove_all_typed</c> followed by so many <c>effect_add</c>s.</summary>
        public void SetCount(int id, int count, System.Func<Effect> make)
        {
            for (int i = 0; i < _active.Count; i++)
                if (_active[i].Id == id) RemoveAt(i--);
            for (int i = 0; i < count && make != null; i++)
            {
                Effect effect = make();
                if (effect == null) break;
                Add(effect);
            }
        }

        /// <summary>How many effects of an id the critter carries.</summary>
        public int Count(int id)
        {
            int n = 0;
            foreach (Effect effect in _active)
                if (effect.Id == id) n++;
            return n;
        }

        /// <summary>Removes every effect from a given source (e.g. an unequipped item). Returns how many.</summary>
        public int RemoveBySource(object source)
        {
            // effect_remove_all_caused_by removes in list order. Damage floors at
            // zero after each change, even when two modifiers cancel out in total.
            int removed = 0;
            for (int i = 0; i < _active.Count; i++)
            {
                if (!ReferenceEquals(_active[i].Source, source)) continue;
                RemoveAt(i--);
                removed++;
            }
            return removed;
        }

        /// <summary>Expire timed modifiers in list order. Permanent effects are skipped.</summary>
        public void Tick(float deltaSeconds)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                Effect e = _active[i];
                if (e.Permanent) continue;
                e.Duration -= deltaSeconds;
                if (e.Duration <= 0f) RemoveAt(i--);
            }
        }

        /// <summary>Re-derive all adjustment layers from the active effects, then recompute derived pools + clamp.</summary>
        public void Recompute()
        {
            CritterStats stats = _owner.Stats;
            CritterSkills skills = _owner.Skills;
            stats.ClearAdjustments();
            skills.ClearAdjustments();
            for (int i = 0; i < _resist.Length; i++) _resist[i] = 0;
            int maxHp = 0, ac = 0, magickPoints = 0, techPoints = 0, aptitude = 0;

            foreach (Effect e in _active)
            {
                if (e.StatDeltas != null)
                    for (int s = 0; s < CritterStats.BasicCount && s < e.StatDeltas.Length; s++)
                        stats.AddAdjustment((Stat)s, e.StatDeltas[s]);
                if (e.ResistDeltas != null)
                    for (int r = 0; r < _resist.Length && r < e.ResistDeltas.Length; r++)
                        _resist[r] += e.ResistDeltas[r];
                if (e.BasicSkillDeltas != null)
                    for (int s = 0; s < CritterSkills.BasicCount && s < e.BasicSkillDeltas.Length; s++)
                        skills.AddBasicAdjustment((BasicSkill)s, e.BasicSkillDeltas[s]);
                if (e.TechSkillDeltas != null)
                    for (int s = 0; s < CritterSkills.TechCount && s < e.TechSkillDeltas.Length; s++)
                        skills.AddTechAdjustment((TechSkill)s, e.TechSkillDeltas[s]);
                maxHp += e.MaxHpDelta;
                ac += e.AcDelta;
                magickPoints += e.MagickPointsDelta;
                techPoints += e.TechPointsDelta;
                aptitude += e.AptitudeDelta;
            }

            stats.MaxHpAdjust = maxHp;
            AcDelta = ac;
            MagickPointsDelta = magickPoints;
            TechPointsDelta = techPoints;
            AptitudeDelta = aptitude;
            _owner.RecomputeDerived(); // recompute MaxHp/fatigue (incl. MaxHpAdjust) + clamp a living critter
        }
    }
}
