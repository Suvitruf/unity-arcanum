using System;
using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Magick;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>One eye-candy goal and up to seven subgoals (anim_subgoal_add_func).
    /// New ordinary goals run independently. Stack appends to the last submitted chain.</summary>
    internal sealed class SpellFxGoals
    {
        private sealed class Goal
        {
            public Func<Action, Action> Start;
            public Action Stop;
            public Action Finished;
        }

        private List<Goal> _last;

        public Action Submit(bool stack, Func<Action, Action> start, Action finished)
        {
            if (!stack || _last == null || _last.Count == 0) _last = new List<Goal>();
            List<Goal> chain = _last;
            if (chain.Count >= 8) return null;
            var goal = new Goal { Start = start, Finished = finished };
            chain.Add(goal);
            if (chain.Count == 1) Begin(chain, goal);
            return () => Retire(chain, goal, true);
        }

        private static void Begin(List<Goal> chain, Goal goal)
        {
            goal.Stop = goal.Start(() => Retire(chain, goal, false));
            goal.Start = null;
        }

        private static void Retire(List<Goal> chain, Goal goal, bool cancel)
        {
            int index = chain.IndexOf(goal);
            if (index < 0) return;
            chain.RemoveAt(index);
            if (cancel) goal.Stop?.Invoke();
            if (index == 0 && chain.Count > 0) Begin(chain, chain[0]);
            if (!cancel) goal.Finished?.Invoke();
        }
    }

    /// <summary>
    /// Plays spell visuals by renting <see cref="SpellVfx"/> objects from a pool — no <c>Instantiate</c>/<c>Destroy</c> per cast. A missile
    /// flies from tile to tile; a flash pulses in place (self buffs, heals). The
    /// pool lease (<see cref="Pooled{T}"/>) returns the object when the effect's done-callback fires.
    /// </summary>
    public sealed class SpellVfxPlayer
    {
        private readonly IObjectPool<SpellVfx> _pool;
        private readonly Audio.AudioService _audio;
        private readonly List<(Transform anchor, SpellFx effect)> _overlays = new List<(Transform, SpellFx)>();
        private readonly SpellFxGoals _goals = new SpellFxGoals();
        private readonly List<(SpellVfx source, SpellFx effect)> _lights = new List<(SpellVfx, SpellFx)>();
        internal IReadOnlyList<(SpellVfx source, SpellFx effect)> Lights => _lights;
        internal int LightRevision { get; private set; }

        // animfx_add scans seven entries per layer. Its duplicate limit is checked
        // against the pre-existing overlays, before the new overlay occupies a slot.
        internal bool CanAddHit(Transform anchor, SpellFx effect, int limit)
        {
            int fore = 0, back = 0, sameFore = 0, sameBack = 0;
            foreach ((Transform host, SpellFx active) in _overlays)
            {
                if (host != anchor) continue;
                bool same = active.ArtNumber == effect.ArtNumber;
                if (active.Layer == SpellFxLayer.Foreground || active.Layer == SpellFxLayer.ForegroundAndBackground)
                {
                    fore++;
                    if (same) sameFore++;
                }
                if (active.Layer == SpellFxLayer.Background || active.Layer == SpellFxLayer.ForegroundAndBackground)
                {
                    back++;
                    if (same) sameBack++;
                }
            }
            if ((effect.Layer == SpellFxLayer.Foreground || effect.Layer == SpellFxLayer.ForegroundAndBackground)
                && (fore >= 7 || (limit > 0 && sameFore > limit))) return false;
            if ((effect.Layer == SpellFxLayer.Background || effect.Layer == SpellFxLayer.ForegroundAndBackground)
                && (back >= 7 || (limit > 0 && sameBack > limit))) return false;
            return true;
        }

        private void RegisterLight(SpellVfx source, SpellFx effect)
        {
            if (effect == null || effect.LightArtNumber < 0) return;
            _lights.Add((source, effect));
            LightRevision++;
        }

        private void RemoveLight(SpellVfx source, SpellFx effect)
        {
            if (effect != null && effect.LightArtNumber >= 0 && _lights.Remove((source, effect))) LightRevision++;
        }

        public SpellVfxPlayer(IObjectPool<SpellVfx> pool, Audio.AudioService audio = null)
        {
            _pool = pool;
            _audio = audio;
        }

        /// <summary>Plays a complete eye-candy slot, including its authored second layer, light, and
        /// sound. The returned stop action is idempotent and cannot stop a later pool renter.</summary>
        public Action PlayFx(Vector3 at, Color color, SpellFx fx, Sprite[] frames, float fps,
            Sprite[] backFrames = null, float backFps = 0f, Transform follow = null, bool loop = false,
            bool playSound = true, Action onFinished = null, bool reverse = false,
            bool randomStart = false, Action<int> onFrame = null, float elapsed = 0f, Action<SpellVfx> onStarted = null,
            bool stack = false)
        {
            if (fx == null) return () => { };
            bool anchored = follow;
            return _goals.Submit(stack, done =>
            {
                if (anchored && !follow) { done(); return null; }
                return StartFx(at, color, fx, frames, fps, backFrames, backFps, follow, loop, playSound,
                    done, reverse, randomStart, onFrame, elapsed, onStarted);
            }, onFinished);
        }

        private Action StartFx(Vector3 at, Color color, SpellFx fx, Sprite[] frames, float fps,
            Sprite[] backFrames, float backFps, Transform follow, bool loop, bool playSound,
            Action onFinished, bool reverse, bool randomStart, Action<int> onFrame,
            float elapsed, Action<SpellVfx> onStarted)
        {
            if (playSound) Sound(fx, follow ? follow.position : at, reverse);
            bool attached = follow && fx.ArtNumber >= 0;
            if (attached) _overlays.Add((follow, fx));
            Pooled<SpellVfx> lease = _pool.Rent();
            SpellVfx vfx = lease.Value;
            bool returned = false;
            bool cancelled = false;
            void Release()
            {
                if (returned) return;
                returned = true;
                RemoveLight(vfx, fx);
                if (attached) _overlays.Remove((follow, fx));
                lease.Dispose();
                if (!cancelled) onFinished?.Invoke();
            }
            if (loop) vfx.PlayLoop(follow, color, frames, fps, Release);
            else vfx.PlayFlash(at, color, frames, fps, Release, follow);
            if (loop && !follow) vfx.transform.position = at;
            vfx.Configure(fx, backFrames, backFps, follow, reverse, randomStart, onFrame, elapsed);
            RegisterLight(vfx, fx);
            onStarted?.Invoke(vfx);
            return () => { if (!returned) { cancelled = true; vfx.Stop(); } };
        }

        /// <summary>Authored projectile slot. The caller dispatches destination/secondary/damage slots
        /// on arrival instead of folding them into an anonymous impact flash.</summary>
        public Action ProjectileFx(Vector3 from, Vector3 to, Color color, SpellFx fx, Sprite[] frames, float fps, int samples,
            float duration, float elapsed, Action<float> onProgress, Action<SpriteRenderer, Vector3> put, Action onArrive, bool playSound)
        {
            if (playSound) Sound(fx, from);
            Pooled<SpellVfx> lease = _pool.Rent();
            SpellVfx vfx = lease.Value;
            bool returned = false;
            void Release()
            {
                if (returned) return;
                returned = true;
                RemoveLight(vfx, fx);
                lease.Dispose();
            }
            vfx.PlayProjectile(from, to, color, frames, fps, () => { Release(); onArrive?.Invoke(); },
                duration, samples, fx.ProjectileSpeed, onProgress, put);
            vfx.Configure(fx, null, 0f, null, elapsed: elapsed);
            RegisterLight(vfx, fx);
            return () => { if (!returned) { vfx.Recycle(); Release(); } }; // cancelled missiles do not impact
        }

        private void Sound(SpellFx fx, Vector3 at, bool reverse = false)
        {
            if (fx.Sound >= 0 && _audio)
                _audio.PlayAt(SpellEyeCandyResolver.PlaybackSound(fx.Sound, reverse, id => _audio.Bank?.Clip(id)), at);
        }

        /// <summary>A looping overlay attached to <paramref name="follow"/> — a maintained spell's
        /// <c>anim_forever</c> eye-candy. Returns the STOP action; call it when the spell ends (the pool lease
        /// returns then). Safe to call once only.</summary>
        public System.Action Attach(Transform follow, Color color, Sprite[] frames, float fps)
        {
            Pooled<SpellVfx> p = _pool.Rent();
            SpellVfx v = p.Value;
            bool returned = false;
            v.PlayLoop(follow, color, frames, fps, () => { if (!returned) { returned = true; p.Dispose(); } });
            return () => { if (!returned) v.StopLoop(); };
        }

        /// <summary>The missile of a weapon, a throw or a trap (<see cref="SpellVfx.PlayMissile"/>).</summary>
        public void Missile(Sprite[] frames, Material material, int stride, Func<SpriteRenderer, int, bool> fly, Action onArrive)
        {
            Pooled<SpellVfx> lease = _pool.Rent();
            lease.Value.PlayMissile(frames, material, stride, fly, () => { lease.Dispose(); onArrive?.Invoke(); });
        }

        /// <summary>A flash at a point (cast / buff / heal / impact) — animated <paramref name="frames"/> art if
        /// supplied, else a procedural grow-and-fade burst.</summary>
        public void Flash(Vector3 at, Color color, Sprite[] frames, float fps, Transform follow = null)
        {
            Pooled<SpellVfx> p = _pool.Rent();
            p.Value.PlayFlash(at, color, frames, fps, () => p.Dispose(), follow);
        }

        /// <summary>A representative colour per magick college (placeholder until real eye-candy art).</summary>
        public static Color CollegeColor(MagickCollege c)
        {
            switch (c)
            {
                case MagickCollege.Fire: return new Color(1f, 0.5f, 0.15f);
                case MagickCollege.Water: return new Color(0.4f, 0.7f, 1f);
                case MagickCollege.Air: return new Color(0.85f, 0.95f, 1f);
                case MagickCollege.Earth: return new Color(0.6f, 0.85f, 0.4f);
                case MagickCollege.Force: return new Color(1f, 0.9f, 0.3f);
                case MagickCollege.Mental: return new Color(0.9f, 0.4f, 0.85f);
                case MagickCollege.NecromanticBlack: return new Color(0.7f, 0.3f, 0.9f);
                case MagickCollege.NecromanticWhite: return new Color(1f, 0.95f, 0.7f);
                default: return new Color(0.7f, 0.8f, 1f);
            }
        }
    }
}
