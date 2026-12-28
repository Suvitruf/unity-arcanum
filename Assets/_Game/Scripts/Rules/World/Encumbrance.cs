using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// How heavily a critter is loaded (critter.c 0x45F790 on): seven levels by the share of its carry
    /// weight its inventory takes, each costing speed, and the three heaviest costing fatigue on a timer.
    /// The level is never stored — every reader asks for it anew; what is latched on the critter is the
    /// speed penalty (effect 158, once per level) and the pending fatigue tick, both set when the level
    /// is found to have changed.
    /// </summary>
    public static class Encumbrance
    {
        public const int None = 0, Light = 1, Moderate = 2, Medium = 3, Significant = 4, Heavy = 5, Severe = 6;

        /// <summary><c>EFFECT_ENCUMBRANCE</c> (effect.h): <c>rules/effect.mes</c> 158, "speed -2".</summary>
        public const int EffectId = 158;

        // critter.c:68-76 (retail 0x5B306C): the level is the first whose share of the carry weight the
        // load stays under.
        private static readonly int[] Ratios = { 15, 30, 45, 60, 75, 90, 100 };

        // fatigue_damage_delay_tbl, critter.c:52-60 (retail 0x5B3050), in game seconds.
        private static readonly int[] FatigueDelaySeconds = { 0, 0, 0, 0, 600, 60, 5 };

        /// <summary><c>item_total_weight</c> (item.c:390): everything in the inventory list — worn items
        /// and the backpack alike. Gold weighs nothing.</summary>
        public static int TotalWeight(WorldObject actor, Critter critter)
        {
            int weight = 0;
            if (actor && actor.Inventory != null)
            {
                foreach (WorldObject item in actor.Inventory)
                    if (item) weight += CritterMovement.ItemWeight(item, critter);
            }

            return weight;
        }

        /// <summary><c>item_check_insert</c> (item.c:3649, retail 0x466510): a critter is not handed an item that would take its load
        /// over its carry weight. One that it holds already is counted twice, as there.</summary>
        /// <param name="swappedWith">For a swap (item.c:2594): the thing that takes the place of the first. Both are out of the pack
        /// then and neither is counted.</param>
        public static bool IsTooHeavyFor(WorldObject item, WorldObject holder, WorldObject swappedWith = null)
        {
            if (!item || !Interaction.IsCreature(holder) || !(holder.EnsureCritter() is Critter critter)) return false;
            int weight = CritterMovement.ItemWeight(item, critter);
            int load = TotalWeight(holder, critter);
            if (swappedWith) load -= weight + CritterMovement.ItemWeight(swappedWith, critter);
            return load + weight > DerivedStats.CarryWeight(critter.Stats);
        }

        /// <summary><c>critter_encumbrance_level_get</c> for a load and a carry weight.</summary>
        public static int LevelFor(int weight, int carryWeight)
        {
            for (int level = None; level < Severe; level++)
                if (weight < carryWeight * Ratios[level] / 100) return level;
            return Severe;
        }

        /// <summary>The level a critter is at right now. Anything that is not a critter is at the
        /// heaviest (critter.c:2146).</summary>
        public static int Level(WorldObject actor, Critter critter)
        {
            if (!actor || critter == null || (actor.Type != ObjectType.Npc && actor.Type != ObjectType.Pc)) return Severe;
            return LevelFor(TotalWeight(actor, critter), DerivedStats.CarryWeight(critter.Stats));
        }

        /// <summary>The load at which a level ends — what the inventory shows in brackets after the
        /// level's name (inven_ui.c:3161).</summary>
        public static int UpperBound(int level, int carryWeight)
            => carryWeight * Ratios[System.Math.Clamp(level, None, Severe)] / 100;

        /// <summary>How many times the speed penalty is laid on: once per level, and twice more at the
        /// heaviest (critter.c:2185-2196).</summary>
        public static int PenaltyCount(int level) => level >= Severe ? Severe + 2 : System.Math.Max(None, level);

        /// <summary>Game seconds between two fatigue ticks at a level; 0 where the load costs none.</summary>
        public static int FatigueDelay(int level) => FatigueDelaySeconds[System.Math.Clamp(level, None, Severe)];

        /// <summary><c>critter_fatigue_timeevent_schedule</c> of the damage kind (critter.c:1378): one
        /// pending tick per critter — one that is already waiting is left as it is, never re-timed.
        /// True when a tick was armed.</summary>
        public static bool Arm(CritterStats stats, int level)
        {
            int delay = FatigueDelay(level);
            if (stats == null || delay == 0 || stats.EncumbranceDamageSeconds >= 0f) return false;
            stats.EncumbranceDamageSeconds = delay;
            stats.EncumbranceWaitedSeconds = 0f;
            return true;
        }

        /// <summary>Lets game time pass for the pending tick, firing it when it falls due. A jump of the
        /// clock (an hour slept) fires it once, with the whole wait behind it, as the engine fires an
        /// overdue event once per pass.</summary>
        public static void Tick(Critter critter, float gameSeconds)
        {
            CritterStats stats = critter?.Stats;
            if (stats == null || stats.EncumbranceDamageSeconds < 0f || gameSeconds <= 0f) return;
            stats.EncumbranceWaitedSeconds += gameSeconds;
            stats.EncumbranceDamageSeconds -= gameSeconds;
            if (stats.EncumbranceDamageSeconds > 0f) return;
            Fire(critter);
        }

        // critter_fatigue_timeevent_process, FATIGUE_EVENT_DAMAGE (critter.c:1304-1371, retail 0x45E610).
        private static void Fire(Critter critter)
        {
            CritterStats stats = critter.Stats;
            float waited = stats.EncumbranceWaitedSeconds;
            stats.EncumbranceDamageSeconds = -1f;
            stats.EncumbranceWaitedSeconds = 0f;
            if (stats.Hp <= 0 || (critter.Body && critter.Body.IsDead)) return; // the dead: the chain ends here

            // The time waited, in units of eighty game seconds: 7 at the ten minutes of the fourth level,
            // 1 at the heavier two, more after a jump of the clock.
            int points = System.Math.Max(1, (int)waited / 8 / 10);
            int fatigue = stats.Fatigue;
            if (fatigue >= 5)
            {
                // It never takes the last points: a load alone does not knock anybody out.
                if (fatigue - points < 5) points = 1;
                stats.FatigueDamage += points;
            }

            // The tick asks for the level only now — a load put down meanwhile still cost this one tick.
            if (critter.Body) Arm(stats, Level(critter.Body, critter));
        }
    }
}
