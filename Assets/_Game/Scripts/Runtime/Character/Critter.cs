using Arcanum.Magick;
using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// Base of any stat-bearing entity — a player or an NPC. Holds the data that's identical for both
    /// (stats, gold, level) and links to the world <see cref="Body"/>. Player- and NPC-specific state and
    /// logic live in <see cref="PlayerCharacter"/> / NpcCharacter. See documentation_unity/saves.md.
    /// </summary>
    public abstract class Critter
    {
        private const int MaxAptitudePoints = 210; // stat.c: STAT_MAGICK_POINTS / STAT_TECH_POINTS maximum

        /// <summary>The world presence (tile, sprite, inventory holder) this critter's data is attached to.</summary>
        public WorldObject Body { get; }

        public CritterStats Stats { get; }
        public CritterSkills Skills { get; }
        public CritterStatus Status { get; } = new CritterStatus();
        /// <summary>Active stat/resistance/AC/HP modifiers from items, spells, race, etc. (engine effect.c).</summary>
        public CritterEffects Effects { get; }
        /// <summary>The spells this critter knows and can cast (fatigue-cost; see <see cref="Casting"/>).</summary>
        public SpellBook Spells { get; } = new SpellBook();

        /// <summary>The critter's race (engine <c>STAT_RACE</c>). Drives the dialog <c>ra</c> gate and the
        /// art body type. Can't be recovered from the art-id (many races share one body), so it lives here.</summary>
        public Race Race
        {
            get => _race;
            set
            {
                _race = value;
                Stats.RaceIndex = (int)value; // the race's maximum of each stat (RaceCaps)
            }
        }

        private Race _race = Race.Human;

        /// <summary>Base aptitude adjustment, separate from purchases and active effects. Race and
        /// background modifiers belong to <see cref="Effects"/> so replacing them also removes their aptitude.</summary>
        public int MagickAptitudeBase { get; set; }

        /// <summary>Explicit native STAT_MAGICK_POINTS/TECH_POINTS base values. Null preserves the
        /// earned-count model in legacy PC saves; an explicit zero must remain zero after loading.</summary>
        public int? MagickPointsBaseOverride { get; private set; }
        public int? TechPointsBaseOverride { get; private set; }
        public int BaseMagickPoints => MagickPointsBaseOverride ?? Spells.Known.Count;
        public int BaseTechPoints => TechPointsBaseOverride ?? TechPointsSpent;
        public int MagickPoints => ClampAptitudePoints(Effects.Adjust("magicpts", BaseMagickPoints + Stats.ContextAdjustment(22), Effects.MagickPointsDelta));
        public int TechPoints => ClampAptitudePoints(Effects.Adjust("techpts", BaseTechPoints, Effects.TechPointsDelta));

        /// <summary>stat_base_set calls item_rewield for either point stat, even when clamping leaves
        /// its value unchanged. Derived aptitude is not itself a writable base stat.</summary>
        public void SetAptitudePoints(int stat, int value)
        {
            if (stat == 22) MagickPointsBaseOverride = ClampAptitudePoints(value);
            else if (stat == 23) TechPointsBaseOverride = ClampAptitudePoints(value);
            else return;
            Advancement.AptitudePointsChanged?.Invoke(this);
        }

        /// <summary>Reconstruction never replays WIELD scripts; absent values keep authored/legacy state.</summary>
        public void RestoreAptitudePoints(int? magick, int? tech)
        {
            if (magick.HasValue) MagickPointsBaseOverride = ClampAptitudePoints(magick.Value);
            if (tech.HasValue) TechPointsBaseOverride = ClampAptitudePoints(tech.Value);
        }

        private static int ClampAptitudePoints(int value) => System.Math.Max(0, System.Math.Min(MaxAptitudePoints, value));

        /// <summary>STAT_MAGICK_TECH_APTITUDE (stat.c:604): convert effective magick/tech points first,
        /// then apply direct aptitude effects and clamp to −100..100 (stat_level_get). Point effects
        /// stack before conversion and each effective point stat is clamped to 0..210.</summary>
        public int MagickAptitude
        {
            get
            {
                int aptitude = Effects.Adjust("aptitude", MagickAptitudeBase + (50 * MagickPoints - 55 * TechPoints) / 10
                    + Stats.ContextAdjustment(16),
                    Effects.AptitudeDelta);
                return System.Math.Max(-100, System.Math.Min(100, aptitude));
            }
        }

        /// <summary>Degrees held per <see cref="TechDiscipline"/> (0 = Layman .. 7 = Doctorate) — the engine's
        /// <c>OBJ_F_CRITTER_SPELL_TECH_IDX</c> slots 17+tech (tech.c <c>tech_degree_get</c>).</summary>
        public readonly int[] TechDegrees = new int[8];

        /// <summary>Legacy-save reconstruction of native tech points: degree costs plus base tech
        /// skill ranks. Training and effect adjustments never contribute (tech.c / skill.c).</summary>
        public int TechPointsSpent
        {
            get
            {
                int total = 0;
                foreach (int d in TechDegrees) total += d;
                foreach (int rank in Skills.TechRanks) total += rank;
                return total;
            }
        }

        private int _gold;
        public int Gold
        {
            get => Body && Body.GoldPurse ? Body.GoldPurse.GoldQuantity : _gold;
            set
            {
                _gold = value;
                if (Body && Body.GoldPurse) Body.GoldPurse.GoldQuantity = value;
            }
        }
        public int Level = 1;
        public int Xp;
        /// <summary>Character points earned from level-ups, not yet spent (engine <c>STAT_UNSPENT_POINTS</c>).</summary>
        public int UnspentPoints;

        protected Critter(WorldObject body, CritterStats stats, CritterSkills skills = null)
        {
            Body = body;
            Stats = stats;
            stats.Body = body;
            stats.Owner = this;
            Skills = skills ?? new CritterSkills();
            Effects = new CritterEffects(this);
            if (body && body.Type == Arcanum.Formats.Objects.ObjectType.Npc)
            {
                // Native NPC points are authored stats, independent of the spell/tech array.
                Race = (Race)stats.RaceIndex;
                int[] authored = body.StatBase;
                RestoreAptitudePoints(authored != null && authored.Length > 22 ? authored[22] : 0,
                    authored != null && authored.Length > 23 ? authored[23] : 0);
            }
        }

        /// <summary>Recompute the derived pools (MaxHp/MaxFatigue) from the current effective stats + level,
        /// then — for a LIVING critter — clamp accumulated damage so the recompute can't passively kill it
        /// (e.g. unequipping a +CON item drops MaxHp below current HpDamage). Call after any change to base
        /// stats, level, or item/effect adjustments (<see cref="CritterStats.SetAdjustment"/>). The dead are
        /// left as-is so a corpse isn't revived; combat death stays event-driven (it sets HpDamage = MaxHp).</summary>
        public void RecomputeDerived()
        {
            Stats.RecalculateDerived();
            if (Body == null || !Body.IsDead) Stats.ClampToAlive();
        }
    }
}
