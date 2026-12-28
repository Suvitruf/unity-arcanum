using System.Collections.Generic;
using Newtonsoft.Json;

namespace Arcanum.Runtime.Saves
{
    /// <summary>A native magictech invocation graph, with stable object and invocation identities.
    /// Target effect bundles are stored here once; actor overlays only carry independent effects.</summary>
    public sealed class ActiveSpellRecord
    {
        [JsonProperty] public long Id;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool BeginCostPending;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? CastElapsed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? Slot, HudSlot;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public float ProjectileElapsed;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public int ProjectileTicks;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? ProjectileFromX, ProjectileFromY, ProjectileToX, ProjectileToY; // global tiles
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool EndOnBind;
        [JsonProperty] public int Spell;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string ParentObjectOid, AttackerOid;
        [JsonProperty] public string CasterOid, TargetOid, SourceItemOid, SourceObjectOid;
        [JsonProperty] public float Timer, DurationInterval;
        [JsonProperty] public int RemainingTriggers, Stage;
        [JsonProperty] public int? TargetX, TargetY; // global target tile, when casting at a location
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public float InterruptDelay;
        [JsonProperty] public bool AwaitingCallback, Unresistable, Reflected;
        [JsonProperty] public bool AnonymousSource, Ending, HadSuccessfulTarget, PendingBegin, Free;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? SourceAptitude, ParentAptitude;
        [JsonProperty] public int LastResourceCost, UpkeepResistance;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public uint ItemTrigger;
        [JsonProperty] public List<string> ReflectionChargedOids = new List<string>();
        [JsonProperty] public List<string> TargetOids = new List<string>();
        [JsonProperty] public List<string> SavedTargetOids = new List<string>();
        [JsonProperty] public List<string> ObjectOids = new List<string>();
        [JsonProperty] public List<SpellEffectRecord> Effects = new List<SpellEffectRecord>();
        [JsonProperty] public List<SpellFlagRecord> Flags = new List<SpellFlagRecord>();
        [JsonProperty] public List<SpellTraitRecord> Traits = new List<SpellTraitRecord>();
        [JsonProperty] public List<SpellResistanceRecord> Resistance = new List<SpellResistanceRecord>();
        [JsonProperty] public List<SpellObjectRecord> SpawnedObjects = new List<SpellObjectRecord>();
        [JsonProperty] public List<SpellVisualRecord> Visuals = new List<SpellVisualRecord>();

        public ActiveSpellRecord Clone()
        {
            var copy = (ActiveSpellRecord)MemberwiseClone();
            copy.TargetOids = new List<string>(TargetOids);
            copy.SavedTargetOids = new List<string>(SavedTargetOids);
            copy.ObjectOids = new List<string>(ObjectOids);
            copy.ReflectionChargedOids = new List<string>(ReflectionChargedOids);
            copy.Effects = new List<SpellEffectRecord>();
            foreach (SpellEffectRecord effect in Effects) copy.Effects.Add(effect.Clone());
            copy.Flags = new List<SpellFlagRecord>();
            foreach (SpellFlagRecord flag in Flags) copy.Flags.Add(flag.Clone());
            copy.Traits = new List<SpellTraitRecord>();
            foreach (SpellTraitRecord trait in Traits) copy.Traits.Add(trait.Clone());
            copy.Resistance = new List<SpellResistanceRecord>();
            foreach (SpellResistanceRecord resistance in Resistance) copy.Resistance.Add(resistance.Clone());
            copy.SpawnedObjects = new List<SpellObjectRecord>();
            foreach (SpellObjectRecord obj in SpawnedObjects) copy.SpawnedObjects.Add(obj.Clone());
            copy.Visuals = new List<SpellVisualRecord>();
            foreach (SpellVisualRecord visual in Visuals) copy.Visuals.Add(visual.Clone());
            return copy;
        }
    }

    public sealed class SpellEffectRecord
    {
        [JsonProperty] public string TargetOid;
        [JsonProperty] public ActiveEffectRecord Effect;
        public SpellEffectRecord Clone() => new SpellEffectRecord { TargetOid = TargetOid, Effect = Effect?.Clone() };
    }

    public sealed class SpellFlagRecord
    {
        [JsonProperty] public string TargetOid, Field;
        [JsonProperty] public uint Mask;
        public SpellFlagRecord Clone() => (SpellFlagRecord)MemberwiseClone();
    }

    /// <summary>The previous value of a temporary world mutation, so END can restore it after reload.</summary>
    public sealed class SpellTraitRecord
    {
        [JsonProperty] public string TargetOid, Field;
        [JsonProperty] public int OriginalValue;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? AppliedValue;
        public SpellTraitRecord Clone() => (SpellTraitRecord)MemberwiseClone();
    }

    public sealed class SpellResistanceRecord
    {
        [JsonProperty] public string TargetOid;
        [JsonProperty] public bool Resisted;
        [JsonProperty] public int DamageReductionPercent;
        public SpellResistanceRecord Clone() => (SpellResistanceRecord)MemberwiseClone();
    }

    public sealed class SpellVisualRecord
    {
        [JsonProperty] public string TargetOid, SourceOid, Map, Play;
        [JsonProperty] public int Spell, Slot;
        [JsonProperty] public int? GlobalX, GlobalY;
        [JsonProperty] public bool Loop;
        [JsonProperty] public float Elapsed;
        [JsonProperty] public long LastDamageTurn = -1;
        public SpellVisualRecord Clone() => (SpellVisualRecord)MemberwiseClone();
    }

    public sealed class CritterStatusRecord
    {
        [JsonProperty] public float StunTime, ProneTime, StunCycleSeconds, StunCycleRemaining;
        [JsonProperty] public int StunCycles;
        [JsonProperty] public bool Blind, CrippledArm, CrippledLeg;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool HeldDown;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? EncumbranceRemaining, EncumbranceWaited;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? FatigueRecoveryRemaining;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public long? RestingSinceMs;
        public CritterStatusRecord Clone() => (CritterStatusRecord)MemberwiseClone();
        public bool SameAs(CritterStatusRecord other) => other != null && StunTime == other.StunTime && ProneTime == other.ProneTime
            && StunCycles == other.StunCycles && StunCycleSeconds == other.StunCycleSeconds && StunCycleRemaining == other.StunCycleRemaining
            && EncumbranceRemaining == other.EncumbranceRemaining && EncumbranceWaited == other.EncumbranceWaited
            && FatigueRecoveryRemaining == other.FatigueRecoveryRemaining && RestingSinceMs == other.RestingSinceMs
            && HeldDown == other.HeldDown && Blind == other.Blind && CrippledArm == other.CrippledArm && CrippledLeg == other.CrippledLeg;
    }

    /// <summary>A spell-created object's authored prototype plus mutable instance state. Positions are
    /// global tiles; the world reconstructs these before resolving invocation object references.</summary>
    public sealed class SpellObjectRecord
    {
        [JsonProperty] public string Oid, Map, ParentOid, DisplayName;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string LeaderOid;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public NpcCombatMemory CombatMemory;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> FollowerOids;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? Faction, BaseAlignment;
        [JsonProperty] public int Proto, Type, GlobalX, GlobalY, InvLocation;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? OriginalShapeArt;
        [JsonProperty] public uint ArtId, ObjectFlags, SpellFlags;
        [JsonProperty] public long LastFireTurn = -1;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public float FireFrame;
        [JsonProperty] public uint CritterFlags2, PortalFlags, ContainerFlags, SceneryFlags;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? TrapFlags;

        // A trap the player set on the ground carries the device's script slot: its counters are the
        // trap's damage and the spell it casts (trap.c:366).
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? UseScript;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public uint? UseScriptCounters, UseScriptFlags;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public long RespawnAtMs;
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public long DecayAtMs; // a body or a pool of blood (documentation_unity/timed-systems.md)
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string ClonedFromOid; // a generator's copy: rebuilt from the generator
        [JsonProperty] public int CritterFlags, NpcFlags, ItemFlags, ItemComplexity;
        [JsonProperty] public int HpDamage, FatigueDamage, ExperienceWorth, ExperiencePool;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? MagickPointsBase, TechPointsBase;
        [JsonProperty] public int PoisonLevel;
        [JsonProperty] public float PoisonDamageSeconds = -1f, PoisonRecoverySeconds = -1f;
        [JsonProperty] public int Reaction, Gold, SpellMana, ManaStore, ManaRechargeDebt;
        [JsonProperty] public float ManaRechargeElapsed;
        [JsonProperty] public bool Dead, Follower, Off, IsSummoned;
        [JsonProperty] public List<ItemRecord> Items = new List<ItemRecord>();
        [JsonProperty] public List<ActiveEffectRecord> ActiveEffects;
        [JsonProperty] public CritterStatusRecord Status;

        public SpellObjectRecord Clone()
        {
            var copy = (SpellObjectRecord)MemberwiseClone();
            copy.CombatMemory = CombatMemory?.Clone();
            if (FollowerOids != null) copy.FollowerOids = new List<string>(FollowerOids);
            copy.Items = new List<ItemRecord>();
            ItemRecord.CopyItems(Items, copy.Items);
            copy.ActiveEffects = ActiveEffectRecord.CloneList(ActiveEffects);
            copy.Status = Status?.Clone();
            return copy;
        }
    }
}
