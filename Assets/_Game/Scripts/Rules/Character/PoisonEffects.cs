using System;
using Arcanum.Runtime.Combat;

namespace Arcanum.Runtime.Character
{
    /// <summary>Native STAT_POISON_LEVEL timeevents: damage every 15 seconds, recovery every 120.</summary>
    public static class PoisonEffects
    {
        public static int DamagePerTick(int poisonLevel) => poisonLevel <= 0 ? 0 : poisonLevel < 200 ? 1 : poisonLevel < 550 ? 2 : 3;

        /// <summary>What a creature sheds of its poison at a time — STAT_POISON_RECOVERY: Constitution
        /// through the creature's <c>poisonrate</c> effects, within the stat's limits of 1…20
        /// (stat.c:57, 93, 1059).</summary>
        public static int PoisonRecovery(Critter critter)
        {
            int recovery = critter.Effects.Adjust("poisonrate", critter.Stats.Effective(Stat.Constitution));
            return recovery < 1 ? 1 : recovery > 20 ? 20 : recovery;
        }

        /// <summary>The clock jumped (an hour slept or waited): the pending damage and recovery events are
        /// both overdue, and the engine fires each of them once and schedules the next from the new time —
        /// one tick of each per jump, however long it was. Returns the HP damage dealt.</summary>
        public static int FireOverdue(Critter critter)
        {
            if (critter == null) return 0;
            CritterStats stats = critter.Stats;
            bool inactive = critter.Body && critter.Body.Off;
            int damage = 0;
            if (stats.PoisonDamageSeconds >= 0f)
            {
                stats.PoisonDamageSeconds = -1f;
                if (stats.PoisonLevel > 0)
                {
                    if (!inactive) damage += Bite(critter);
                    stats.PoisonDamageSeconds = 15f;
                }
            }

            if (stats.PoisonRecoverySeconds >= 0f)
            {
                stats.PoisonRecoverySeconds = -1f;
                if (stats.PoisonLevel > 0)
                {
                    if (!inactive)
                        stats.PoisonLevel -= PoisonRecovery(critter);
                    if (stats.PoisonLevel > 0) stats.PoisonRecoverySeconds = 120f;
                }
            }

            return damage;
        }

        // stat.c:1042: the hit points it takes show the splash of poison.
        private static int Bite(Critter critter)
        {
            int taken = CombatStats.ApplyDamage(critter, new[] { DamagePerTick(critter.Stats.PoisonLevel), 0, 0, 0, 0 });
            if (taken > 0) SpellHitRules.Wound(critter, null, DamageType.Poison, taken);
            return taken;
        }

        /// <summary>Advances both timers in chronological order. Returns HP damage actually dealt;
        /// callers finalize death through the same world path used by other damage sources.</summary>
        public static int Tick(Critter critter, float seconds)
        {
            if (critter == null || seconds <= 0f) return 0;
            CritterStats stats = critter.Stats;
            int damage = 0;
            while (seconds > 0f)
            {
                float damageDue = stats.PoisonDamageSeconds < 0f ? float.PositiveInfinity : stats.PoisonDamageSeconds;
                float recoveryDue = stats.PoisonRecoverySeconds < 0f ? float.PositiveInfinity : stats.PoisonRecoverySeconds;
                float next = Math.Min(damageDue, recoveryDue);
                if (float.IsPositiveInfinity(next)) break;
                float step = Math.Min(seconds, next);
                if (stats.PoisonDamageSeconds >= 0f) stats.PoisonDamageSeconds -= step;
                if (stats.PoisonRecoverySeconds >= 0f) stats.PoisonRecoverySeconds -= step;
                seconds -= step;
                if (next > step) break;
                bool inactive = critter.Body && critter.Body.Off;
                if (stats.PoisonDamageSeconds == 0f)
                {
                    stats.PoisonDamageSeconds = -1f;
                    if (stats.PoisonLevel > 0)
                    {
                        if (!inactive) damage += Bite(critter);
                        stats.PoisonDamageSeconds = 15f;
                    }
                }
                if (stats.PoisonRecoverySeconds == 0f)
                {
                    stats.PoisonRecoverySeconds = -1f;
                    if (stats.PoisonLevel > 0)
                    {
                        if (!inactive)
                        {
                            int recovery = PoisonRecovery(critter);
                            stats.PoisonLevel -= recovery;
                        }
                        if (stats.PoisonLevel > 0) stats.PoisonRecoverySeconds = 120f;
                    }
                }
            }
            return damage;
        }
    }
}
