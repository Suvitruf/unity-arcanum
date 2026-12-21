namespace Arcanum.Magick
{
    /// <summary>Execution phases of the native MagicTech component program.</summary>
    public enum SpellStage { Begin, Maintain, End, Callback, EndCallback }

    /// <summary>Native MTC_* order; components execute in source order within each phase.</summary>
    public enum SpellComponentType
    {
        Noop, AGoal, AGoalTerminate, AiRedirect, Cast, ChargeNBranch, Damage, Destroy,
        Dispel, Effect, EnvFlag, EyeCandy, Heal, Identify, Interrupt, Movement, ObjFlag,
        Recharge, Summon, Terminate, TestNBranch, Trait, TraitIdx, Trait64, Use
    }

    public sealed class SpellTargetParameters
    {
        public ulong Flags;
        public uint RequiredSpellFlags, ExcludedSpellFlags;
        public int Radius;
        public int Count = -1;
    }

    /// <summary>A parsed component, including its own target selectors and native damage flags.
    /// The compact fields on Spell are summaries; this ordered program preserves per-phase behavior.</summary>
    public sealed class SpellComponent
    {
        public SpellStage Stage;
        public SpellComponentType Type;
        public int Sequence;
        public SpellTargetParameters Targets = new SpellTargetParameters();
        public SpellTargetParameters ApplyTargets = new SpellTargetParameters();
        public uint ItemTriggers;
        public int Min, Max, DamageType;
        public uint DamageFlags;
        public bool Scaled;
        public int EffectNum = -1;
        public bool Remove;
        public int Count = 1;
        public int Cause = 6;
        public int EffectScale;
        public int SpellId = -1;
        public int Goal, SubGoal;
        public string FlagField;
        public uint FlagMask;
        public bool FlagOn;
        public int Proto = -1;
        public int SummonList = -1;
        public bool ClearFaction;
        public int Palette;
        public string Movement;
        public int TileRadius;
        public int Cost;
        public int Branch = -1;
        public int MinIntelligence = -1;
        public string TraitField, TraitIndex, ValueSource, Comparison;
        public int Value;
        public int EyeCandy;
        public string Play;
    }
}
