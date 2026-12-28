using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Saves
{
    /// <summary>Copies active magictech graphs without re-casting, paying costs or re-rolling effects.
    /// The world materializes saved summons and actors first, then resolves the invocation references.</summary>
    public static class SpellSaveMapper
    {
        public static ActiveEffectRecord CaptureEffect(Effect effect) => new ActiveEffectRecord
        {
            Id = effect.Id,
            Name = effect.Name,
            Cause = (int)effect.Cause,
            Duration = effect.Duration,
            SpellInstanceId = effect.SpellInstanceId,
            SourceSpell = (effect.Source as Spell)?.Id,
            HasModifiers = true,
            Modifiers = ActiveEffectRecord.CloneModifiers(effect.Modifiers),
            StatDeltas = Copy(effect.StatDeltas),
            ResistDeltas = Copy(effect.ResistDeltas),
            BasicSkillDeltas = Copy(effect.BasicSkillDeltas),
            TechSkillDeltas = Copy(effect.TechSkillDeltas),
            AcDelta = effect.AcDelta,
            MaxHpDelta = effect.MaxHpDelta,
            MagickPointsDelta = effect.MagickPointsDelta,
            TechPointsDelta = effect.TechPointsDelta,
            AptitudeDelta = effect.AptitudeDelta,
        };

        public static Effect RestoreEffect(ActiveEffectRecord record, Func<int, Spell> spell = null,
            Func<int, float, Effect> legacyEffect = null)
        {
            if (record == null) return null;
            Effect effect = record.HasModifiers ? new Effect
            {
                Name = record.Name,
                StatDeltas = Copy(record.StatDeltas),
                ResistDeltas = Copy(record.ResistDeltas),
                BasicSkillDeltas = Copy(record.BasicSkillDeltas),
                TechSkillDeltas = Copy(record.TechSkillDeltas),
                AcDelta = record.AcDelta,
                MaxHpDelta = record.MaxHpDelta,
                MagickPointsDelta = record.MagickPointsDelta,
                TechPointsDelta = record.TechPointsDelta,
                AptitudeDelta = record.AptitudeDelta,
                Modifiers = ActiveEffectRecord.CloneModifiers(record.Modifiers),
            } : (legacyEffect ?? Casting.World.BuildEffect)(record.Id, record.Duration);
            if (effect == null) return null;
            effect.Id = record.Id;
            effect.Cause = (EffectCause)record.Cause;
            effect.Duration = record.Duration;
            effect.SpellInstanceId = record.SpellInstanceId;
            if (record.SourceSpell.HasValue) effect.Source = spell?.Invoke(record.SourceSpell.Value);
            return effect;
        }

        /// <summary>Independent effects only. Run-owned effects are captured once with their bindings.</summary>
        public static List<ActiveEffectRecord> CaptureEffects(Critter critter)
        {
            var effects = new List<ActiveEffectRecord>();
            if (critter != null)
                foreach (Effect effect in critter.Effects.Active)
                    if (Independent(effect)) effects.Add(CaptureEffect(effect));
            return effects;
        }

        /// <param name="withMarks">False for a profile written before the effects of blessings and curses
        /// were part of the list: the ones laid on again from the journal stay.</param>
        public static void RestoreEffects(List<ActiveEffectRecord> records, Critter target,
            Func<int, Spell> spell = null, Func<int, float, Effect> legacyEffect = null, bool withMarks = true)
        {
            if (records == null || target == null) return; // null overlays are old saves, not an explicit clear
            int hpDamage = target.Stats.HpDamage, fatigueDamage = target.Stats.FatigueDamage;
            using CritterEffects.RebuildScope loading = target.Effects.Rebuilding(); // a saved list, not effects gained
            var previous = new List<Effect>(target.Effects.Active);
            foreach (Effect effect in previous)
                if (Independent(effect) && (withMarks || !FromMark(effect))) target.Effects.Remove(effect);
            foreach (ActiveEffectRecord record in records)
            {
                // Older profiles also captured the gender effect rebuilt from identity.
                if (record != null && record.Cause == (int)EffectCause.Gender &&
                    previous.Exists(e => e.Cause == EffectCause.Gender && e.Source != null &&
                        e.Id == record.Id && e.Name == record.Name)) continue;
                Effect effect = RestoreEffect(record, spell, legacyEffect);
                if (effect != null) target.Effects.Add(effect);
            }
            // Rebuilding saved modifiers must not heal damage through intermediate pool clamps.
            target.Stats.HpDamage = hpDamage;
            target.Stats.FatigueDamage = fatigueDamage;
        }

        private static bool FromMark(Effect effect)
            => effect.Source != null && (effect.Cause == EffectCause.Bless || effect.Cause == EffectCause.Curse);

        // An effect is part of the saved object (effect.c:488-535). What is left out is what a load
        // lays on again by itself: the effects a spell run owns (saved with the run), the player's own
        // race and background effect (bound to their source, applied from the profile), a critter's authored race, class and gender, and an
        // effect bound to the item that gives it (it goes and comes with the item). An effect merely
        // CAUSED by "an item", or by "race", is not left out: nothing replays an item's insert or wield
        // script at a load — neither does the engine — so what such a script laid on (the expertise of
        // a carried technical manual, script 30017; effect 245 of the barbarian armour, which script
        // 30155 lays on with the cause "race") and the speed penalty of a load are saved as they stand.
        private static bool Independent(Effect effect)
        {
            if (effect.SpellInstanceId != 0 || effect.IsAuthored) return false;
            switch (effect.Cause)
            {
                case EffectCause.Gender:
                case EffectCause.Race:
                case EffectCause.Background:
                case EffectCause.Item:
                    return effect.Source == null;
                default:
                    return true;
            }
        }

        public static List<ActiveSpellRecord> CaptureRuns(SpellMaintenance maintenance, string map,
            Vector2Int renderOrigin, float pixelsPerUnit, Func<WorldObject, string> identify = null)
        {
            var records = new List<ActiveSpellRecord>();
            if (maintenance == null) return records;
            string Oid(WorldObject obj)
            {
                if (!obj) return null;
                string value = identify != null ? identify(obj) : obj.Oid;
                if (string.IsNullOrEmpty(value)) throw new InvalidOperationException("Active spell object has no persistent identity: " + obj.name);
                return value;
            }
            foreach (MaintainedSpell run in maintenance.Active)
            {
                if (run.Ended || run.Spell == null) continue;
                var record = new ActiveSpellRecord
                {
                    Id = run.Id,
                    Slot = run.Slot,
                    HudSlot = run.HudSlot >= 0 ? run.HudSlot : (int?)null,
                    ProjectileElapsed = run.ProjectileElapsed,
                    ProjectileTicks = run.ProjectileTicks,
                    ProjectileFromX = run.ProjectileFrom?.x + renderOrigin.x,
                    ProjectileFromY = run.ProjectileFrom?.y + renderOrigin.y,
                    ProjectileToX = run.ProjectileTo?.x + renderOrigin.x,
                    ProjectileToY = run.ProjectileTo?.y + renderOrigin.y,
                    Spell = run.Spell.Id,
                    CasterOid = Oid(run.Caster?.Body),
                    ParentObjectOid = run.Parent != run.Caster?.Body ? Oid(run.Parent) : null,
                    AttackerOid = Oid(run.ResponsibleActor),
                    TargetOid = Oid(run.TargetObject ? run.TargetObject : run.Target?.Body),
                    SourceItemOid = Oid(run.SourceItem),
                    Timer = run.Timer,
                    DurationInterval = run.DurationInterval,
                    RemainingTriggers = run.RemainingTriggers,
                    Stage = (int)run.Stage,
                    AwaitingCallback = run.AwaitingCallback,
                    Unresistable = run.Unresistable,
                    SourceObjectOid = Oid(run.SourceObject),
                    Reflected = run.Reflected,
                    AnonymousSource = run.AnonymousSource,
                    Ending = run.Ending,
                    InterruptDelay = run.InterruptDelay,
                    SourceAptitude = run.SourceAptitude,
                    ParentAptitude = run.ParentAptitude,
                    LastResourceCost = run.LastResourceCost,
                    ItemTrigger = run.ItemTrigger,
                    HadSuccessfulTarget = run.HadSuccessfulTarget,
                    Free = run.Free,
                    PendingBegin = run.PendingBegin,
                    BeginCostPending = run.BeginCostPending,
                    UpkeepResistance = run.UpkeepResistance,
                    TargetX = run.TargetTile.HasValue ? run.TargetTile.Value.x + renderOrigin.x : (int?)null,
                    TargetY = run.TargetTile.HasValue ? run.TargetTile.Value.y + renderOrigin.y : (int?)null,
                };
                foreach (Critter target in run.Targets) AddOid(record.TargetOids, Oid(target?.Body));
                foreach (WorldObject target in run.SavedTargets) AddOid(record.SavedTargetOids, Oid(target));
                foreach (WorldObject target in run.Objects) AddOid(record.ObjectOids, Oid(target));
                foreach (WorldObject target in run.ReflectionChargedTargets) AddOid(record.ReflectionChargedOids, Oid(target));
                foreach (SpellEffectBinding binding in run.EffectBindings)
                    if (binding.Target?.Body && binding.Effect != null && HasEffect(binding.Target, binding.Effect))
                        record.Effects.Add(new SpellEffectRecord { TargetOid = Oid(binding.Target.Body), Effect = CaptureEffect(binding.Effect) });
                // Migration callers can still build the old primary-target-only list.
                foreach (Effect effect in run.AppliedEffects)
                    if (run.Target?.Body && HasEffect(run.Target, effect) && !run.EffectBindings.Exists(binding => binding.Effect == effect))
                        record.Effects.Add(new SpellEffectRecord { TargetOid = Oid(run.Target.Body), Effect = CaptureEffect(effect) });
                foreach (SpellFlagBinding flag in run.OwnedFlags)
                    if (flag.Target) record.Flags.Add(new SpellFlagRecord { TargetOid = Oid(flag.Target), Field = flag.Field, Mask = flag.Mask });
                foreach (SpellTraitBinding trait in run.Traits)
                    if (trait.Target) record.Traits.Add(new SpellTraitRecord
                    {
                        TargetOid = Oid(trait.Target),
                        Field = trait.Field,
                        OriginalValue = trait.OriginalValue,
                        AppliedValue = trait.Field == "art_num" ? unchecked((int)trait.Target.ArtId) : (int?)null
                    });
                foreach (KeyValuePair<WorldObject, SpellResistOutcome> pair in run.ObjectResistance)
                    if (pair.Key) record.Resistance.Add(new SpellResistanceRecord
                    {
                        TargetOid = Oid(pair.Key),
                        Resisted = pair.Value.Resisted,
                        DamageReductionPercent = pair.Value.DamageReductionPercent,
                    });
                foreach (KeyValuePair<Critter, SpellResistOutcome> pair in run.Resistance)
                    if (pair.Key.Body) record.Resistance.Add(new SpellResistanceRecord
                    {
                        TargetOid = Oid(pair.Key.Body),
                        Resisted = pair.Value.Resisted,
                        DamageReductionPercent = pair.Value.DamageReductionPercent,
                    });
                foreach (WorldObject obj in run.SummonedObjects)
                    if (obj) record.SpawnedObjects.Add(CaptureObject(obj, map, renderOrigin, pixelsPerUnit, Oid));
                records.Add(record);
            }
            return records;
        }

        /// <summary>Destroyed items are permanent absences, unlike unloaded graph members. Unity's
        /// deferred destruction can leave them truthy during a same-frame save; omit those references
        /// while retaining the invocation and its surviving targets, effects and callbacks.</summary>
        public static void RemoveDeletedReferences(ActiveSpellRecord record, Func<string, bool> isRemoved)
        {
            if (record == null || isRemoved == null) return;
            if (isRemoved(record.ParentObjectOid)) record.ParentObjectOid = null;
            if (isRemoved(record.AttackerOid)) record.AttackerOid = null;
            if (isRemoved(record.CasterOid)) record.CasterOid = null;
            if (isRemoved(record.TargetOid)) record.TargetOid = null;
            if (isRemoved(record.SourceItemOid) || isRemoved(record.SourceObjectOid))
            {
                record.SourceItemOid = null;
                record.SourceObjectOid = null;
                record.AnonymousSource = true;
            }
            record.TargetOids.RemoveAll(oid => isRemoved(oid));
            record.SavedTargetOids.RemoveAll(oid => isRemoved(oid));
            record.ObjectOids.RemoveAll(oid => isRemoved(oid));
            record.ReflectionChargedOids.RemoveAll(oid => isRemoved(oid));
            record.Effects.RemoveAll(binding => isRemoved(binding.TargetOid));
            record.Flags.RemoveAll(binding => isRemoved(binding.TargetOid));
            record.Traits.RemoveAll(binding => isRemoved(binding.TargetOid));
            record.Resistance.RemoveAll(binding => isRemoved(binding.TargetOid));
            record.SpawnedObjects.RemoveAll(obj => isRemoved(obj.Oid));
            foreach (SpellVisualRecord visual in record.Visuals)
            {
                if (isRemoved(visual.TargetOid)) visual.TargetOid = null;
                if (isRemoved(visual.SourceOid)) visual.SourceOid = null;
            }
        }

        /// <summary>Returns null without mutations if any referenced object is still unavailable.
        /// The world retries after streaming/follower restoration and restores its cleanup callbacks.</summary>
        public static MaintainedSpell RestoreRun(ActiveSpellRecord record, SpellMaintenance maintenance,
            Func<int, Spell> findSpell, Func<string, WorldObject> findObject, Vector2Int renderOrigin = default)
        {
            if (record == null || maintenance == null || findSpell == null || findObject == null) return null;
            foreach (MaintainedSpell existing in maintenance.Active) if (existing.Id == record.Id) return existing;
            Spell spell = findSpell(record.Spell);
            if (spell == null) return null;
            var objects = new Dictionary<string, WorldObject>();
            bool Resolve(string oid)
            {
                if (string.IsNullOrEmpty(oid) || objects.ContainsKey(oid)) return true;
                WorldObject obj = findObject(oid);
                if (!obj) return false;
                objects.Add(oid, obj);
                return true;
            }
            WorldObject Object(string oid) => !string.IsNullOrEmpty(oid) && objects.TryGetValue(oid, out WorldObject obj) ? obj : null;
            if (!Resolve(record.ParentObjectOid) || !Resolve(record.AttackerOid)) return null;
            if (!Resolve(record.CasterOid) || !Resolve(record.TargetOid) || !Resolve(record.SourceItemOid) || !Resolve(record.SourceObjectOid)) return null;
            foreach (string oid in record.TargetOids) if (!Resolve(oid)) return null;
            foreach (string oid in record.SavedTargetOids) if (!Resolve(oid)) return null;
            foreach (string oid in record.ObjectOids) if (!Resolve(oid)) return null;
            foreach (string oid in record.ReflectionChargedOids) if (!Resolve(oid)) return null;
            foreach (SpellEffectRecord effect in record.Effects) if (!Resolve(effect.TargetOid)) return null;
            foreach (SpellFlagRecord flag in record.Flags) if (!Resolve(flag.TargetOid)) return null;
            foreach (SpellTraitRecord trait in record.Traits) if (!Resolve(trait.TargetOid)) return null;
            foreach (SpellResistanceRecord resistance in record.Resistance) if (!Resolve(resistance.TargetOid)) return null;
            foreach (SpellObjectRecord obj in record.SpawnedObjects) if (!Resolve(obj.Oid)) return null;

            WorldObject caster = Object(record.CasterOid), target = Object(record.TargetOid);
            MaintainedSpell run = maintenance.Add(caster ? caster.EnsureCritter() : null,
                target ? target.EnsureCritter() : null, spell, Object(record.SourceItemOid), record.Id, record.Slot);
            if (run == null) return null;
            run.HudSlot = record.HudSlot ?? -1;
            run.ProjectileElapsed = record.ProjectileElapsed;
            run.ProjectileTicks = record.ProjectileTicks;
            if (record.ProjectileFromX is int fromX && record.ProjectileFromY is int fromY)
                run.ProjectileFrom = new Vector2Int(fromX, fromY) - renderOrigin;
            if (record.ProjectileToX is int toX && record.ProjectileToY is int toY)
                run.ProjectileTo = new Vector2Int(toX, toY) - renderOrigin;
            run.TargetObject = target;
            run.ParentObject = Object(record.ParentObjectOid);
            run.Attacker = Object(record.AttackerOid);
            run.SourceObject = record.AnonymousSource ? Object(record.SourceObjectOid) : Object(record.SourceObjectOid) ?? run.SourceObject;
            run.Reflected = record.Reflected;
            run.AnonymousSource = record.AnonymousSource;
            run.Ending = record.Ending;
            run.HadSuccessfulTarget = record.HadSuccessfulTarget;
            run.InterruptDelay = record.InterruptDelay;
            run.SourceAptitude = record.SourceAptitude ?? run.SourceAptitude;
            run.ParentAptitude = record.ParentAptitude ?? run.ParentAptitude;
            run.LastResourceCost = record.LastResourceCost;
            run.ItemTrigger = record.ItemTrigger;
            run.UpkeepResistance = record.UpkeepResistance;
            run.PendingBegin = record.PendingBegin;
            run.BeginCostPending = record.BeginCostPending;
            run.Free = record.Free;
            foreach (string oid in record.ReflectionChargedOids) run.ReflectionChargedTargets.Add(Object(oid));
            if (record.TargetX.HasValue && record.TargetY.HasValue)
                run.TargetTile = new Vector2Int(record.TargetX.Value - renderOrigin.x, record.TargetY.Value - renderOrigin.y);
            run.Timer = record.Timer;
            run.DurationInterval = record.DurationInterval;
            run.RemainingTriggers = record.RemainingTriggers;
            run.Stage = (SpellStage)record.Stage;
            run.AwaitingCallback = record.AwaitingCallback;
            run.Unresistable = record.Unresistable;
            foreach (string oid in record.TargetOids) maintenance.IncludeTarget(run, Object(oid)?.EnsureCritter());
            foreach (string oid in record.SavedTargetOids) run.SavedTargets.Add(Object(oid));
            foreach (string oid in record.ObjectOids) maintenance.IncludeObject(run, Object(oid));
            foreach (SpellObjectRecord obj in record.SpawnedObjects) run.SummonedObjects.Add(Object(obj.Oid));
            foreach (SpellTraitRecord trait in record.Traits)
                run.Traits.Add(new SpellTraitBinding { Target = Object(trait.TargetOid), Field = trait.Field, OriginalValue = trait.OriginalValue });
            foreach (SpellResistanceRecord resistance in record.Resistance)
            {
                WorldObject obj = Object(resistance.TargetOid);
                Critter critter = obj?.EnsureCritter();
                var outcome = new SpellResistOutcome
                { Resisted = resistance.Resisted, DamageReductionPercent = resistance.DamageReductionPercent };
                if (critter != null) run.Resistance[critter] = outcome;
                else if (obj) run.ObjectResistance[obj] = outcome;
            }
            foreach (SpellEffectRecord binding in record.Effects)
            {
                Critter critter = Object(binding.TargetOid)?.EnsureCritter();
                Effect effect = RestoreEffect(binding.Effect, findSpell);
                if (critter == null || effect == null) continue;
                effect.SpellInstanceId = run.Id;
                effect.Source = spell;
                int hpDamage = critter.Stats.HpDamage, fatigueDamage = critter.Stats.FatigueDamage;
                using (critter.Effects.Rebuilding()) critter.Effects.Add(effect);
                critter.Stats.HpDamage = hpDamage;
                critter.Stats.FatigueDamage = fatigueDamage;
                run.EffectBindings.Add(new SpellEffectBinding { Target = critter, Effect = effect });
                maintenance.IncludeTarget(run, critter);
            }
            // Flags can invoke world callbacks; all effect/trait ownership is installed first.
            run.Restoring = true;
            try
            {
                foreach (SpellFlagRecord flag in record.Flags)
                    Casting.SetObjectFlag(run, Object(flag.TargetOid), flag.Field, flag.Mask, true);
            }
            finally { run.Restoring = false; }
            return run;
        }

        public static ItemRecord CaptureItem(WorldObject item) => ItemSaveMapper.Capture(item);

        public static SpellObjectRecord CaptureObject(WorldObject obj, string map, Vector2Int origin, float pixelsPerUnit,
            Func<WorldObject, string> identify = null)
        {
            Vector2Int tile = obj.Type == ObjectType.Npc || obj.Type == ObjectType.Pc
                ? IsoProjection.WorldToTile(obj.transform.position, pixelsPerUnit) : obj.Tile;
            var record = new SpellObjectRecord
            {
                Oid = identify != null ? identify(obj) : obj.Oid,
                Map = map,
                ParentOid = obj.ParentOid,
                LeaderOid = obj.LeaderOid ?? "",
                CombatMemory = obj.Type == ObjectType.Npc ? obj.CombatMemory?.Clone() ?? new NpcCombatMemory() : null,
                FollowerOids = obj.FollowerOids != null ? new List<string>(obj.FollowerOids) : null,
                DisplayName = obj.DisplayName,
                Proto = obj.PrototypeNumber,
                Faction = obj.Type == ObjectType.Npc ? obj.Faction : (int?)null,
                BaseAlignment = obj.StatBase?.Length > 19 ? obj.StatBase[19] : (int?)null,
                Type = (int)obj.Type,
                GlobalX = tile.x + origin.x,
                GlobalY = tile.y + origin.y,
                InvLocation = obj.InvLocation,
                OriginalShapeArt = obj.OriginalShapeArt,
                LastFireTurn = obj.LastFireTurn,
                FireFrame = obj.FireFrame,
                ArtId = obj.ArtId,
                ObjectFlags = obj.ObjectFlags,
                SpellFlags = obj.SpellFlags,
                CritterFlags2 = obj.CritterFlags2,
                PortalFlags = obj.PortalFlags,
                ContainerFlags = obj.ContainerFlags,
                SceneryFlags = obj.SceneryFlags,
                TrapFlags = obj.TrapFlags,
                UseScript = obj.Type == ObjectType.Trap ? obj.UseScriptNum : (int?)null,
                UseScriptCounters = obj.Type == ObjectType.Trap ? obj.ScriptSlot((int)Arcanum.Formats.Script.Sap.Use).Counters : (uint?)null,
                UseScriptFlags = obj.Type == ObjectType.Trap ? obj.ScriptSlot((int)Arcanum.Formats.Script.Sap.Use).Flags : (uint?)null,
                RespawnAtMs = obj.RespawnAtMs,
                DecayAtMs = obj.DecayAtMs,
                ClonedFromOid = obj.ClonedFromOid,
                CritterFlags = obj.CritterFlags,
                NpcFlags = obj.NpcFlags,
                ItemFlags = obj.ItemFlags,
                ItemComplexity = obj.ItemComplexity,
                HpDamage = obj.Critter?.Stats.HpDamage ?? obj.HpDamage,
                FatigueDamage = obj.Critter?.Stats.FatigueDamage ?? 0,
                MagickPointsBase = obj.Critter?.MagickPointsBaseOverride,
                TechPointsBase = obj.Critter?.TechPointsBaseOverride,
                PoisonLevel = obj.Critter?.Stats.PoisonLevel ?? 0,
                PoisonDamageSeconds = obj.Critter?.Stats.PoisonDamageSeconds ?? -1f,
                PoisonRecoverySeconds = obj.Critter?.Stats.PoisonRecoverySeconds ?? -1f,
                ExperienceWorth = obj.ExperienceWorth,
                ExperiencePool = obj.ExperiencePool,
                Reaction = (obj.Critter as NpcCharacter)?.Reaction ?? obj.ReactionBase,
                Gold = (obj.Critter as NpcCharacter)?.Gold ?? 0,
                SpellMana = obj.SpellMana,
                ManaStore = obj.ManaStore,
                ManaRechargeDebt = obj.ManaRechargeDebt,
                ManaRechargeElapsed = obj.ManaRechargeElapsed,
                Dead = obj.IsDead,
                Follower = obj.IsFollower,
                Off = obj.Off,
                IsSummoned = obj.IsSummoned,
                ActiveEffects = CaptureEffects(obj.Critter),
                Status = CaptureStatus(obj.Critter),
            };
            if (obj.Inventory != null)
                foreach (WorldObject item in obj.Inventory)
                    if (item)
                    {
                        ItemRecord saved = CaptureItem(item);
                        if (identify != null) saved.Oid = identify(item);
                        record.Items.Add(saved);
                    }
            return record;
        }

        public static CritterStatusRecord CaptureStatus(Critter actor) => actor == null ? null : new CritterStatusRecord
        {
            EncumbranceRemaining = actor.Stats.EncumbranceDamageSeconds >= 0f ? actor.Stats.EncumbranceDamageSeconds : null,
            EncumbranceWaited = actor.Stats.EncumbranceDamageSeconds >= 0f ? actor.Stats.EncumbranceWaitedSeconds : null,
            RestingSinceMs = actor.Stats.RestingSinceMs >= 0 ? actor.Stats.RestingSinceMs : null,
            FatigueRecoveryRemaining = actor.Stats.FatigueRecoverySeconds >= 0f ? actor.Stats.FatigueRecoverySeconds : null,
            StunTime = actor.Status.StunTime,
            ProneTime = actor.Status.ProneTime,
            HeldDown = actor.Status.HeldDown,
            Blind = actor.Status.Blind,
            CrippledArm = actor.Status.CrippledArm,
            CrippledLeg = actor.Status.CrippledLeg,
            StunCycles = actor.Status.StunCycles,
            StunCycleSeconds = actor.Status.StunCycleSeconds,
            StunCycleRemaining = actor.Status.StunCycleRemaining,
        };

        public static void RestoreStatus(CritterStatusRecord saved, Critter actor)
        {
            if (saved == null || actor == null) return;
            actor.Stats.EncumbranceDamageSeconds = saved.EncumbranceRemaining ?? -1f;
            actor.Stats.EncumbranceWaitedSeconds = saved.EncumbranceWaited ?? 0f;
            actor.Stats.RestingSinceMs = saved.RestingSinceMs ?? -1;
            actor.Stats.FatigueRecoverySeconds = saved.FatigueRecoveryRemaining
                ?? (actor.Stats.FatigueDamage > 0 ? CritterStats.FatigueRecoveryInterval : -1f);
            actor.Status.StunTime = saved.StunTime;
            actor.Status.ProneTime = saved.ProneTime;
            actor.Status.HeldDown = saved.HeldDown;
            actor.Status.Blind = saved.Blind;
            actor.Status.CrippledArm = saved.CrippledArm;
            actor.Status.CrippledLeg = saved.CrippledLeg;
            actor.Status.StunCycles = saved.StunCycles;
            actor.Status.StunCycleSeconds = saved.StunCycleSeconds;
            actor.Status.StunCycleRemaining = saved.StunCycleRemaining;
        }

        private static bool HasEffect(Critter target, Effect effect)
        {
            foreach (Effect active in target.Effects.Active) if (active == effect) return true;
            return false;
        }

        private static int[] Copy(int[] source) => source != null ? (int[])source.Clone() : null;
        private static void AddOid(List<string> list, string oid)
        { if (!string.IsNullOrEmpty(oid) && !list.Contains(oid)) list.Add(oid); }
    }
}
