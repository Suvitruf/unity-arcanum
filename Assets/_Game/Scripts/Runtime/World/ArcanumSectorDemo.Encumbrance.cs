using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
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
        private MesFile _critterMes, _itemMes;

        private static bool IsCritter(WorldObject obj) => obj && (obj.Type == ObjectType.Npc || obj.Type == ObjectType.Pc);

        /// <summary>The level of a critter's load right now (<see cref="Encumbrance"/>), −1 for anything
        /// that is not a critter.</summary>
        public int EncumbranceLevelOf(WorldObject holder)
            => IsCritter(holder) && holder.EnsureCritter() is Critter critter ? Encumbrance.Level(holder, critter) : -1;

        /// <summary>The name of a level as the inventory shows it (<c>critter_encumbrance_level_name</c>,
        /// critter.c:2242).</summary>
        public string EncumbranceLevelName(int level)
            => MesLine(ref _critterMes, "mes/critter.mes", EncumbranceNameBase + System.Math.Clamp(level, Encumbrance.None, Encumbrance.Severe));

        /// <summary>The inventory's three statements about a critter's load (inven_ui.c:3140-3180,
        /// <c>mes/inven_ui.mes</c> 9, 10, 11): the total weight, the level with the weight it ends at, and
        /// the speed left.</summary>
        /// <summary>A line of <c>mes/inven_ui.mes</c>.</summary>
        public string InventoryLine(int number) => MesLine(ref _invenUiMes, "mes/inven_ui.mes", number);

        public string LoadSummary(WorldObject holder, string separator, bool showSpeed = true)
        {
            if (!IsCritter(holder) || !(holder.EnsureCritter() is Critter critter)) return "";
            int weight = Encumbrance.TotalWeight(holder, critter), level = Encumbrance.Level(holder, critter);
            int bound = Encumbrance.UpperBound(level, DerivedStats.CarryWeight(critter.Stats));
            string Line(int n) => MesLine(ref _invenUiMes, "mes/inven_ui.mes", n);
            return $"{Line(9)}: {weight} {Line(6)}{separator}{Line(10)}: {EncumbranceLevelName(level)} ({bound})"
                + (showSpeed ? $"{separator}{Line(11)}: {Arcanum.Runtime.Combat.CombatStats.Speed(critter)}" : "");
        }

        /// <summary>The load of a critter in full, for the console and probes: weight against carry
        /// weight, the live level and the latched penalty, the pending fatigue tick.</summary>
        public string DescribeLoad(WorldObject holder)
        {
            if (!IsCritter(holder) || !(holder.EnsureCritter() is Critter critter)) return "not a critter";
            int level = Encumbrance.Level(holder, critter);
            CritterStats stats = critter.Stats;
            return $"weight={Encumbrance.TotalWeight(holder, critter)} carry={DerivedStats.CarryWeight(stats)} level={level}"
                + $" name={EncumbranceLevelName(level)} penalties={critter.Effects.Count(Encumbrance.EffectId)}"
                + $" speed={Arcanum.Runtime.Combat.CombatStats.Speed(critter)} fatigue={stats.Fatigue}/{stats.MaxFatigue}"
                + $" tick={(stats.EncumbranceDamageSeconds < 0f ? "none" : stats.EncumbranceDamageSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture))}"
                + $" canRun={CritterMovement.CanRun(holder, critter)}";
        }

        /// <summary><c>critter_encumbrance_level_recalc</c> (critter.c:2172, retail 0x45F820): nothing
        /// unless the level differs from what it was before the change; then the speed penalty is taken
        /// off and laid on once per level, the local player is told (unless the item only changed places),
        /// and a level that costs fatigue arms its tick. A tick already waiting is neither cancelled nor
        /// hurried — the load put down still costs the one that was due.</summary>
        internal void ReweighLoad(WorldObject holder, int levelBefore, bool quiet)
        {
            if (levelBefore < 0 || !IsCritter(holder) || !(holder.EnsureCritter() is Critter critter)) return;
            int level = Encumbrance.Level(holder, critter);
            if (level == levelBefore) return;

            critter.Effects.SetCount(Encumbrance.EffectId, Encumbrance.PenaltyCount(level), () =>
                RaceStatsResolver.BuildEffect(_effectMes, Encumbrance.EffectId, "Encumbrance", EffectCause.Item, 0f));
            critter.Stats.WeighedStrength = critter.Stats.Effective(Stat.Strength);

            if (!quiet && holder == _playerObject)
                ShowHudWarning(MesLine(ref _critterMes, "mes/critter.mes", EncumbranceMessageBase + level)); // critter.c:2206

            // The tick runs on the simulation's clock, so the critter has to be one it steps.
            if (Encumbrance.Arm(critter.Stats, level)) _sim?.Register(critter);
        }

        // stat_base_set / effect_add / effect_remove (stat.c:720, effect.c:517, :709): strength has
        // changed under a load. The level before is the one the old strength gave.
        private void OnCarrierStrengthChanged(Critter critter, int strengthBefore)
        {
            WorldObject body = critter?.Body;
            if (!IsCritter(body)) return;
            int before = Encumbrance.LevelFor(Encumbrance.TotalWeight(body, critter),
                DerivedStats.CarryWeight(critter.Stats, strengthBefore));
            ReweighLoad(body, before, quiet: false);
        }

        /// <summary><c>item_check_insert</c> (item.c:3649, retail 0x466510): a critter is not handed an
        /// item that would take its load over its carry weight.</summary>
        internal bool IsTooHeavyFor(WorldObject item, WorldObject holder)
        {
            if (!item || !IsCritter(holder) || !(holder.EnsureCritter() is Critter critter)) return false;
            return Encumbrance.TotalWeight(holder, critter) + CritterMovement.ItemWeight(item, critter)
                   > DerivedStats.CarryWeight(critter.Stats);
        }
    }
}
