using System;
using System.Collections.Generic;
using Arcanum.Magick;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Character
{
    public sealed class SpellEffectBinding
    {
        public Critter Target;
        public Effect Effect;
    }

    public sealed class SpellFlagBinding
    {
        public WorldObject Target;
        public string Field;
        public uint Mask;
    }

    public sealed class SpellTraitBinding
    {
        public WorldObject Target;
        public string Field;
        public int OriginalValue;
    }

    /// <summary>One native magictech invocation. The historical name also covers duration spells.</summary>
    public sealed class MaintainedSpell
    {
        public long Id;
        public int Slot, HudSlot = -1;
        public float ProjectileElapsed;
        public int ProjectileTicks;
        public Vector2Int? ProjectileFrom, ProjectileTo;
        internal bool ForcedEnd;
        public Critter Caster;
        public Critter Target;
        public WorldObject TargetObject;
        public WorldObject CurrentTargetObject;
        public Vector2Int? TargetTile, CurrentTile;
        public readonly List<WorldObject> SavedTargets = new List<WorldObject>();
        public Spell Spell;
        public WorldObject SourceItem;
        public WorldObject SourceObject;
        public WorldObject ParentObject, Attacker;
        // Older saved throws recorded the thrower as the caster and the ground item as the source.
        private bool LegacyThrow => !ParentObject && ItemTrigger == 0x00800000u;
        public WorldObject Parent => ParentObject ? ParentObject : LegacyThrow ? SourceObject : Caster?.Body;
        public WorldObject ResponsibleActor => Attacker ? Attacker : LegacyThrow ? Caster?.Body : null;
        public readonly List<Critter> Targets = new List<Critter>();
        public readonly List<WorldObject> Objects = new List<WorldObject>();
        public readonly List<WorldObject> SummonedObjects = new List<WorldObject>();
        public readonly List<WorldObject> CurrentSummons = new List<WorldObject>();
        public readonly List<WorldObject> CurrentTargetObjects = new List<WorldObject>();
        public readonly List<SpellEffectBinding> EffectBindings = new List<SpellEffectBinding>();
        public readonly List<SpellFlagBinding> OwnedFlags = new List<SpellFlagBinding>();
        public readonly List<SpellTraitBinding> Traits = new List<SpellTraitBinding>();
        public readonly Dictionary<WorldObject, SpellResistOutcome> ObjectResistance = new Dictionary<WorldObject, SpellResistOutcome>();
        internal int CurrentReduction;
        public readonly Dictionary<Critter, SpellResistOutcome> Resistance = new Dictionary<Critter, SpellResistOutcome>();
        // Kept for older callers/saves; new applications use EffectBindings to retain target ownership.
        public readonly List<Effect> AppliedEffects = new List<Effect>();
        public Action OnEnded;
        public float Timer;
        public float DurationInterval;
        public int RemainingTriggers;
        public SpellStage Stage;
        public bool AwaitingCallback;
        internal bool WorldAction;
        internal bool BeginCostPending;
        public bool PendingBegin;
        public float InterruptDelay;
        public bool Ended;
        public bool Ending;
        public bool Unresistable;
        public bool Reflected;
        public bool Restoring;
        public bool AnonymousSource;
        public bool Free;
        public bool HadSuccessfulTarget;
        public uint ItemTrigger;
        public int SourceAptitude, ParentAptitude;
        public int LastResourceCost;
        public int UpkeepResistance;
        internal readonly HashSet<WorldObject> ReflectionChargedTargets = new HashSet<WorldObject>();
        internal readonly HashSet<WorldObject> NotifiedTargets = new HashSet<WorldObject>();
        public bool Persistent => Spell != null && (Spell.IsMaintained || Spell.HasDuration);

        public bool Includes(WorldObject obj) => obj && (TargetObject == obj ||
            (Target != null && Target.Body == obj) || Objects.Contains(obj) || SummonedObjects.Contains(obj));
    }

    /// <summary>Active invocations, their target membership, staged timers and instance-owned mutations.</summary>
    public sealed class SpellMaintenance
    {
        internal const float InterruptSeconds = 0.001f / TimeOfDay.GameSecondsPerRealSecond;
        private readonly List<MaintainedSpell> _active = new List<MaintainedSpell>();
        private long _nextId = 1;
        private readonly long[] _slots = new long[512];
        private readonly long[] _hudReservations = new long[SpellRules.MaxMaintainSlots];
        public int SelectedCollege;
        internal Action<float> PendingTime;
        internal bool Full => Array.IndexOf(_slots, 0L) < 0;

        // Reserve streamed records before the first binding. Their runtime slot is independent
        // of the persistent identity used by effects, which must never be recycled.
        internal int ReserveSlot(long id, int? saved, int? hud = null)
        {
            if (id <= 0) return -1;
            ReserveIdsThrough(id);
            int slot = saved ?? -1;
            if (slot < 0 || slot >= _slots.Length || (_slots[slot] != 0 && _slots[slot] != id))
                slot = Array.IndexOf(_slots, 0L);
            if (slot < 0) return -1;
            _slots[slot] = id;
            if (hud is >= 0 and < SpellRules.MaxMaintainSlots) _hudReservations[hud.Value] = id;
            return slot;
        }

        public bool CanDisplay(int slot, MaintainedSpell run) => _hudReservations[slot] == 0 || _hudReservations[slot] == run.Id;

        private void ReleaseReservation(long id)
        {
            int hud = Array.IndexOf(_hudReservations, id);
            if (hud >= 0) _hudReservations[hud] = 0;
        }

        // Retail 0x5E75AC belongs to the spell interpreter. A hit reads the last stage's
        // target type, even if a different invocation has run since the victim was entangled.
        internal bool LastTargetIsCritter { get; set; }

        internal void ObserveTarget(WorldObject target)
        {
            if (target) LastTargetIsCritter = target.Type == Formats.Objects.ObjectType.Pc || target.Type == Formats.Objects.ObjectType.Npc;
        }

        public IReadOnlyList<MaintainedSpell> Active => _active;

        /// <summary>Reserve identities of saved graphs whose streamed objects have not materialized yet.</summary>
        public void ReserveIdsThrough(long id) => _nextId = Math.Max(_nextId, id + 1);

        public int CountFor(Critter caster)
        {
            int count = 0;
            foreach (MaintainedSpell run in _active)
                if (run.Caster == caster && run.Spell.IsMaintained && !run.Spell.IsTech && !run.PendingBegin) count++;
            return count;
        }

        public bool HasFreeSlot(Critter caster) => caster != null &&
            CountFor(caster) < SpellRules.MaintainCapacity(caster.Stats.Effective(Stat.Intelligence));

        public MaintainedSpell FindFor(Critter caster, Spell spell)
        {
            foreach (MaintainedSpell run in _active)
                if (run.Caster == caster && run.Spell.Id == spell.Id) return run;
            return null;
        }

        /// <summary>No_Stack compares the primary target and spell id, regardless of caster (0x453410).</summary>
        public bool HasOnTarget(Critter target, Spell spell)
        {
            foreach (MaintainedSpell run in _active)
                if (run.Target == target && run.Spell.Id == spell.Id) return true;
            return false;
        }

        public bool HasOnTarget(WorldObject target, Spell spell)
        {
            if (!target) return false;
            foreach (MaintainedSpell run in _active)
                if (run.TargetObject == target && run.Spell.Id == spell.Id) return true;
            return false;
        }

        public MaintainedSpell Add(Critter caster, Critter target, Spell spell, WorldObject sourceItem = null,
            long id = 0, int? savedSlot = null)
        {
            if (spell == null) return null;
            if (id <= 0) id = _nextId++;
            int slot = ReserveSlot(id, savedSlot);
            if (slot < 0) return null;
            ReleaseReservation(id);
            var run = new MaintainedSpell
            {
                Id = id,
                Slot = slot,
                Caster = caster,
                Target = target,
                TargetObject = target?.Body,
                Spell = spell,
                SourceItem = sourceItem,
                SourceObject = sourceItem ? sourceItem : caster?.Body,
                RemainingTriggers = spell.DurationTriggerCount,
                ParentAptitude = caster?.MagickAptitude ?? 0,
                SourceAptitude = sourceItem ? 0 : caster?.MagickAptitude ?? 0,
                LastResourceCost = SpellRules.ChargeCost(spell, !sourceItem && caster?.Race == Race.Dwarf,
                    !sourceItem && Casting.Mastered(caster, spell)),
                DurationInterval = Casting.EffectDuration(spell, caster ?? target) / Math.Max(1, spell.DurationTriggerCount + 1),
            };
            _nextId = Math.Max(_nextId, run.Id + 1);
            run.Timer = spell.IsMaintained ? UpkeepInterval(run) : run.DurationInterval;
            int index = _active.Count;
            while (index > 0 && _active[index - 1].Slot > slot) index--;
            _active.Insert(index, run);
            IncludeTarget(run, target);
            return run;
        }

        // sub_454790 always checks the parent's current mastery, even after consuming a scroll.
        private static float UpkeepInterval(MaintainedSpell run) => Math.Max(0.001f,
            SpellRules.MaintainIntervalSeconds(run.Spell, run.Caster != null && Casting.Mastered(run.Caster, run.Spell)));

        public void IncludeTarget(MaintainedSpell run, Critter target)
        {
            if (run == null || target == null) return;
            if (!run.Targets.Contains(target)) run.Targets.Add(target);
            IncludeObject(run, target.Body);
        }

        public void IncludeObject(MaintainedSpell run, WorldObject obj)
        {
            if (run != null && obj && !run.Objects.Contains(obj)) run.Objects.Add(obj);
        }

        public bool IsInfluencedBySpell(WorldObject obj, int spellId)
        {
            foreach (MaintainedSpell run in _active)
                if (run.Spell.Id == spellId && run.Includes(obj)) return true;
            return false;
        }

        /// <summary>Retail stops the first matching invocation, including summoned/secondary members.</summary>
        public bool StopSpell(WorldObject obj, int spellId)
        {
            foreach (MaintainedSpell run in _active)
                if (run.Spell.Id == spellId && run.Includes(obj)) { End(run); return true; }
            return false;
        }

        public void Dispel(WorldObject obj, MaintainedSpell except = null)
        {
            if (!obj) return;
            foreach (MaintainedSpell run in _active)
                if (run != except && !run.Spell.IsTech && (run.SourceObject == obj || run.TargetObject == obj ||
                    run.SummonedObjects.Contains(obj) || run.SavedTargets.Contains(obj))) InterruptLater(run);
        }

        // sub_459740 on death, resurrection and destruction. The executing program continues.
        internal void InterruptForObjectChange(WorldObject body, MaintainedSpell current)
        {
            foreach (MaintainedSpell run in _active)
            {
                if (run == current) continue;
                if (run.Parent == body || run.TargetObject == body ||
                    ((body.SpellFlags & 0x4000) != 0 && run.SummonedObjects.Contains(body))) InterruptLater(run);
                if (run.Parent != body && run.SourceObject == body)
                {
                    run.SourceObject = null;
                    run.SourceItem = null;
                    run.AnonymousSource = true;
                }
            }
        }

        internal static void InterruptLater(MaintainedSpell run)
        {
            // magictech_interrupt_delayed frees the HUD slot immediately, then schedules
            // the interruption one game millisecond later. Clicking the icon keeps its slot.
            if (!run.Ended && !run.Ending && run.InterruptDelay <= 0)
            {
                run.HudSlot = -1;
                run.InterruptDelay = InterruptSeconds;
            }
        }

        internal void CancelConflicts(MaintainedSpell incoming)
        {
            uint flags = incoming.Spell.CancelsSpellFlags;
            uint environment = incoming.Spell.CancelsEnvironmentSpellFlags;
            if ((environment & Casting.World.EnvironmentSpellFlags) == 0) environment = 0;
            if ((flags | environment) == 0) return;
            foreach (MaintainedSpell other in _active.ToArray())
                if (other != incoming && other.SourceObject == incoming.SourceObject &&
                    ((other.Spell.CancelsSpellFlags & flags) != 0 || (other.Spell.CancelsEnvironmentSpellFlags & environment) != 0)) End(other);
        }

        public void Tick(float dt) => Advance(dt, false);

        public void ClockJumped(int gameSeconds) => Advance(gameSeconds / TimeOfDay.GameSecondsPerRealSecond, true);

        internal void Advance(float dt, bool jumped, Action<float> recoverBefore = null)
        {
            if (dt <= 0) return;
            PendingTime?.Invoke(dt);
            if (_active.Count == 0) return;
            // Stage callbacks may remove arbitrary runs or create chained invocations.
            MaintainedSpell[] snapshot = _active.ToArray();
            if (recoverBefore != null && snapshot.Length > 1)
            {
                Array.Sort(snapshot, (a, b) => a.Timer != b.Timer ? a.Timer.CompareTo(b.Timer) : a.Slot.CompareTo(b.Slot));
            }
            foreach (MaintainedSpell run in snapshot)
            {
                try
                {
                    AdvanceRun(run, dt, jumped, recoverBefore);
                }
                catch (Exception e)
                {
                    GoOnAfter(run, e);
                }
            }
        }

        private readonly FaultLog _faults = new FaultLog();

        // The other spells still have their turn. This one goes on with its next period, or is over if it was ending.
        private void GoOnAfter(MaintainedSpell run, Exception error)
        {
            _faults.Report($"The spell {run.Spell?.Name} (number {run.Id}) failed", error, run.Caster?.Body);
            if (run.Ending) GuardedRoutine.Try(() => Retire(run));
            else if (run.Timer <= 0) run.Timer = UpkeepInterval(run);
        }

        private void AdvanceRun(MaintainedSpell run, float dt, bool jumped, Action<float> recoverBefore)
        {
            if (run.Ended || run.Ending) return;
            if (run.InterruptDelay > 0)
            {
                run.InterruptDelay -= dt;
                if (run.InterruptDelay <= 0) { End(run); return; }
            }
            if (run.PendingBegin || !run.Persistent) return;
            if (run.SourceObject && run.SourceObject.IsDead && !run.Spell.IsTech &&
                (run.Spell.ItemTriggers == 0 || run.Spell.IsMaintained))
            { End(run); return; }
            run.Timer -= dt;
            while (run.Timer <= 0 && !run.Ended && !run.Ending)
            {
                recoverBefore?.Invoke(-run.Timer * TimeOfDay.GameSecondsPerRealSecond);
                if (jumped) run.Timer = 0;
                if (run.Spell.IsMaintained)
                {
                    if (run.Caster == null || run.AnonymousSource)
                    {
                        Casting.ExecuteStage(run, SpellStage.Maintain);
                        // An item can be detached after BEGIN. Native initializes its source-less
                        // trigger budget at the first subsequent scheduling point in that case.
                        if (run.RemainingTriggers == 0)
                            run.RemainingTriggers = run.Spell.DurationTriggerCount > 0 ? run.Spell.DurationTriggerCount : 8;
                        else if (--run.RemainingTriggers <= 0) { Expire(run); break; }
                        run.Timer += UpkeepInterval(run);
                        continue;
                    }
                    if (!PayUpkeep(run))
                    {
                        Expire(run);
                        break;
                    }
                    if (run.Ended || run.Ending) break;
                    run.Timer += UpkeepInterval(run);
                    Casting.ExecuteStage(run, SpellStage.Maintain);
                    if (!run.Ended && !run.Spell.IsTech && CountFor(run.Caster) >
                        SpellRules.MaintainCapacity(run.Caster.Stats.Effective(Stat.Intelligence)))
                    {
                        Casting.World.MaintainTerminated(run.Caster);
                        End(run);
                    }
                }
                else if (run.RemainingTriggers > 0)
                {
                    run.RemainingTriggers--;
                    run.Timer += Math.Max(0.001f, run.DurationInterval);
                    Casting.ExecuteStage(run, SpellStage.Maintain);
                }
                else { Expire(run); break; }
            }
        }

        // 0x453213 jumps to the resistance charge even on concentration loss. A failed
        // ordinary debit also reaches it. Only a failed payment replaces the warning with 601.
        private static bool PayUpkeep(MaintainedSpell run)
        {
            bool lost = !run.SourceItem && !Casting.Concentrates(run.Caster, run.Spell);
            bool dwarf = !run.SourceItem && run.Caster.Race == Race.Dwarf;
            bool paid = true;
            if (!lost)
            {
                run.LastResourceCost = SpellRules.MaintainCost(run.Spell, dwarf);
                paid = run.Free || SpellResources.Pay(run.Caster, run.Spell, run.LastResourceCost, run.SourceItem);
            }
            if (run.Ended || run.Ending) return false;
            if (run.UpkeepResistance != 0)
            {
                int fee = run.Spell.MaintainCost;
                run.LastResourceCost = (fee + Math.Max(1, run.UpkeepResistance * fee / 100)) * (dwarf ? 2 : 1);
                paid &= SpellResources.Pay(run.Caster, run.Spell, run.LastResourceCost, run.SourceItem);
            }
            if (!paid) Casting.World.MaintainTerminated(run.Caster);
            else if (lost) Casting.World.ConcentrationLost(run.Caster);
            return paid && !lost;
        }

        // 0x45728B skips the interrupt callback path and suppresses new animation goals.
        internal void EndForMapChange(MaintainedSpell run)
        {
            if (run == null || run.Ended) return;
            run.ForcedEnd = true;
            run.PendingBegin = run.AwaitingCallback = false;
            run.Ending = true;
            Casting.ExecuteStage(run, SpellStage.End);
            if (run.AwaitingCallback) Casting.Callback(run, true);
            if (!run.Ended) Retire(run);
        }

        public void End(MaintainedSpell run)
        {
            if (run == null || run.Ended || run.Ending) return;
            if (run.PendingBegin) { run.PendingBegin = false; Retire(run); return; }
            run.Ending = true;
            run.AwaitingCallback = false;
            // magictech_interrupt selects Callback, or EndCallback before the run reaches Maintain.
            if (Casting.HasStage(run.Spell, SpellStage.EndCallback) && run.Stage != SpellStage.Maintain)
            {
                Casting.ExecuteStage(run, SpellStage.EndCallback);
                if (!run.AwaitingCallback) Retire(run);
                return;
            }
            else if (!Casting.HasStage(run.Spell, SpellStage.EndCallback) && Casting.HasStage(run.Spell, SpellStage.Callback))
                Casting.ExecuteStage(run, SpellStage.Callback);
            Casting.ExecuteStage(run, SpellStage.End);
            if (!run.AwaitingCallback) Retire(run);
        }

        /// <summary>The duration scheduler enters END directly; an END animation may request END_CALLBACK.</summary>
        internal void Expire(MaintainedSpell run)
        {
            if (run.Ended || run.Ending) return;
            run.Ending = true;
            run.AwaitingCallback = false;
            Casting.ExecuteStage(run, SpellStage.End);
            if (!run.AwaitingCallback) Retire(run);
        }

        /// <summary>Release a completed run without executing its authored end program twice.</summary>
        internal void Retire(MaintainedSpell run)
        {
            if (run == null || run.Ended) return;
            run.Ending = true;
            Casting.PayPendingBeginCost(run);
            // Instant effects without an authored removal are permanent, as in effect_add. Timed runs
            // own their mutations until retirement, including every secondary target of an area spell.
            if (run.Persistent)
            {
                foreach (SpellEffectBinding binding in run.EffectBindings)
                    binding.Target?.Effects.Remove(binding.Effect);
                if (run.Target != null)
                    foreach (Effect effect in run.AppliedEffects) run.Target.Effects.Remove(effect);
            }
            else
                foreach (SpellEffectBinding binding in run.EffectBindings)
                    binding.Effect.SpellInstanceId = 0; // surviving instant effects belong to actor saves
            if (run.Persistent)
                foreach (SpellFlagBinding binding in run.OwnedFlags.ToArray())
                    Casting.SetObjectFlag(run, binding.Target, binding.Field, binding.Mask, false);
            if (run.Persistent)
                foreach (SpellTraitBinding binding in run.Traits)
                    Casting.World.RestoreTrait(binding);
            run.Ended = true;
            if (_active.Remove(run)) _slots[run.Slot] = 0;
            run.OnEnded?.Invoke();
            if (run.SummonedObjects.Count > 0) Casting.World.SummonsRetired(run);
        }

        /// <summary>Takes back a run that broke off while it was being restored, with the effects and flags it had brought
        /// along by then. Its slot stays with the record.</summary>
        internal void Withdraw(long id)
        {
            MaintainedSpell run = _active.Find(other => other.Id == id);
            if (run == null) return;
            _active.Remove(run);
            run.Ended = true;
            foreach (SpellEffectBinding binding in run.EffectBindings) binding.Target?.Effects.Remove(binding.Effect);
            foreach (SpellFlagBinding binding in run.OwnedFlags.ToArray())
                Casting.SetObjectFlag(run, binding.Target, binding.Field, binding.Mask, false);
        }

        /// <summary>Death/unconsciousness interrupts source magic; technological invocations survive.</summary>
        public void EndAll(Critter caster)
        {
            if (caster == null) return;
            foreach (MaintainedSpell run in _active) InterruptSourceMagic(run, caster);
        }

        internal static void InterruptSourceMagic(MaintainedSpell run, Critter caster)
        {
            bool matches = caster.Body ? run.SourceObject == caster.Body
                : run.Caster == caster && !run.SourceObject && !run.SourceItem && !run.AnonymousSource;
            if (matches && !run.Spell.IsTech && (run.Spell.ItemTriggers == 0 || run.Spell.IsMaintained))
            {
                InterruptLater(run);
            }
        }

        internal uint OtherOwnedFlags(MaintainedSpell except, WorldObject target, string field)
        {
            uint flags = 0;
            foreach (MaintainedSpell run in _active)
                if (run != except && !run.Ended)
                    foreach (SpellFlagBinding binding in run.OwnedFlags)
                        if (binding.Target == target && binding.Field == field) flags |= binding.Mask;
            return flags;
        }

        internal MaintainedSpell OwnerOfFlag(WorldObject target, uint mask)
        {
            foreach (MaintainedSpell run in _active)
                foreach (SpellFlagBinding binding in run.OwnedFlags)
                    if (binding.Target == target && binding.Field == "obj_f_spell_flags" && (binding.Mask & mask) != 0)
                        return run;
            return null;
        }
    }
}
