using System.Collections.Generic;

namespace Arcanum.Runtime.Character
{
    /// <summary>Arcanum's 8 basic stats — order MUST match the engine's <c>STAT_*</c> enum (stat.h), since
    /// the <c>OBJ_F_CRITTER_STAT_BASE</c> array is indexed by it: Perception precedes Willpower.</summary>
    public enum Stat { Strength, Dexterity, Constitution, Beauty, Intelligence, Perception, Willpower, Charisma }

    /// <summary>
    /// A critter's stats: the 8 basic stats plus the derived pools (HP, fatigue). Base values come from
    /// the object's <c>OBJ_F_CRITTER_STAT_BASE</c> (parsed later); <see cref="Effective"/> will add
    /// item/effect adjustments. Shared by players and NPCs (lives on <see cref="Critter"/>).
    /// </summary>
    public sealed class CritterStats
    {
        public const int BasicCount = 8;
        private const int StatLevelIndex = 17;  // STAT_LEVEL's index in the STAT_* array
        private const int StatRaceIndex = 27;   // STAT_RACE's

        private readonly int[] _base = new int[BasicCount];
        // Item/effect adjustments layered on top of the base stats (engine effect_adjust_stat_level). Populated
        // by the effects/equipment layer; Effective() = base + adjustment, and the derived pools read Effective.
        private readonly int[] _adjust = new int[BasicCount];
        private static readonly string[] StatCodes = { "st", "dx", "cn", "be", "in", "pe", "wp", "ch" };
        internal CritterEffects EffectSource;
        internal World.WorldObject Body;
        internal int ContextAdjustment(int stat) => Body?.StatWorld?.StatAdjustment?.Invoke(Body, stat) ?? 0;
        private int _poisonLevel;
        public float PoisonDamageSeconds = -1f;
        public float PoisonRecoverySeconds = -1f;

        // FATIGUE_EVENT_RECOVERY is scheduled on the first debit. Further damage or
        // complete healing before it fires does not replace the pending event.
        internal const float FatigueRecoveryInterval = 80f;
        public float FatigueRecoverySeconds = -1f;
        internal long RestingSinceMs = -1;

        /// <summary>Game seconds until the pending fatigue tick of a heavy load (−1: none), and the
        /// game seconds it has been waiting — see <c>World.Encumbrance</c>.</summary>
        public float EncumbranceDamageSeconds = -1f;
        public float EncumbranceWaitedSeconds;

        /// <summary>The <see cref="LastingStrength"/> the load was last weighed against (−1: not looked at yet).</summary>
        public int WeighedStrength = -1;

        /// <summary>Native STAT_POISON_LEVEL, clamped to 0..1000. Poison damages on its own timers.</summary>
        public int PoisonLevel
        {
            get => _poisonLevel;
            set
            {
                _poisonLevel = Effective(Stat.Constitution) >= 20 ? 0 : System.Math.Max(0, System.Math.Min(1000, value));
                if (_poisonLevel > 0)
                {
                    if (PoisonDamageSeconds < 0f) PoisonDamageSeconds = 15f;
                    if (PoisonRecoverySeconds < 0f) PoisonRecoverySeconds = 120f;
                }
                RecalculateDerived();
            }
        }

        public int MaxHp { get; private set; }      // derived (RecalculateDerived); = HpAdj + 4·HpPts + WP + 2·(STR+LVL) + 4
        public int HpDamage { get; set; }
        public int MaxFatigue { get; private set; }  // derived; = 4·FatiguePts + FatigueAdj + 2·(LVL+CON) + WP + 4
        private int _fatigueDamage;
        internal Critter Owner;
        public int FatigueDamage
        {
            get => _fatigueDamage;
            set
            {
                bool wasConscious = _fatigueDamage < MaxFatigue;
                _fatigueDamage = System.Math.Max(0, value);
                if (_fatigueDamage == 0) return;
                if (FatigueRecoverySeconds < 0f) FatigueRecoverySeconds = FatigueRecoveryInterval;
                if (wasConscious && value >= MaxFatigue && Combat.CombatStats.IsUnconscious(Owner))
                {
                    Casting.Maintenance?.EndAll(Owner);
                    if (Owner.Body) Combat.CombatScriptCallbacks.World.EquipmentEvent(Owner.Body, null,
                        Combat.CombatScriptCallbacks.ParentGoingUnconscious);
                }
            }
        }
        public int Level { get; private set; } = 1;  // remembered so RecalculateDerived() can re-run on a stat change

        // Base HP/fatigue point fields (OBJ_F_HP_PTS/_ADJ, OBJ_F_CRITTER_FATIGUE_PTS/_ADJ); 0 until parsed/chargen.
        public int HpPts, HpAdj, FatiguePts, FatigueAdj;
        public int MaxHpAdjust;  // direct MaxHp bonus from effects (engine effect_adjust_max_hit_points); set by CritterEffects

        public int Base(Stat s) => _base[(int)s];
        public void SetBase(Stat s, int value) => _base[(int)s] = value;

        /// <summary>The current item/effect adjustment on a stat (engine <c>effect_adjust_stat_level</c>).</summary>
        public int Adjustment(Stat s) => _adjust[(int)s];
        public void SetAdjustment(Stat s, int value) => _adjust[(int)s] = value;
        public void AddAdjustment(Stat s, int delta) => _adjust[(int)s] += delta;
        /// <summary>Zero all stat adjustments — call before re-summing worn-item/effect bonuses.</summary>
        public void ClearAdjustments() { for (int i = 0; i < BasicCount; i++) _adjust[i] = 0; }

        /// <summary>The critter's race as the engine stores it (<c>STAT_RACE</c>, 0 human … 10 orc): it
        /// sets the most a stat can read (<see cref="RaceCaps"/>).</summary>
        public int RaceIndex;

        public int SheetAdjustment(Stat stat)
        {
            int value = Base(stat);
            return EffectSource == null ? _adjust[(int)stat]
                : EffectSource.WithoutInnate(StatCodes[(int)stat], stat, value) - value;
        }

        /// <summary>Base + item/effect adjustment, within the stat's limits (engine
        /// <c>stat_level_get</c>, stat.c:513-526): never below 1, and never above the race's maximum —
        /// 20 for most, so a guard of strength 20 with a class effect of +2 still reads 20.</summary>
        public int Effective(Stat s) => EffectiveAtBase(s, _base[(int)s]);

        /// <summary>Strength without what comes and goes by itself — poison, light, water, the hour. A load is
        /// weighed anew only when the base value or an effect changes (stat.c:720, effect.c:517, :709).</summary>
        public int LastingStrength => WithEffects(Stat.Strength, _base[(int)Stat.Strength]);

        internal int EffectiveAtBase(Stat s, int proposed)
        {
            int value = proposed + ContextAdjustment((int)s);
            if (s == Stat.Strength || s == Stat.Dexterity)
            {
                int poison = EffectSource != null ? EffectSource.Adjust("poisonlevel", _poisonLevel) : _poisonLevel;
                value -= System.Math.Max(0, System.Math.Min(3, poison / 100));
            }
            return WithEffects(s, value);
        }

        private int WithEffects(Stat s, int value)
        {
            int v = EffectSource != null
                ? EffectSource.Adjust(StatCodes[(int)s], value, _adjust[(int)s])
                : value + _adjust[(int)s];
            int max = RaceCaps.MaxStat(RaceIndex, s);
            return v < 1 ? 1 : v > max ? max : v;
        }

        public int Hp => MaxHp - HpDamage;
        public int Fatigue => MaxFatigue - FatigueDamage;

        /// <summary>Recomputes <see cref="MaxHp"/>/<see cref="MaxFatigue"/> from the effective primaries + level
        /// (engine object_hp_max / critter_fatigue_max). Sets <see cref="Level"/> for later parameterless re-runs.</summary>
        public void RecalculateDerived(int level) { Level = level; RecalculateDerived(); }

        /// <summary>Recompute the derived pools at the current <see cref="Level"/> — call after a stat
        /// adjustment changes (an item equipped/removed, an effect applied/expired).</summary>
        public void RecalculateDerived()
        {
            int str = Effective(Stat.Strength), con = Effective(Stat.Constitution), wp = Effective(Stat.Willpower);
            int hp = HpAdj + 4 * HpPts + wp + 2 * (str + Level) + 4;
            int fatigue = 4 * FatiguePts + FatigueAdj + 2 * (Level + con) + wp + 4;
            MaxHp = EffectSource != null ? EffectSource.Adjust("maxhps", hp, MaxHpAdjust) : hp + MaxHpAdjust;
            MaxFatigue = EffectSource != null ? EffectSource.Adjust("maxfatigue", fatigue) : fatigue;
        }

        /// <summary>Caps accumulated damage so the pools stay non-fatal after a MaxHp-lowering recompute (e.g.
        /// unequipping a +CON item): a critter that was alive keeps ≥ 1 HP. Combat death is NOT routed through
        /// here — it sets <c>HpDamage = MaxHp</c> directly — so this only prevents *passive* death from a stat
        /// drop. Call it on the stat-change path (see <c>Critter.RecomputeDerived</c>), never after dealing damage.
        /// <para>Fatigue deliberately has NO upper clamp: the engine's fatigue damage exceeds the max freely
        /// (critter.c:462 clamps ≥ 0 only), so CURRENT fatigue goes negative — spell overexertion casts into
        /// the red down to −14 (magictech.c:1645), and ≤ 0 is unconscious (critter_is_unconscious).</para></summary>
        public void ClampToAlive()
        {
            if (MaxHp > 0 && HpDamage > MaxHp - 1) HpDamage = MaxHp - 1;
        }

        /// <summary>A fresh character's stats — the engine's <c>stat_default_values</c>: every primary stat 8,
        /// with derived HP/fatigue recomputed for the given level.</summary>
        public static CritterStats Default(int level = 1)
        {
            var s = new CritterStats();
            for (int i = 0; i < BasicCount; i++) s._base[i] = 8;
            s.RecalculateDerived(level);
            return s;
        }

        /// <summary>Builds stats from a parsed <c>OBJ_F_CRITTER_STAT_BASE_IDX</c> array (keyed by <c>STAT_*</c>):
        /// STR..CHA = 0..7, LEVEL = 17. Loads the 8 primaries and derives HP/fatigue from the critter's level
        /// (defaulting to 1 if the proto stores none). A base stat of 0 (key absent in the sparse array) falls
        /// back to 8 so a partially-authored critter isn't crippled.</summary>
        public static CritterStats FromStatBase(IReadOnlyList<int> statBase)
        {
            if (statBase == null) return Default();
            var s = new CritterStats();
            for (int i = 0; i < BasicCount; i++)
                s._base[i] = (i < statBase.Count && statBase[i] > 0) ? statBase[i] : 8;
            int level = (StatLevelIndex < statBase.Count && statBase[StatLevelIndex] > 0) ? statBase[StatLevelIndex] : 1;
            if (statBase.Count > StatRaceIndex) s.RaceIndex = statBase[StatRaceIndex];
            s.RecalculateDerived(level);
            if (statBase.Count > 24) s.PoisonLevel = statBase[24];
            return s;
        }

        /// <summary>Copies the 8 primary stats from a parsed <c>OBJ_F_CRITTER_STAT_BASE</c> array (engine
        /// <c>STAT_*</c> order). Indices beyond the primaries (carry weight, level, age…) are ignored here.</summary>
        public void LoadBaseStats(IReadOnlyList<int> statBase)
        {
            if (statBase == null) return;
            for (int i = 0; i < BasicCount && i < statBase.Count; i++) _base[i] = statBase[i];
        }
    }
}
