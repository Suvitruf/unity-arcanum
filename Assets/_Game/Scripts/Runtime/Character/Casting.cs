using System;
using System.Collections.Generic;
using Arcanum.Magick;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Character
{
    public enum CastResult { Ok, Resisted, NotKnown, NotEnoughFatigue, TooManyMaintained, NoTarget, AlreadyActive, Disallowed, LostConcentration, NoSight, NoActionPoints }

    [Flags]
    public enum CastOptions { None = 0, BypassKnowledge = 1, Free = 2, Unresistable = 4, AnonymousSource = 8, WorldAction = 16 }

    public readonly struct SpellTargetRow
    {
        public readonly WorldObject Object;
        public readonly Vector2Int? Tile;

        public SpellTargetRow(WorldObject obj, Vector2Int? tile = null)
        {
            Object = obj;
            Tile = tile;
        }
    }

    public readonly struct SpellOrigin
    {
        public readonly WorldObject Parent, Source, Attacker;

        public SpellOrigin(WorldObject parent, WorldObject source, WorldObject attacker = null)
        {
            Parent = parent;
            Source = source;
            Attacker = attacker;
        }
    }

    public struct CastOutcome
    {
        public CastResult Result;
        public MaintainedSpell Maintained;
        public MaintainedSpell Instance => Maintained;
        public int DamageReduction;
        public bool Ok => Result == CastResult.Ok;
    }

    /// <summary>Runs the spell's ordered component program and records every affected target in one invocation.</summary>
    public static class Casting
    {
        public static Func<Spell, float, Effect> EffectResolver;
        public static Func<int, float, Effect> EffectNumberResolver;
        public static Func<int, Spell> SpellResolver;
        public static Func<WorldObject, Critter> ResolveCritter;
        public delegate CastResult WorldAdmission(Critter caster, Spell spell, ref SpellTargetRow selection, SpellOrigin origin);
        public static WorldAdmission CanCastWorld;
        public static Func<Critter, bool, bool> SpendAction;
        public static Func<Critter, Spell, bool> IsCollegeMastered;
        public static Action<Critter> ConcentrationLost, MaintainTerminated;
        public static Func<MaintainedSpell, SpellStage, IEnumerable<SpellTargetRow>> ResolveStageTargets;
        /// <summary>Returns true when an animation/projectile will invoke ResumeBegin on arrival.</summary>
        public static Func<MaintainedSpell, bool> BeginPresentation;
        public static Func<WorldObject, string, int> ReadObjectValue;
        public static Func<MaintainedSpell, SpellComponent, IEnumerable<WorldObject>> ResolveComponentTargets;
        public static Action<MaintainedSpell, SpellComponent, WorldObject> ExecuteWorldComponent;
        public static Func<WorldObject, string, uint> ReadObjectFlags;
        public static Action<WorldObject, string, uint> WriteObjectFlags;
        public static Func<MaintainedSpell, WorldObject, bool> Unlock;
        public static Action<MaintainedSpell, WorldObject, string, uint, bool> FlagChanged;
        public static Action<Critter, Critter> LethalDamage;
        public static Action<MaintainedSpell, WorldObject, int> CorrodeEquipment;
        public static Action<MaintainedSpell, WorldObject> DamageApplied;
        public static Action<MaintainedSpell, WorldObject> TargetAffected;
        public static Action<SpellTraitBinding> RestoreTrait;
        public static Action<MaintainedSpell> RetiredSummons;
        public static SpellMaintenance Maintenance;
        public static System.Random Rng = new System.Random();
        private static int _castDepth;

        public static CastOutcome Cast(Critter caster, Spell spell, Critter target, bool itemCast = false,
            WorldObject sourceItem = null, CastOptions options = CastOptions.None)
        {
            return CastCore(caster, spell, target, target?.Body, null, itemCast, sourceItem, options);
        }

        public static CastOutcome CastObject(Critter caster, Spell spell, WorldObject target, bool itemCast = false,
            WorldObject sourceItem = null, CastOptions options = CastOptions.None, uint itemTrigger = 0,
            SpellOrigin origin = default)
        {
            return CastCore(caster, spell, Resolve(target), target, null, itemCast, sourceItem, options, itemTrigger, origin);
        }

        public static CastOutcome CastAt(Critter caster, Spell spell, Vector2Int tile, bool itemCast = false,
            WorldObject sourceItem = null, CastOptions options = CastOptions.None, uint itemTrigger = 0,
            SpellOrigin origin = default)
        {
            return CastCore(caster, spell, null, null, tile, itemCast, sourceItem, options, itemTrigger, origin);
        }

        private static CastOutcome CastCore(Critter caster, Spell spell, Critter target, WorldObject targetObject,
            Vector2Int? tile, bool itemCast, WorldObject sourceItem, CastOptions options, uint itemTrigger = 0,
            SpellOrigin origin = default)
        {
            var outcome = new CastOutcome();
            if (Maintenance?.Full == true) { outcome.Result = CastResult.Disallowed; return outcome; }
            if (spell == null || _castDepth >= 512 || (caster == null && itemTrigger == 0 && (options & CastOptions.Free) == 0))
            { outcome.Result = CastResult.NoTarget; return outcome; }
            WorldObject parent = origin.Parent ? origin.Parent : caster?.Body;
            WorldObject source = origin.Source ? origin.Source : sourceItem ? sourceItem :
                (options & CastOptions.AnonymousSource) != 0 ? null : parent;
            bool castOnSelf = spell.Target == SpellTarget.Self && parent && itemTrigger == 0 && !tile.HasValue;
            Critter t = castOnSelf ? caster : target;
            WorldObject obj = castOnSelf ? parent : targetObject;
            if (t == null && !obj && !tile.HasValue) { outcome.Result = CastResult.NoTarget; return outcome; }
            if (CanCastWorld != null)
            {
                var selection = new SpellTargetRow(obj, tile);
                outcome.Result = CanCastWorld(caster, spell, ref selection, new SpellOrigin(parent, source, origin.Attacker));
                if (selection.Object != obj) t = Resolve(selection.Object);
                obj = selection.Object;
                tile = selection.Tile;
                if (outcome.Result != CastResult.Ok) return outcome;
            }
            if (Forbidden(parent, spell, obj)) { outcome.Result = CastResult.Disallowed; return outcome; }
            if ((options & CastOptions.WorldAction) != 0 && caster != null)
            {
                outcome.Result = CheckCost(caster, spell, itemCast, sourceItem, options);
                if (outcome.Result != CastResult.Ok) return outcome;
                if (SpendAction != null && !SpendAction(caster, itemTrigger != 0))
                { outcome.Result = CastResult.NoActionPoints; return outcome; }
            }
            bool duplicate = spell.NoStack != 0 && Maintenance != null &&
                (obj ? Maintenance.HasOnTarget(obj, spell) : t != null && Maintenance.HasOnTarget(t, spell));
            // An ordinary learned cast checks affordability on admission but pays at BEGIN.
            // Item sources can detach as soon as the action is admitted.
            bool deferCost = (options & (CastOptions.WorldAction | CastOptions.Free)) == CastOptions.WorldAction &&
                caster != null && itemTrigger == 0 && !sourceItem && !itemCast && !spell.IsTech &&
                spell.ChargeBeginCost && spell.FatigueCost > 0 && !duplicate && spell.Components.Count > 0;
            bool consciousBeforeCharge = caster != null && !CombatStats.IsUnconscious(caster);
            outcome.Result = deferCost || (itemTrigger != 0 && sourceItem && (!spell.ChargeBeginCost || spell.FatigueCost == 0))
                ? CastResult.Ok : PayCost(caster, spell, itemCast, sourceItem, options);
            if (outcome.Result != CastResult.Ok) return outcome;
            bool knockedOut = consciousBeforeCharge && CombatStats.IsUnconscious(caster);
            if (duplicate)
            { outcome.Result = CastResult.AlreadyActive; return outcome; }
            SpellResistOutcome resist = spell.Components.Count > 0 || (options & CastOptions.Unresistable) != 0
                ? default : RollResist(caster, spell, t, parent);
            if (resist.Resisted && spell.Components.Count == 0)
            { outcome.Result = CastResult.Resisted; return outcome; }
            outcome.DamageReduction = resist.DamageReductionPercent;
            _castDepth++;
            try
            {
                MaintainedSpell run = BeginPaidCast(caster, spell, t, sourceItem, options);
                if (run == null) { outcome.Result = CastResult.Disallowed; return outcome; }
                run.ItemTrigger = itemTrigger;
                run.ParentObject = parent;
                run.SourceObject = source;
                run.Attacker = origin.Attacker;
                run.AnonymousSource = !source && (caster == null || (options & CastOptions.AnonymousSource) != 0);
                // Retail marks BEGIN processed before charging. EndAll saw the older runs
                // during payment, so apply the same deferred interruption to this one.
                if (knockedOut) SpellMaintenance.InterruptSourceMagic(run, caster);
                if (parent && parent != caster?.Body) run.ParentAptitude = parent.Critter?.MagickAptitude ?? 0;
                if (!source || source != caster?.Body) run.SourceAptitude = source ? source.Critter?.MagickAptitude ?? 0 : 0;
                run.TargetObject = obj;
                run.TargetTile = tile;
                Maintenance.IncludeObject(run, obj);
                if (t != null && spell.Components.Count == 0) run.Resistance[t] = resist;
                outcome.Maintained = run;
                run.BeginCostPending = deferCost;
                run.WorldAction = (options & CastOptions.WorldAction) != 0;
                run.PendingBegin = true;
                if (!(BeginPresentation?.Invoke(run) ?? false)) outcome.Result = ResumeBegin(run);
                if (t != null && run.Resistance.TryGetValue(t, out SpellResistOutcome primary))
                    outcome.DamageReduction = primary.DamageReductionPercent;
            }
            finally { _castDepth--; }
            return outcome;
        }

        internal static bool Concentrates(Critter caster, Spell spell) => spell.IsTech || caster == null ||
            (caster.Stats.Effective(Stat.Intelligence) >= 5 && caster.Stats.Effective(Stat.Willpower) >= spell.MinWillpower);

        public static CastResult PayCost(Critter caster, Spell spell, bool itemCast = false,
            WorldObject sourceItem = null, CastOptions options = CastOptions.None)
        {
            CastResult result = CheckCost(caster, spell, itemCast, sourceItem, options);
            if (result != CastResult.Ok || caster == null || spell.IsTech || (options & CastOptions.Free) != 0 ||
                !spell.ChargeBeginCost || (itemCast && !sourceItem)) return result;
            int cost = SpellRules.ChargeCost(spell, !sourceItem && caster.Race == Race.Dwarf,
                !sourceItem && Mastered(caster, spell));
            return SpellResources.Pay(caster, spell, cost, sourceItem) ? CastResult.Ok : CastResult.NotEnoughFatigue;
        }

        public static CastResult CheckCost(Critter caster, Spell spell, bool itemCast = false,
            WorldObject sourceItem = null, CastOptions options = CastOptions.None)
        {
            if (spell == null) return CastResult.NoTarget;
            if (caster == null) return (options & CastOptions.Free) != 0 ? CastResult.Ok : CastResult.NoTarget;
            if (!itemCast && !sourceItem && (options & CastOptions.AnonymousSource) == 0 &&
                (caster.Stats.Hp <= 0 || (caster.Body && caster.Body.IsDead) || CombatStats.IsUnconscious(caster)))
                return CastResult.Disallowed;
            if (!itemCast && !sourceItem && (options & CastOptions.BypassKnowledge) == 0 &&
                !caster.Spells.Knows(spell) && (!caster.Body || !caster.Body.KnowsSpell(spell.Id))) return CastResult.NotKnown;
            if (itemCast || sourceItem || (options & CastOptions.AnonymousSource) != 0) return CastResult.Ok;
            if (!Concentrates(caster, spell)) return CastResult.LostConcentration;
            if (spell.IsTech || (options & (CastOptions.Free | CastOptions.BypassKnowledge)) != 0) return CastResult.Ok;
            // The UI and throw goal test the undiscounted price, including deferred teleportation.
            int cost = SpellRules.CastCost(spell, caster.Race == Race.Dwarf, false);
            return SpellResources.CanPay(caster, spell, cost) ? CastResult.Ok : CastResult.NotEnoughFatigue;
        }

        public static MaintainedSpell BeginPaidCast(Critter caster, Spell spell, Critter target = null,
            WorldObject sourceItem = null, CastOptions options = CastOptions.None)
        {
            if (Maintenance == null) Maintenance = new SpellMaintenance();
            MaintainedSpell run = Maintenance.Add(caster, target, spell, sourceItem);
            if (run != null)
            {
                run.Unresistable = spell.NoResist || (options & CastOptions.Unresistable) != 0;
                run.Free = (options & CastOptions.Free) != 0;
                run.AnonymousSource = caster == null || (options & CastOptions.AnonymousSource) != 0;
                if (run.AnonymousSource)
                {
                    run.SourceObject = null;
                    if (spell.IsMaintained) run.RemainingTriggers = spell.DurationTriggerCount > 0 ? spell.DurationTriggerCount : 8;
                }
            }
            return run;
        }

        public static void FinishCast(MaintainedSpell run)
        {
            if (run == null || run.Ended || run.PendingBegin) return;
            if (run.Persistent && !run.Unresistable)
            {
                // Scheduling the first maintenance event changes the native action immediately.
                if (run.Spell.IsMaintained)
                {
                    run.Stage = SpellStage.Maintain;
                    if (run.AnonymousSource && run.RemainingTriggers == 0)
                        run.RemainingTriggers = run.Spell.DurationTriggerCount > 0 ? run.Spell.DurationTriggerCount : 8;
                }
                return;
            }
            if (run.AwaitingCallback) return;
            // A callback is delivered by the animation owner when one was actually scheduled.
            run.Ending = true;
            ExecuteStage(run, SpellStage.End);
            if (!run.AwaitingCallback) Maintenance?.Retire(run);
        }

        /// <summary>magictech.c sub_4574D0/sub_457530: consumed items lose source ownership while
        /// their parent caster and any projectile, effects or duration remain alive.</summary>
        public static void DetachSourceItem(WorldObject item)
        {
            if (!item || Maintenance == null) return;
            foreach (MaintainedSpell run in Maintenance.Active)
            {
                if (run.SourceItem != item && run.SourceObject != item && run.Parent != item) continue;
                run.SourceItem = null;
                run.SourceObject = null;
                run.AnonymousSource = true;
            }
        }

        public static void ExecuteBegin(MaintainedSpell run) => ExecuteStage(run, SpellStage.Begin);

        // The throw cleanup also pays for an interrupted attempt (0x429DD8 -> 0x456FA0).
        internal static bool PayPendingBeginCost(MaintainedSpell run)
        {
            if (!run.BeginCostPending) return true;
            run.BeginCostPending = false;
            Critter caster = run.Caster;
            if (caster == null) return false;
            int cost = SpellRules.ChargeCost(run.Spell, caster.Race == Race.Dwarf, Mastered(caster, run.Spell));
            bool conscious = !CombatStats.IsUnconscious(caster);
            bool paid = SpellResources.Pay(caster, run.Spell, cost);
            if (conscious && CombatStats.IsUnconscious(caster)) SpellMaintenance.InterruptSourceMagic(run, caster);
            return paid;
        }

        public static CastResult ResumeBegin(MaintainedSpell run)
        {
            if (run == null || run.Ended || !run.PendingBegin) return CastResult.NoTarget;
            run.PendingBegin = false;
            if (!PayPendingBeginCost(run))
            {
                Maintenance?.Retire(run);
                return CastResult.NotEnoughFatigue;
            }
            if (Forbidden(run.Parent, run.Spell, run.TargetObject))
            {
                Maintenance?.Retire(run);
                return CastResult.Disallowed;
            }
            Maintenance?.CancelConflicts(run);
            if (run.Spell.Components.Count > 0) ExecuteBegin(run);
            else
            {
                int reduction = run.Target != null && run.Resistance.TryGetValue(run.Target, out SpellResistOutcome resist)
                    ? resist.DamageReductionPercent : 0;
                ApplyBegin(run, run.Target, reduction);
            }
            if (run.Spell.Components.Count > 0 && HasStage(run.Spell, SpellStage.Begin) && !run.HadSuccessfulTarget)
            {
                Maintenance?.Retire(run); // no END for a spell nullified before its BEGIN could execute
                return CastResult.Resisted;
            }
            if (run.Spell.IsMaintained && !run.Spell.IsTech && !run.AnonymousSource && !run.Unresistable &&
                run.Caster != null && Maintenance != null &&
                Maintenance.CountFor(run.Caster) > SpellRules.MaintainCapacity(run.Caster.Stats.Effective(Stat.Intelligence)))
            {
                MaintainTerminated?.Invoke(run.Caster);
                Maintenance.Expire(run); // the native begin cost/payload happen before "Maintain terminated."
                return CastResult.TooManyMaintained;
            }
            FinishCast(run);
            return CastResult.Ok;
        }

        public static bool Mastered(Critter caster, Spell spell) => IsCollegeMastered?.Invoke(caster, spell) ?? false;

        public static void Callback(MaintainedSpell run, bool endCallback = false)
        {
            if (run == null || run.Ended) return;
            // The opening animation may finish while END is already playing. Its callback
            // still owns its effects, but only END_CALLBACK can retire this invocation.
            if (!endCallback && run.Ending && run.Stage == SpellStage.End && HasStage(run.Spell, SpellStage.EndCallback))
            {
                ExecuteStage(run, SpellStage.Callback);
                run.Stage = SpellStage.End;
                return;
            }
            run.AwaitingCallback = false;
            ExecuteStage(run, endCallback ? SpellStage.EndCallback : SpellStage.Callback);
            if (run.Ending)
            {
                if (!run.AwaitingCallback) Maintenance?.Retire(run);
                return;
            }
            FinishCast(run);
        }

        public static bool IsDisallowed(Critter caster, Spell spell, Critter target)
            => Forbidden(caster?.Body, spell, target?.Body);

        internal static bool Forbidden(WorldObject parent, Spell spell, WorldObject target)
            => parent && ((parent.SpellFlags & spell.DisallowedCasterSpellFlags) != 0 ||
                (target && ((target.SpellFlags & spell.DisallowedTargetSpellFlags) != 0 ||
                    ((uint)target.CritterFlags & spell.DisallowedTargetCritterFlags) != 0)));

        public static SpellResistOutcome RollResist(Critter caster, Spell spell, Critter target, WorldObject parent = null)
        {
            if (target == null) return default;
            int stat = spell.ResistStat >= 0 && spell.ResistStat < CritterStats.BasicCount
                ? target.Stats.Effective((Stat)spell.ResistStat) : 0;
            bool self = SpellHitRules.IsSelf(caster, parent, target);
            bool unresistable = spell.NoResist || spell.IsTech;
            if (!unresistable && SpellHitRules.IsImmuneToDisintegrate(spell, target.Body))
                return new SpellResistOutcome { Resisted = true };
            // magictech.c:3369 (retail 0x4538B3): a player's armed "save against magick" answers the next
            // resistible magick spell of somebody else aimed at it.
            bool saved = !self && !unresistable && FateRules.Resolve(target, Fate.SaveAgainstMagick);
            // A spell cast at maximum is not helped along by its target's dislike of magick (:3376).
            int aptitude = IsFateMaximized ? Math.Max(0, target.MagickAptitude) : target.MagickAptitude;
            return SpellRules.ResistRoll(spell, self, unresistable,
                SpellHitRules.RawResistance(target.Body), aptitude,
                stat, true, Rng, saved);
        }

        public static SpellResistOutcome ApplyToSecondary(Critter caster, Spell spell, Critter target,
            MaintainedSpell run = null)
        {
            if (target == null || spell == null || IsDisallowed(caster, spell, target))
                return new SpellResistOutcome { Resisted = true };
            SpellResistOutcome resist = run != null && run.Unresistable ? default : RollResist(caster, spell, target, run?.Parent);
            if (!resist.Resisted)
            {
                if (run == null)
                {
                    run = BeginPaidCast(caster, spell, target);
                    if (run == null) return new SpellResistOutcome { Resisted = true };
                    ApplyBegin(run, target, resist.DamageReductionPercent);
                    FinishCast(run);
                }
                else
                {
                    run.Resistance[target] = resist;
                    ApplyBegin(run, target, resist.DamageReductionPercent);
                }
            }
            return resist;
        }

        private static void ApplyBegin(MaintainedSpell run, Critter target, int reduction)
        {
            if (run == null || target == null) return;
            Maintenance?.IncludeTarget(run, target);
            if (run.Spell.Components.Count > 0) ExecuteStage(run, SpellStage.Begin, target, reduction);
            else ApplyPayload(run.Spell, run.Caster, target, reduction, null, run);
        }

        public static bool HasStage(Spell spell, SpellStage stage)
        {
            foreach (SpellComponent component in spell.Components)
                if (component.Stage == stage) return true;
            return false;
        }

        /// <summary>Single-target Begin calls are used while expanding an area cast. Later stages use
        /// the invocation membership, so secondary effects and authored removals stay with their owner.</summary>
        /// <summary>The stage being run is cast "at maximum" by a fate (the engine's
        /// <c>magictech_cur_is_fate_maximized</c>): the caster's aptitude counts as 100, and a target's
        /// negative aptitude does not add to its resistance.</summary>
        public static bool IsFateMaximized { get; private set; }
        internal static MaintainedSpell CurrentRun { get; private set; }

        public static void ExecuteStage(MaintainedSpell run, SpellStage stage, Critter singleTarget = null,
            int damageReduction = 0)
        {
            if (run == null || run.Ended) return;
            // magictech.c:2034 (retail 0x451296): a stage with components, cast by a player itself — not
            // from an item — consumes maximum Fate. Its aptitude writes survive later stages.
            bool maximized = !IsFateMaximized && run.Caster is PlayerCharacter && !run.SourceItem && HasStage(run.Spell, stage)
                && FateRules.Resolve(run.Caster, Fate.SpellAtMaximum);
            MaintainedSpell previous = CurrentRun;
            CurrentRun = run;
            if (maximized)
            {
                run.ParentAptitude = run.SourceAptitude = 100;
                IsFateMaximized = true;
            }
            try { ExecuteStageCore(run, stage, singleTarget, damageReduction); }
            finally
            {
                CurrentRun = previous;
                if (maximized) IsFateMaximized = false;
            }
        }

        private static void ExecuteStageCore(MaintainedSpell run, SpellStage stage, Critter singleTarget, int damageReduction)
        {
            if (run == null || run.Ended) return;
            run.Stage = stage;
            if (Maintenance != null) Maintenance.LastTargetIsCritter = false;
            if (stage < SpellStage.End && run.SourceObject && (run.SourceObject.SpellFlags & 0x800) != 0)
            {
                bool ownsShell = run.OwnedFlags.Exists(binding => binding.Field == "obj_f_spell_flags" && (binding.Mask & 0x800) != 0);
                if (!ownsShell)
                {
                    if (stage == SpellStage.Maintain) Maintenance?.End(run);
                    return;
                }
            }
            run.ReflectionChargedTargets.Clear();
            run.NotifiedTargets.Clear();
            var program = run.Spell.Components.FindAll(component => component.Stage == stage);
            IEnumerable<SpellTargetRow> stageSelection = singleTarget == null ? ResolveStageTargets?.Invoke(run, stage) : null;
            var stageTargets = stageSelection != null ? new List<SpellTargetRow>(stageSelection) : new List<SpellTargetRow>();
            if (stageSelection == null)
            {
                if (singleTarget != null) stageTargets.Add(new SpellTargetRow(singleTarget.Body));
                else if (run.Targets.Count > 0)
                    foreach (Critter target in run.Targets) stageTargets.Add(new SpellTargetRow(target.Body));
                else stageTargets.Add(new SpellTargetRow(run.TargetObject));
            }
            if (stage == SpellStage.Begin && stageTargets.Count == 0) run.HadSuccessfulTarget = true;
            Vector2Int? previousTile = run.CurrentTile;
            int previousReduction = run.CurrentReduction;
            WorldObject originalSource = run.SourceObject;
            WorldObject previousTarget = run.CurrentTargetObject;
            var previousTargets = new List<WorldObject>(run.CurrentTargetObjects);
            var previousSummons = new List<WorldObject>(run.CurrentSummons);
            try
            {
                foreach (SpellTargetRow row in stageTargets)
                {
                    run.SourceObject = run.AnonymousSource ? null : originalSource;
                    WorldObject stageTarget = row.Object;
                    if (program.Count > 0) Maintenance?.ObserveTarget(stageTarget);
                    run.CurrentTile = row.Tile;
                    Critter current = singleTarget ?? Resolve(stageTarget) ??
                        (run.Target != null && run.Target.Body == stageTarget ? run.Target : null);
                    if (!SelectProtectedTarget(run, ref stageTarget, ref current)) continue;
                    if (!EnterTarget(run, stageTarget, current, damageReduction, out int reduction)) continue;
                    run.CurrentReduction = reduction;
                    run.CurrentTargetObject = stageTarget;
                    run.CurrentTargetObjects.Clear();
                    run.CurrentSummons.Clear();
                    int pc = 0, steps = 0;
                    while (pc < program.Count && !run.Ended)
                    {
                        if (++steps > 4096) throw new InvalidOperationException("Spell component branch loop exceeded its execution budget.");
                        SpellComponent component = program[pc];
                        int next = pc + 1;
                        if (run.Spell.ItemTriggers != 0 && component.ItemTriggers != 0
                            && ((component.ItemTriggers & run.ItemTrigger) == 0
                                || ((component.ItemTriggers & 0x100) != 0 && (run.ItemTrigger & 0x100) == 0)))
                        {
                            pc = next;
                            continue;
                        }
                        IEnumerable<WorldObject> selected = singleTarget == null
                            ? ResolveComponentTargets?.Invoke(run, component) : null;
                        var targets = selected != null ? new List<WorldObject>(selected) : new List<WorldObject>();
                        if (selected == null)
                        {
                            ulong flags = component.Targets.Flags != 0 ? component.Targets.Flags :
                                run.Spell.StageTargets[(int)stage]?.Flags ?? 0;
                            if ((flags & 0x2000000000000003UL) != 0) targets.Add(run.Caster?.Body);
                            else if ((flags & 0x400000000000UL) != 0) targets.AddRange(run.SummonedObjects);
                            else targets.Add(stageTarget);
                        }
                        foreach (WorldObject obj in targets)
                        {
                            if ((component.ApplyTargets.Flags & (SpellTargetFlags.Self | SpellTargetFlags.Source | SpellTargetFlags.Summoned)) != 0)
                                Maintenance?.ObserveTarget(obj);
                            Critter target = Resolve(obj) ?? (obj == stageTarget ? current : null) ??
                                (run.Caster != null && obj == run.Caster.Body ? run.Caster : null);
                            bool branch = false;
                            if (component.Type == SpellComponentType.Terminate) branch = true;
                            else if (component.Type == SpellComponentType.ChargeNBranch)
                            {
                                run.LastResourceCost = component.Cost;
                                branch = !run.AnonymousSource && run.Caster != null &&
                                    !SpellResources.Pay(run.Caster, run.Spell, component.Cost, run.SourceItem);
                            }
                            else if (component.Type == SpellComponentType.TestNBranch && target != null)
                                branch = !Compare(ReadValue(obj, target, component.TraitField), component.Value, component.Comparison);
                            else if (component.Type != SpellComponentType.TestNBranch)
                                ExecuteComponent(run, component, target, obj, reduction);
                            if (branch)
                            {
                                // Native assigns comp=branch and the for-loop then increments it.
                                next = component.Type == SpellComponentType.Terminate || component.Branch < 0
                                    ? program.Count : Math.Min(component.Branch + 1, program.Count);
                                break;
                            }
                        }
                        pc = next;
                    }
                    if (program.Count > 0 && run.SourceObject != originalSource) Maintenance?.ObserveTarget(run.SourceObject);
                }
            }
            finally
            {
                run.SourceObject = run.AnonymousSource ? null : originalSource;
                run.CurrentReduction = previousReduction;
                run.CurrentTile = previousTile;
                run.CurrentTargetObject = previousTarget;
                run.CurrentTargetObjects.Clear();
                run.CurrentTargetObjects.AddRange(previousTargets);
                run.CurrentSummons.Clear();
                run.CurrentSummons.AddRange(previousSummons);
            }
        }

        private static int ReadValue(WorldObject obj, Critter target, string field)
        {
            switch (field)
            {
                case "obj_f_hp_damage": return target.Stats.HpDamage;
                case "obj_f_critter_fatigue_damage": return target.Stats.FatigueDamage;
                case "obj_f_spell_flags":
                case "obj_f_flags":
                case "obj_f_critter_flags":
                case "obj_f_npc_flags":
                case "obj_f_item_flags": return unchecked((int)GetObjectFlags(obj, field));
                default: return ReadObjectValue?.Invoke(obj, field) ?? 0;
            }
        }

        private static bool Compare(int value, int test, string comparison)
        {
            switch (comparison)
            {
                case "Equal": return value == test;
                case "GreaterThan": return value > test;
                case "GreaterThanOrEqual": return value >= test;
                case "LessThan": return value < test;
                case "LessThanOrEqual": return value <= test;
                default: return false;
            }
        }

        private static Critter Resolve(WorldObject obj) => obj ? (ResolveCritter?.Invoke(obj) ?? obj.Critter) : null;

        // A save belongs to the stage row. Redirects, branches and summoned objects share its result.
        private static bool EnterTarget(MaintainedSpell run, WorldObject obj, Critter target, int initial, out int reduction)
        {
            reduction = initial;
            if (run.Stage != SpellStage.Begin)
            {
                if (target == null && obj && run.ObjectResistance.TryGetValue(obj, out SpellResistOutcome prior))
                    reduction = prior.DamageReductionPercent;
                if (target != null && run.Resistance.TryGetValue(target, out SpellResistOutcome saved))
                    reduction = saved.DamageReductionPercent;
                return true;
            }
            if (target != null)
            {
                if (!run.Resistance.TryGetValue(target, out SpellResistOutcome resist))
                {
                    resist = run.Unresistable ? default : RollResist(run.Caster, run.Spell, target, run.Parent);
                    run.Resistance[target] = resist;
                }
                if (resist.Resisted)
                {
                    if (obj && run.Spell.Offensive && run.Spell.ResistStat == (int)Stat.Willpower &&
                        target.Stats.Effective(Stat.Willpower) >= 20 && run.NotifiedTargets.Add(obj))
                        TargetAffected?.Invoke(run, obj);
                    if (obj) SpellHitRules.GenericVisual?.Invoke(obj, 643);
                    return false;
                }
                reduction = resist.DamageReductionPercent;
                Maintenance?.IncludeTarget(run, target);
            }
            else if (obj && !run.Unresistable && !run.Spell.IsTech && obj != run.Parent)
            {
                SpellResistOutcome resist = SpellRules.ResistRoll(run.Spell, false, false, SpellHitRules.RawResistance(obj),
                    0, 0, false, Rng);
                run.ObjectResistance[obj] = resist;
                if (resist.Resisted)
                {
                    SpellHitRules.GenericVisual?.Invoke(obj, 643);
                    return false;
                }
                reduction = resist.DamageReductionPercent;
            }
            run.UpkeepResistance = reduction;
            run.HadSuccessfulTarget = true;
            return true;
        }

        private static void ExecuteComponent(MaintainedSpell run, SpellComponent component, Critter target,
            WorldObject obj, int reduction)
        {
            if (obj)
            {
                uint flags = obj.SpellFlags;
                if ((flags & component.Targets.RequiredSpellFlags) != component.Targets.RequiredSpellFlags ||
                    (flags & component.Targets.ExcludedSpellFlags) != 0) return;
                Maintenance?.IncludeObject(run, obj);
            }
            if (obj && ((run.Spell.Offensive && component.Stage != SpellStage.End) || component.Type == SpellComponentType.Damage)
                && run.NotifiedTargets.Add(obj)) TargetAffected?.Invoke(run, obj);
            switch (component.Type)
            {
                case SpellComponentType.Noop: return;
                case SpellComponentType.Damage:
                    if (target == null) { ExecuteWorldComponent?.Invoke(run, component, obj); return; }
                    ApplyComponentDamage(run, component, target, reduction);
                    return;
                case SpellComponentType.Heal:
                    if (target == null) { ExecuteWorldComponent?.Invoke(run, component, obj); return; }
                    // Resurrection can be vetoed by SAP_RESURRECT and native critter flags. The world
                    // transition must happen before any health changes, including a FULL heal.
                    ExecuteWorldComponent?.Invoke(run, component, obj);
                    if ((target.Body && target.Body.IsDead) || target.Stats.Hp <= 0) return;
                    // combat_heal FULL sets normal healing to all HP damage. Poison/fatigue amounts
                    // were not populated by MTComponentHeal in this branch.
                    if ((component.DamageFlags & 1) != 0) { target.Stats.HpDamage = 0; return; }
                    int heal = Amount(component.Min, component.Max, component.Scaled && run.Caster != null, run.ParentAptitude);
                    if (component.DamageType == 4) target.Stats.FatigueDamage = Math.Max(0, target.Stats.FatigueDamage - heal);
                    else if (component.DamageType == 1) target.Stats.PoisonLevel = Math.Max(0, target.Stats.PoisonLevel - heal);
                    else target.Stats.HpDamage = Math.Max(0, target.Stats.HpDamage - heal);
                    return;
                case SpellComponentType.Effect:
                    if (target == null) return;
                    int count = component.Count + Math.Max(0, component.EffectScale) * run.ParentAptitude / 100;
                    for (int i = 0; i < count; i++)
                    {
                        if (component.Remove) target.Effects.RemoveFirstById(component.EffectNum);
                        else AddEffect(run, target, component.EffectNum, (EffectCause)component.Cause);
                    }
                    return;
                case SpellComponentType.ObjFlag:
                    SetObjectFlag(run, obj, component.FlagField, component.FlagMask, component.FlagOn);
                    return;
                case SpellComponentType.Dispel:
                    Maintenance?.Dispel(obj, run);
                    ExecuteWorldComponent?.Invoke(run, component, obj);
                    return;
                case SpellComponentType.Cast:
                    Spell chained = SpellResolver?.Invoke(component.SpellId);
                    // Native CAST has no source, retains parent attribution, and does not debit parent fatigue.
                    if (chained != null && target != null && run.Caster != null)
                        Cast(run.Caster, chained, target, options: CastOptions.BypassKnowledge | CastOptions.Free | CastOptions.AnonymousSource);
                    else ExecuteWorldComponent?.Invoke(run, component, obj);
                    return;
                case SpellComponentType.Terminate:
                    Maintenance?.End(run);
                    return;
                default:
                    ExecuteWorldComponent?.Invoke(run, component, obj);
                    return;
            }
        }

        // magictech.c sub_455550. The invocation retains parent attribution while reflection swaps source.
        private static bool SelectProtectedTarget(MaintainedSpell run, ref WorldObject obj, ref Critter target)
        {
            if (!obj) return true;
            uint owned = 0;
            foreach (SpellFlagBinding binding in run.OwnedFlags)
                if (binding.Field == "obj_f_spell_flags") owned |= binding.Mask;
            if (obj == run.Parent) return true;
            if ((obj.SpellFlags & 0x800) != 0 && (owned & 0x800) == 0) return false;
            if (run.Spell.NoReflect || ((obj.SpellFlags & 0x2000) == 0 && !run.Reflected)) return true;
            run.Reflected = true;
            if ((owned & 0x2000) == 0 && run.ReflectionChargedTargets.Add(obj))
            {
                MaintainedSpell shield = Maintenance?.OwnerOfFlag(obj, 0x2000);
                if (shield?.Caster != null) SpellResources.Pay(shield.Caster, null, SpellResources.LastRequestedCost);
            }
            if (obj == run.SourceObject || (owned & 0x2000) != 0) return true;
            if (run.SourceObject && (run.SourceObject.SpellFlags & 0x2000) != 0) return false;
            WorldObject source = run.SourceObject;
            run.SourceObject = obj;
            obj = source;
            target = run.Caster != null && obj == run.Caster.Body ? run.Caster : Resolve(obj);
            return true;
        }

        private static void ApplyComponentDamage(MaintainedSpell run, SpellComponent component, Critter target, int reduction)
        {
            int type = component.DamageType;
            if (type < 0 || type > 5) { ExecuteWorldComponent?.Invoke(run, component, target.Body); return; }
            bool full = (component.DamageFlags & 1) != 0;
            bool death = (component.DamageFlags & 4) != 0;
            if (death && reduction > 0) return;
            int amount = full ? (type == 4 ? target.Stats.Fatigue + 10 : target.Stats.Hp) :
                Amount(component.Min, component.Max, component.Scaled && run.Caster != null, run.ParentAptitude);
            if (death) amount = target.Stats.Hp;
            var damage = new int[5];
            int reduced = Math.Max(0, SpellRules.ReduceDamage(amount, reduction));
            if (type == 5)
            {
                CorrodeEquipment?.Invoke(run, target.Body, reduced);
                damage[0] = reduced / 3;
            }
            else damage[type] = reduced;
            int hpBefore = target.Stats.HpDamage, fatigueBefore = target.Stats.FatigueDamage, poisonBefore = target.Stats.PoisonLevel;
            if (!CombatStats.TryApplyDamage(target, damage, out _, run.Caster,
                ignoreResistance: full || death || (component.DamageFlags & 0x01000000) != 0)) return;
            if (target.Stats.HpDamage > hpBefore || target.Stats.FatigueDamage > fatigueBefore || target.Stats.PoisonLevel > poisonBefore)
                DamageApplied?.Invoke(run, target.Body);
            if (target.Stats.Hp <= 0 && !(target.Body && target.Body.IsDead)) LethalDamage?.Invoke(target, run.Caster);
            if ((component.DamageFlags & ~0x01800005u) != 0)
                ExecuteWorldComponent?.Invoke(run, component, target.Body);
        }

        private static void AddEffect(MaintainedSpell run, Critter target, int effectId, EffectCause cause)
        {
            Effect effect = EffectNumberResolver?.Invoke(effectId, 0) ?? EffectResolver?.Invoke(run.Spell, 0);
            if (effect == null) return;
            effect.Id = effectId;
            effect.Cause = cause;
            effect.Source = run.Spell;
            effect.SpellInstanceId = run.Id;
            effect.Duration = 0;
            target.Effects.Add(effect);
            run.EffectBindings.Add(new SpellEffectBinding { Target = target, Effect = effect });
            Maintenance?.IncludeTarget(run, target);
        }

        /// <summary>Compatibility path for hand-built spells. Parsed spells execute their full program.</summary>
        public static void ApplyPayload(Spell spell, Critter caster, Critter target, int damageReduction = 0,
            List<Effect> appliedEffects = null, MaintainedSpell run = null)
        {
            if (spell == null || target == null) return;
            int aptitude = run?.ParentAptitude ?? caster?.MagickAptitude ?? 0;
            if (run != null && target.Body && (spell.Offensive || spell.HasDamage) && run.NotifiedTargets.Add(target.Body))
                TargetAffected?.Invoke(run, target.Body);
            if (spell.HasHeal)
                target.Stats.HpDamage = Math.Max(0, target.Stats.HpDamage - Amount(spell.HealMin, spell.HealMax, spell.HealScaled, aptitude));
            if (spell.DamageMin != null)
            {
                var damage = new int[spell.DamageMin.Length];
                for (int i = 0; i < damage.Length; i++)
                    if (spell.DamageMax[i] > 0)
                        damage[i] = SpellRules.ReduceDamage(Amount(spell.DamageMin[i], spell.DamageMax[i], spell.DamageScaled, aptitude), damageReduction);
                int hpBefore = target.Stats.HpDamage, fatigueBefore = target.Stats.FatigueDamage, poisonBefore = target.Stats.PoisonLevel;
                CombatStats.ApplyDamage(target, damage, caster);
                if (target.Stats.HpDamage > hpBefore || target.Stats.FatigueDamage > fatigueBefore || target.Stats.PoisonLevel > poisonBefore)
                    DamageApplied?.Invoke(run, target.Body);
                if (target.Stats.Hp <= 0 && !(target.Body && target.Body.IsDead)) LethalDamage?.Invoke(target, caster);
            }
            if (spell.EffectNum < 0) return;
            for (int i = 0; i < spell.EffectCount; i++)
            {
                if (run != null) AddEffect(run, target, spell.EffectNum, EffectCause.Spell);
                else
                {
                    Effect effect = EffectNumberResolver?.Invoke(spell.EffectNum, EffectDuration(spell, caster)) ??
                        EffectResolver?.Invoke(spell, EffectDuration(spell, caster));
                    if (effect == null) break;
                    effect.Source = spell;
                    target.Effects.Add(effect);
                    appliedEffects?.Add(effect);
                }
            }
        }

        /// <summary>Only authored durations create timed effects. Instant effects have no invented timeout.</summary>
        public static float EffectDuration(Spell spell, Critter caster)
        {
            if (!spell.HasDuration || spell.IsMaintained) return 0;
            int stat = spell.DurationStat >= 0 && spell.DurationStat < CritterStats.BasicCount && caster != null
                ? caster.Stats.Effective((Stat)spell.DurationStat) : 0;
            return SpellRules.DurationSeconds(spell, stat, Mastered(caster, spell));
        }

        public static uint GetObjectFlags(WorldObject obj, string field)
        {
            if (!obj) return 0;
            switch (field)
            {
                case "obj_f_spell_flags": return obj.SpellFlags;
                case "obj_f_critter_flags": return unchecked((uint)obj.CritterFlags);
                case "obj_f_npc_flags": return unchecked((uint)obj.NpcFlags);
                case "obj_f_item_flags": return unchecked((uint)obj.ItemFlags);
                case "obj_f_flags": return obj.ObjectFlags;
                default: return ReadObjectFlags?.Invoke(obj, field) ?? 0;
            }
        }

        public static void SetObjectFlag(MaintainedSpell run, WorldObject obj, string field, uint mask, bool on)
        {
            if (!obj || string.IsNullOrEmpty(field) || mask == 0) return;
            if (!on && (mask & 1) != 0 && (field == "obj_f_portal_flags" || field == "obj_f_container_flags")
                && run != null && Unlock != null && !Unlock(run, obj)) return;
            uint before = GetObjectFlags(obj, field);
            uint change = mask;
            if (run != null)
            {
                SpellFlagBinding binding = run.OwnedFlags.Find(b => b.Target == obj && b.Field == field);
                if (on)
                {
                    if (binding == null)
                    { binding = new SpellFlagBinding { Target = obj, Field = field }; run.OwnedFlags.Add(binding); }
                    binding.Mask |= mask;
                    Maintenance?.IncludeObject(run, obj);
                }
                else
                {
                    if (binding != null)
                    {
                        binding.Mask &= ~mask;
                        if (binding.Mask == 0) run.OwnedFlags.Remove(binding);
                    }
                    // Native shared ownership applies specifically to OBJ_F_SPELL_FLAGS (0x455100).
                    if (field == "obj_f_spell_flags") change &= ~(Maintenance?.OtherOwnedFlags(run, obj, field) ?? 0);
                }
            }
            uint after = on ? before | change : before & ~change;
            // World callbacks need to compare the previous flags before updating collision/presentation.
            WriteObjectFlags?.Invoke(obj, field, after);
            switch (field)
            {
                case "obj_f_spell_flags": obj.SpellFlags = after; break;
                case "obj_f_critter_flags": obj.CritterFlags = unchecked((int)after); break;
                case "obj_f_npc_flags": obj.NpcFlags = unchecked((int)after); break;
                case "obj_f_item_flags": obj.ItemFlags = unchecked((int)after); break;
                case "obj_f_flags": obj.ObjectFlags = after; break;
                default: break;
            }
            uint changed = before ^ after;
            if (changed != 0) FlagChanged?.Invoke(run, obj, field, changed, on);
        }

        private static int Amount(int min, int max, bool scaled, int aptitude) =>
            scaled ? SpellRules.ScaledAmount(min, max, aptitude) : Rng.Next(min, Math.Max(min, max) + 1);
    }
}
