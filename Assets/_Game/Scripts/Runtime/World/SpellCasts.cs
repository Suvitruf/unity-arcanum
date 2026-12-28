using System;
using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Magick;
using Arcanum.Runtime.Art;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The way of a spell from the order to its effect: the queue of a caster, the clip of the hands
    /// (<c>AG_ATTEMPT_SPELL</c>) and the missile (<c>AG_SHOOT_SPELL</c>). What the spell then does is not its business.
    /// </summary>
    public sealed class SpellCasts
    {
        private sealed class CastAttempt
        {
            public MaintainedSpell Run;
            public SpellVfx Visual;
            public Action Stop;
            public bool Released;
        }

        private readonly ISpellWorld _world;
        private readonly SpellTargets _targets;
        private readonly SpellPictures _pictures;
        private readonly SpellLook _look;
        private readonly SpellEffects _effects;
        private readonly SpellVfxPlayer _vfx;
        private readonly ArtCache _art;

        // An ordinary throw permits four additional subgoals only in real time (0x455C30).
        // The casting clip owns the goal through its last frame, independently of any projectile or effect.
        private readonly Dictionary<Critter, int> _goals = new Dictionary<Critter, int>();
        private readonly Dictionary<Critter, Queue<Action>> _waiting = new Dictionary<Critter, Queue<Action>>();
        private readonly Dictionary<Critter, CastAttempt> _attempts = new Dictionary<Critter, CastAttempt>();

        internal SpellCasts(ISpellWorld world, SpellTargets targets, SpellPictures pictures, SpellLook look, SpellEffects effects,
            SpellVfxPlayer vfx, ArtCache art)
        {
            _world = world;
            _targets = targets;
            _pictures = pictures;
            _look = look;
            _effects = effects;
            _vfx = vfx;
            _art = art;
        }

        // ---- the queue of a caster ----

        public bool IsCasting(Critter caster) => caster != null && _goals.ContainsKey(caster);

        /// <summary>Casts at once, or as soon as the caster has done with what came before. Refuses when too much waits.</summary>
        public CastOutcome Order(Critter caster, Func<CastOutcome> cast)
        {
            if (!Push(caster)) return new CastOutcome { Result = CastResult.Disallowed };
            if (_goals[caster] > 1)
            {
                if (!_waiting.TryGetValue(caster, out Queue<Action> queue))
                    _waiting[caster] = queue = new Queue<Action>();
                queue.Enqueue(() => Start());
                return new CastOutcome { Result = CastResult.Ok };
            }
            return Start();

            CastOutcome Start()
            {
                try
                {
                    return cast();
                }
                finally
                {
                    if (!_attempts.ContainsKey(caster)) Finish(caster);
                }
            }
        }

        internal bool Push(Critter caster)
        {
            _goals.TryGetValue(caster, out int occupied);
            if (occupied > 0 && (_world.Combat.TurnBasedActive || occupied > 4)) return false;
            _goals[caster] = occupied + 1;
            return true;
        }

        internal void Pop(Critter caster)
        {
            if (_goals[caster] == 1) _goals.Remove(caster);
            else _goals[caster]--;
        }

        private void Finish(Critter caster, bool interrupted = false)
        {
            if (!IsCasting(caster)) return;
            Pop(caster);
            if (interrupted || !caster.Body || caster.Body.IsDead || CombatStats.IsUnconscious(caster))
            {
                _goals.Remove(caster);
                _waiting.Remove(caster);
                return;
            }
            if (!_waiting.TryGetValue(caster, out Queue<Action> queue)) return;
            Action next = queue.Dequeue();
            if (queue.Count == 0) _waiting.Remove(caster);
            next();
        }

        /// <summary>Stops the hands of everybody. A spell that had not left them is lost.</summary>
        internal void Clear()
        {
            _waiting.Clear();
            _goals.Clear();
            foreach (CastAttempt attempt in new List<CastAttempt>(_attempts.Values))
            {
                attempt.Stop?.Invoke();
                if (!attempt.Released) Casting.Maintenance?.End(attempt.Run);
            }
            _attempts.Clear();
        }

        // ---- the hands and the missile ----

        /// <summary>Shows the spell on its way.</summary>
        /// <returns>True when a clip or a missile is under way and will let the spell begin.</returns>
        internal bool Begin(MaintainedSpell run)
        {
            if (run == null || !run.Parent) return false;
            if (run.WorldAction && run.ItemTrigger == 0 && Attempt(run, 0f)) return true;
            _pictures.Play(run, SpellFxType.Casting, run.Parent, null, false);
            return Launch(run, false);
        }

        // AG_ATTEMPT_SPELL releases at the casting art's action frame. The actor remains
        // occupied through the last frame even if the invocation finishes immediately.
        private bool Attempt(MaintainedSpell run, float elapsed)
        {
            Critter caster = run.Caster;
            WorldObject source = run.Parent;
            SpellFx fx = run.Spell.CastingFx;
            if (!source || _vfx == null || fx == null || !IsCasting(caster) || _attempts.ContainsKey(caster)) return false;
            (Sprite[] frames, float fps) = FramesOf(fx.ArtPath, fx.Palette);
            if (frames == null || frames.Length == 0 || fps <= 0) return false;
            int actionFrame = _art.File(fx.ArtPath).ActionFrame;
            (Sprite[] back, float backFps) = FramesOf(fx.BackArtPath, fx.Palette);
            var attempt = new CastAttempt { Run = run };
            _attempts.Add(caster, attempt);
            run.OnEnded += Interrupt;
            attempt.Stop = _vfx.PlayFx(source.transform.position, SpellVfxPlayer.CollegeColor(run.Spell.College),
                fx, frames, fps, back, backFps, source.transform, playSound: false,
                onFinished: Complete, onFrame: frame => { if (frame == actionFrame) Release(); },
                elapsed: elapsed, onStarted: visual => attempt.Visual = visual);
            if (actionFrame == 0) Release();
            return true;

            void Interrupt()
            {
                attempt.Stop?.Invoke();
                _attempts.Remove(caster);
                Finish(caster, interrupted: true);
            }

            void Release()
            {
                if (attempt.Released || run.Ended || !run.PendingBegin) return;
                if (!source || !caster.Body || caster.Body.IsDead || CombatStats.IsUnconscious(caster) || run.InterruptDelay > 0)
                {
                    Casting.Maintenance.End(run);
                    return;
                }
                attempt.Released = true;
                run.OnEnded -= Interrupt;
                if (!Launch(run, false)) Casting.ResumeBegin(run);
            }

            void Complete()
            {
                Release();
                if (_attempts.TryGetValue(caster, out CastAttempt current) && current == attempt)
                {
                    _attempts.Remove(caster);
                    Finish(caster);
                }
            }
        }

        private bool Launch(MaintainedSpell run, bool restoring)
        {
            WorldObject source = run.Parent;
            if (!source) return false;
            if (!restoring) _pictures.Play(run, SpellFxType.SecondaryCasting, source, null, false);
            SpellFx projectile = run.Spell.ProjectileFx;
            if (projectile == null || _vfx == null) return false;
            Vector2Int from = run.ProjectileFrom ?? _world.LiveTileOf(source);
            Vector2Int to = run.ProjectileTo ?? (run.TargetObject ? _world.LiveTileOf(run.TargetObject) : run.TargetTile ?? from);
            if (run.ProjectileTicks <= 0 && from == to) return false;
            int direction = MissileArt.Direction(to.x - from.x, to.y - from.y);
            (Sprite[] frames, float fps) = FramesOf(projectile.FlightArtPaths?[MissileArt.Part(direction)], projectile.Palette,
                MissileArt.Rotation(direction));
            Fly(!restoring);
            return true;

            void Fly(bool playSound)
            {
                int samples = SpellVfx.SpellFlightSamples(to - from);
                if (run.ProjectileTicks <= 0)
                {
                    if (samples < 0)
                    {
                        Drop();
                        return;
                    }
                    run.ProjectileTicks = SpellVfx.SpellFlightTicks(to - from, projectile.ProjectileSpeed);
                    run.ProjectileFrom = from;
                    run.ProjectileTo = to;
                }
                float duration = SpellVfx.SpellFlightDuration(run.ProjectileTicks, fps);
                Action stop = null;
                stop = _vfx.ProjectileFx(IsoProjection.TileToWorld(from.x, from.y, ArcanumSectorDemo.PixelsPerUnit),
                    IsoProjection.TileToWorld(to.x, to.y, ArcanumSectorDemo.PixelsPerUnit), SpellVfxPlayer.CollegeColor(run.Spell.College),
                    projectile, frames, fps, samples, duration, run.ProjectileElapsed, fraction => run.ProjectileElapsed = fraction * duration,
                    _world.PutMissile, () => { run.OnEnded -= Leave; Arrive(); }, playSound);
                run.OnEnded += Leave;

                // A spell that ends on the way, as by the death of its target, leaves its missile flying to nothing.
                // Only together with the map the missile goes as well.
                void Leave()
                {
                    if (run.ForcedEnd) stop();
                }
            }

            // AG_SHOOT_SPELL (0x5A8DD0): a missile whose target has left the tile flies after it, with the same picture.
            void Arrive()
            {
                from = to;
                if (run.TargetObject) to = _world.LiveTileOf(run.TargetObject);
                run.ProjectileTicks = 0;
                run.ProjectileElapsed = 0f;
                run.ProjectileFrom = run.ProjectileTo = null;
                if (from != to) Fly(false);
                else if (_targets.StillFits(run)) Casting.ResumeBegin(run);
                else Drop();
            }

            // Without a path or a target that fits, BEGIN never comes, nor does the bill.
            void Drop()
            {
                run.BeginCostPending = false;
                Casting.Maintenance?.End(run);
            }
        }

        // ---- in a save ----

        /// <summary>Writes down how far the hands and the pictures of a spell are.</summary>
        internal void Capture(MaintainedSpell run, ActiveSpellRecord record)
        {
            if (run.PendingBegin && run.Caster != null && _attempts.TryGetValue(run.Caster, out CastAttempt attempt)
                && attempt.Run == run && !attempt.Released && attempt.Visual)
                record.CastElapsed = attempt.Visual.Elapsed;
            _pictures.Capture(run, record.Visuals);
        }

        /// <summary>Goes on with a spell of a save, from where it was.</summary>
        internal void Restore(MaintainedSpell run, ActiveSpellRecord record)
        {
            foreach (SpellTraitRecord trait in record.Traits)
                if (trait.Field == "art_num" && trait.AppliedValue.HasValue)
                    _look.ApplyShape(_world.Find(trait.TargetOid), unchecked((uint)trait.AppliedValue.Value));
            bool wasRestoring = run.Restoring;
            run.Restoring = true;
            foreach (SpellFlagBinding flag in run.OwnedFlags)
                _effects.FlagChanged(run, flag.Target, flag.Field, flag.Mask, true);
            run.Restoring = wasRestoring;
            if (run.PendingBegin)
            {
                if (record.CastElapsed.HasValue && run.Caster != null && !IsCasting(run.Caster) && Push(run.Caster))
                {
                    if (Attempt(run, record.CastElapsed.Value)) return;
                    Pop(run.Caster);
                }
                if (!Launch(run, restoring: !record.CastElapsed.HasValue)) Casting.ResumeBegin(run);
                return;
            }
            if (record.Visuals.Count > 0)
                foreach (SpellVisualRecord visual in record.Visuals)
                {
                    WorldObject target = visual.TargetOid == _world.Player?.Oid ? _world.Player : _world.Map.State?.ByOid(visual.TargetOid);
                    _pictures.Play(run, visual.Slot, target, visual.Play, false, restoring: true, savedVisual: visual);
                }
            else if (run.AwaitingCallback) _world.Simulation?.Delay(0, () => Casting.Callback(run, run.Ending));
        }

        private (Sprite[] Frames, float Fps) FramesOf(string path, int palette, int rotation = 0)
            => _art != null ? _art.Effect(path, palette, rotation) : (null, 0f);
    }
}
