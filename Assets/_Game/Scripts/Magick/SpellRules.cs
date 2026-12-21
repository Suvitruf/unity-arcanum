using System;

namespace Arcanum.Magick
{
    /// <summary>The outcome of the spell resistance roll (engine <c>sub_4537B0</c>, magictech.c).</summary>
    public struct SpellResistOutcome
    {
        /// <summary>The spell fizzles completely against this target (nothing is applied).</summary>
        public bool Resisted;
        /// <summary>Percent (0–100) shaved off any damage the spell deals — the engine's "partial resist"
        /// (<c>field_144</c>): non-fatal for the spell, but damage components lose this share (min 1 point).</summary>
        public int DamageReductionPercent;
    }

    /// <summary>
    /// The engine's spell math, ported as pure functions from arcanum-ce (magictech.c / spell.c) so it can be
    /// unit-tested and reused without touching the runtime. Randomness is injected (<see cref="Random"/> /
    /// roll parameters) — the caller owns the dice.
    /// </summary>
    public static class SpellRules
    {
        /// <summary>Casting is allowed while it won't drop fatigue to −15 or below (magictech.c
        /// <c>sub_450420</c>: <c>fatigue − cost &lt;= −15 ⇒ fail</c>) — you can overexert into the red.</summary>
        public const int MinFatigueAfterCast = -15;

        /// <summary>Maintained-spell slots = Intelligence / 4, max 5 (spell_ui.c <c>spell_ui_maintain_add</c> /
        /// magictech.c <c>sub_450B90</c>).</summary>
        public const int MaxMaintainSlots = 5;

        /// <summary>Default willpower requirement per spell level 1–5 (magictech.c <c>dword_5B0DE0</c>).</summary>
        public static readonly int[] DefaultWillpowerByLevel = { 6, 9, 12, 15, 18 };

        /// <summary>Minimum character level per spell level 1–5 (spell.c <c>spell_minimum_levels</c>).</summary>
        public static readonly int[] MinCharacterLevelBySpellLevel = { 1, 1, 5, 10, 15 };

        /// <summary>The displayed fatigue cost — engine <c>spell_cast_cost</c> (spell.c 0x4B1660):
        /// base cost, ×2 for dwarves, ÷2 with the spell's college mastered.</summary>
        public static int CastCost(Spell spell, bool isDwarf, bool masteredCollege)
        {
            int cost = spell.FatigueCost;
            if (isDwarf) cost *= 2;
            if (masteredCollege) cost /= 2;
            return cost;
        }

        /// <summary>Retail 0x45082B tests the original low bit before applying the dwarf multiplier.</summary>
        public static int ChargeCost(Spell spell, bool isDwarf, bool masteredCollege)
        {
            int cost = spell.FatigueCost;
            if (spell.Id >= 0 && spell.Id < 80 && masteredCollege) cost = (cost + 1) / 2;
            if (isDwarf) cost *= 2;
            return cost;
        }

        /// <summary>Upkeep cost per maintain tick — engine <c>spell_maintain_cost</c>: ×2 for dwarves
        /// (mastery does NOT reduce upkeep; it doubles duration instead).</summary>
        public static int MaintainCost(Spell spell, bool isDwarf)
        {
            int cost = spell.MaintainCost;
            if (isDwarf) cost *= 2;
            return cost;
        }

        /// <summary>College mastery doubles the time between upkeep payments (spell_maintain_cost).</summary>
        public static float MaintainIntervalSeconds(Spell spell, bool masteredCollege) =>
            spell.MaintainPeriod * (masteredCollege ? 2f : 1f);

        /// <summary>Whether a caster with this much fatigue left can pay a cost (may overexert to −14).</summary>
        public static bool CanPayFatigue(int currentFatigue, int cost) =>
            currentFatigue - cost > MinFatigueAfterCast;

        /// <summary>How many spells this Intelligence can maintain at once (INT/4, capped at the 5 UI slots).</summary>
        public static int MaintainSlots(int intelligence) => Math.Min(MaxMaintainSlots, MaintainCapacity(intelligence));

        public static int MaintainCapacity(int intelligence) => intelligence / 4;

        /// <summary>
        /// A scaled amount (mes <c>Dmg_Flags: Scaled</c>) — the engine does NOT roll these
        /// (<c>MTComponentDamage_ProcFunc</c>/<c>Heal</c>): the caster's magick aptitude (0–100) walks the
        /// range: <c>min + aptitude·(max−min)/100</c>; at aptitude ≤ 0 the spell only does <c>min</c>.
        /// </summary>
        public static int ScaledAmount(int min, int max, int casterAptitude)
        {
            if (casterAptitude <= 0) return min;
            return min + casterAptitude * (max - min) / 100;
        }

        /// <summary>
        /// The spell duration in seconds — engine <c>sub_453FA0</c>/<c>sub_455250</c> (magictech.c):
        /// <c>period + max(0, DurationLevel − casterStatLevel)·DurationModifier</c> per tick (a lower caster
        /// stat means a LONGER effect for the 13 stat-driven spells — the level acts as a countdown base),
        /// ×2 when the caster mastered the college; ticks = DurationTriggerCount + the final expiry
        /// (the engine schedules trigger-count MAINTAIN ticks, then the END tick).
        /// </summary>
        public static float DurationSeconds(Spell spell, int casterStatLevel, bool masteredCollege)
        {
            return DurationIntervalSeconds(spell, casterStatLevel, masteredCollege) * (spell.DurationTriggerCount + 1);
        }

        /// <summary>The interval between duration callbacks, before the final END phase.</summary>
        public static float DurationIntervalSeconds(Spell spell, int casterStatLevel, bool masteredCollege)
        {
            if (!spell.HasDuration) return 0f;

            int perTick = Math.Max(1, spell.DurationPeriod);
            if (spell.DurationStat >= 0)
            {
                int level = spell.DurationLevel - casterStatLevel;
                if (level < 0) level = 0;
                perTick += level * spell.DurationModifier;
            }
            if (perTick <= 0) perTick = 1;

            float seconds = perTick;
            if (masteredCollege) seconds *= 2f;
            return seconds;
        }

        /// <summary>
        /// The resistance roll for one target — engine <c>sub_4537B0</c> (magictech.c), the check that runs
        /// per-target when the spell's BEGIN action applies. Tech spells, self-casts and unresistable spells
        /// never roll (pass <see cref="Spell.NoResist"/> through <paramref name="unresistable"/>).
        /// </summary>
        /// <param name="magicResistance">Target's magick resistance % (RESISTANCE_TYPE_MAGIC).</param>
        /// <param name="targetAptitude">Target's magick(+)/tech(−) aptitude; negative boosts resistance:
        /// <c>res = 100 − (100−res)·(apt+100)/100</c>.</param>
        /// <param name="resistStatLevel">Target's level in the spell's saving-throw stat (ignored when the
        /// spell has no <see cref="Spell.ResistStat"/> or the target isn't a critter — pass 0).</param>
        /// <param name="targetIsCritter">Saving throws only apply to critters.</param>
        /// <param name="rng">The dice — d100 for the resistance roll, d20 for the saving throw.</param>
        public static SpellResistOutcome ResistRoll(
            Spell spell, bool selfCast, bool unresistable,
            int magicResistance, int targetAptitude, int resistStatLevel, bool targetIsCritter,
            Random rng, bool fatedSave = false)
        {
            var outcome = new SpellResistOutcome();
            if (selfCast || unresistable) return outcome;

            int reduction = 0;
            int saveBonus = 0;

            // Magic-resistance leg (skipped for self-cast above).
            int resistance = magicResistance;
            if (targetAptitude < 0)
                resistance = 100 - (100 - resistance) * (targetAptitude + 100) / 100;

            // 0x4538B3 stores 10 in the run. The separate global holds 100, not a d20 bonus.
            int chance = 0;
            if (fatedSave) reduction = 10;
            else
            {
                chance = rng.Next(1, 101); // random_between(1, 100)
                if (chance < resistance)
                    reduction = resistance - chance;
            }

            if (!fatedSave && resistance > 0 && !spell.HasDamage && spell.MaintainPeriod <= 0)
            {
                if (spell.ResistStat != -1)
                {
                    saveBonus = reduction / 10; // +1 save per 10% (partial) resistance
                }
                else if (chance < resistance)
                {
                    // No saving throw defined — resistance alone decides, and it decided.
                    outcome.Resisted = true;
                    return outcome;
                }
            }

            // Saving-throw leg (spells with a Resist: stat, against critters only).
            if (spell.ResistStat != -1 && targetIsCritter)
            {
                if (spell.ResistStat == 6 && resistStatLevel >= 20)
                    return new SpellResistOutcome { Resisted = true };
                int difficulty = spell.ResistValue + resistStatLevel - saveBonus;
                if (difficulty > 0)
                {
                    int roll = rng.Next(1, 21); // random_between(1, 20)
                    if (roll <= difficulty)
                    {
                        reduction += difficulty - roll;
                        if (spell.HasDamage)
                        {
                            if (reduction < 50) reduction = 50; // damaging spells lose at least half
                        }
                        else if (spell.MaintainPeriod == 0)
                        {
                            outcome.Resisted = true; // non-damaging, non-maintained ⇒ fizzles outright
                            return outcome;
                        }
                    }
                }
            }

            outcome.DamageReductionPercent = reduction; // 0x453AB9 retains the full margin for upkeep
            return outcome;
        }

        /// <summary>Apply a partial-resist reduction to one damage amount — engine
        /// <c>MTComponentDamage_ProcFunc</c>: shave <paramref name="reductionPercent"/> off, minimum 1 point.</summary>
        public static int ReduceDamage(int damage, int reductionPercent)
        {
            if (reductionPercent <= 0 || damage <= 0) return damage;
            int resisted = reductionPercent * damage / 100;
            if (resisted == 0) resisted = 1;
            return damage - resisted;
        }
    }
}
