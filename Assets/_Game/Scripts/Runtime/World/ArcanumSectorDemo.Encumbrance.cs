using Arcanum.Runtime.Character;

namespace Arcanum.Runtime.World
{
    // The weight a critter carries (critter.c 0x45F790-0x45F820, item.c 0x466510): the level of its load
    // is weighed again whenever an item goes in or out of its inventory or its strength changes, and a
    // change of level lays the speed penalty on anew, tells the player, and — from the "significant"
    // load on — starts the fatigue it costs. The rules are in Encumbrance; this is where the world
    // applies them.
    public sealed partial class ArcanumSectorDemo
    {
        // mes/critter.mes: 11 "You are no longer encumbered." … 17 "severely encumbered", in the order of
        // the levels; 18-24 are the levels' names. mes/item.mes 101: "The item is too heavy."
        private const int EncumbranceMessageBase = 11, EncumbranceNameBase = 18, TooHeavyLine = 101;

        /// <summary>The level of a critter's load right now (<see cref="Encumbrance"/>), −1 for anything
        /// that is not a critter.</summary>
        public int EncumbranceLevelOf(WorldObject holder)
            => Interaction.IsCreature(holder) && holder.EnsureCritter() is Critter critter ? Encumbrance.Level(holder, critter) : -1;

        /// <summary>The name of a level as the inventory shows it (<c>critter_encumbrance_level_name</c>,
        /// critter.c:2242).</summary>
        public string EncumbranceLevelName(int level)
            => _texts.Critter(EncumbranceNameBase + System.Math.Clamp(level, Encumbrance.None, Encumbrance.Severe));

        /// <summary>The inventory's three statements about a critter's load (inven_ui.c:3140-3180,
        /// <c>mes/inven_ui.mes</c> 9, 10, 11): the total weight, the level with the weight it ends at, and
        /// the speed left.</summary>
        public string LoadSummary(WorldObject holder, string separator, bool showSpeed = true)
        {
            if (!Interaction.IsCreature(holder) || !(holder.EnsureCritter() is Critter critter)) return "";
            int weight = Encumbrance.TotalWeight(holder, critter), level = Encumbrance.Level(holder, critter);
            int bound = Encumbrance.UpperBound(level, DerivedStats.CarryWeight(critter.Stats));
            string Line(int n) => _texts.Inventory(n);
            return $"{Line(9)}: {weight} {Line(6)}{separator}{Line(10)}: {EncumbranceLevelName(level)} ({bound})"
                + (showSpeed ? $"{separator}{Line(11)}: {Arcanum.Runtime.Combat.CombatStats.Speed(critter)}" : "");
        }

        /// <summary><c>critter_encumbrance_level_recalc</c> (critter.c:2172, retail 0x45F820): nothing
        /// unless the level differs from what it was before the change; then the speed penalty is taken
        /// off and laid on once per level, the local player is told (unless the item only changed places),
        /// and a level that costs fatigue arms its tick. A tick already waiting is neither cancelled nor
        /// hurried — the load put down still costs the one that was due.</summary>
        internal void ReweighLoad(WorldObject holder, int levelBefore, bool quiet)
        {
            if (levelBefore < 0 || !Interaction.IsCreature(holder) || !(holder.EnsureCritter() is Critter critter)) return;
            int level = Encumbrance.Level(holder, critter);
            if (level == levelBefore) return;

            critter.Effects.SetCount(Encumbrance.EffectId, Encumbrance.PenaltyCount(level), () =>
                _tables.BuildEffect(Encumbrance.EffectId, "Encumbrance", EffectCause.Item));
            critter.Stats.WeighedStrength = critter.Stats.LastingStrength;

            if (!quiet && holder == _playerObject)
                _messages.Warn(_texts.Critter(EncumbranceMessageBase + level)); // critter.c:2206

            // The tick runs on the simulation's clock, so the critter has to be one it steps.
            if (Encumbrance.Arm(critter.Stats, level)) _sim?.Register(critter);
        }

        // stat_base_set / effect_add / effect_remove (stat.c:720, effect.c:517, :709): strength has
        // changed under a load. The level before is the one the old strength gave.
        private void OnCarrierStrengthChanged(Critter critter, int strengthBefore)
        {
            WorldObject body = critter?.Body;
            if (!Interaction.IsCreature(body)) return;
            // A load brings back the penalty first and the spell on the strength later: they fit again, nothing is new.
            if (critter.Effects.Count(Encumbrance.EffectId) == Encumbrance.PenaltyCount(Encumbrance.Level(body, critter))) return;
            int before = Encumbrance.LevelFor(Encumbrance.TotalWeight(body, critter),
                DerivedStats.CarryWeight(critter.Stats, strengthBefore));
            ReweighLoad(body, before, quiet: false);
        }
    }
}
