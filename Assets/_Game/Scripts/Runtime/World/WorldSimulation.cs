using System.Collections.Generic;
using Arcanum.Runtime.Character;
using Unity.Profiling;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The central simulation driver: ONE place that advances per-frame and periodic updates for every active
    /// critter, instead of each system running its own scattered loop. Per frame it ticks effect durations (so
    /// timed buffs/spells like <i>Strength of Earth</i> actually expire); on a fixed <see cref="HeartbeatInterval"/>
    /// it checks for strength changes. Fatigue, poison and heavy loads have individual deadlines.
    ///
    /// Critters register when they enter play (the player, party followers, combatants) and tick until removed.
    /// Object/AI heartbeat *scripts* also run here, via an <see cref="Every"/>-registered task (the demo's
    /// <c>TickObjectHeartbeats</c>) that keeps the engine's per-object <c>ai_timeevent</c> schedule. So one
    /// driver covers effect ticks, regen, and heartbeats. Engine analogue: the <c>timeevent</c> queue.
    /// </summary>
    public sealed class WorldSimulation : MonoBehaviour
    {
        [Tooltip("Seconds between strength checks for registered critters.")]
        public float HeartbeatInterval = 0.5f;

        // Previously armed events only. An upkeep debit during a jump starts at the new time.
        private readonly List<(Critter Actor, float Overdue)> _recoveries = new List<(Critter, float)>();

        private readonly List<Critter> _critters = new List<Critter>();
        private readonly List<Critter> _poisoned = new List<Critter>(); // dead of it in this step

        // Whatever throws here is reported and has had its turn: the creatures, tasks and delays after it still get theirs.
        private readonly FaultLog _faults = new FaultLog();
        private float _beatTimer;

        /// <summary>Maintained-spell upkeep (set at boot, see <c>Casting.Maintenance</c>) — ticked here so
        /// upkeep freezes with the rest of game time during turn-based combat.</summary>
        public SpellMaintenance Maintenance;

        // Recurring tasks fired on their own interval (e.g. the demo's object/AI heartbeat scan). The timing
        // manager owns the cadence; the task body keeps its own per-item schedule (ai_timeevent) inside.
        private struct Recurring { public float Interval; public float Accum; public System.Action Action; public ProfilerMarker Marker; }
        private readonly List<Recurring> _tasks = new List<Recurring>();

        public IReadOnlyList<Critter> Active => _critters;

        /// <summary>When this returns true the real-time driver is frozen (no fatigue regen / effect ticks /
        /// heartbeats). Set by the world to pause during turn-based combat, where game time advances per turn,
        /// not per wall-clock frame. <see cref="Step"/> stays callable directly (e.g. to advance one turn).</summary>
        public System.Func<bool> IsPaused;
        public System.Action<Critter> OnPoisonDeath;

        /// <summary>A registered critter's lasting strength (<see cref="CritterStats.LastingStrength"/>) is no
        /// longer what its load was last weighed against; the second value is the effective strength it would
        /// have now without the change. The engine re-weighs the load wherever the base strength or an effect
        /// changes (stat.c:720, effect.c:517, :709); here the slow update notices.</summary>
        public System.Action<Critter, int> OnStrengthChanged;

        internal IReadOnlyList<Critter> Critters => _critters;

        public void Register(Critter c) { if (c != null && !_critters.Contains(c)) _critters.Add(c); }
        public void Unregister(Critter c) { if (c != null) _critters.Remove(c); }

        /// <summary>A registration that can never tick again: the critter is gone, or its body has been
        /// destroyed (sector streamed out, map torn down). A body-LESS critter is legitimate (a critter
        /// registered before it is embodied), so only a reference that WAS a body and is now destroyed
        /// counts — hence the <see cref="object.ReferenceEquals"/> guard rather than a plain truth test.</summary>
        private static bool IsStale(Critter c) => c == null || (!ReferenceEquals(c.Body, null) && !c.Body);

        /// <summary>Register a recurring task fired every <paramref name="interval"/> seconds. Used to fold
        /// separate update loops (object/AI heartbeats, …) into this one driver while keeping their logic — and
        /// their own per-item timing — at the call site.</summary>
        public void Every(float interval, System.Action action)
        {
            if (action != null && interval > 0f)
                _tasks.Add(new Recurring
                {
                    Interval = interval,
                    Accum = 0f,
                    Action = action,
                    Marker = new ProfilerMarker("Arcanum.Sector." + action.Method.Name),
                });
        }

        // One-shot delays on SIM time (frozen with the rest of game time in turn-based combat) — summon
        // despawns and other timed world events; a wall-clock coroutine would keep running through a fight.
        private struct Delayed { public float Remaining; public System.Action Action; }
        private readonly List<Delayed> _delays = new List<Delayed>();

        /// <summary>Run <paramref name="action"/> once after <paramref name="seconds"/> of UNPAUSED sim time
        /// (the same clock effect durations tick on).</summary>
        public void Delay(float seconds, System.Action action)
        {
            if (action != null)
                _delays.Add(new Delayed { Remaining = seconds > 0f ? seconds : 0f, Action = action });
        }

        private void Update()
        {
            if (IsPaused != null && IsPaused()) return; // frozen during turn-based combat
            Step(Mathf.Min(Time.deltaTime, TimeOfDay.MaxFrameSeconds)); // the same cap as the clock's
        }

        /// <summary>Advance the simulation by <paramref name="dt"/> seconds: tick effect durations every call,
        /// run the heartbeat on its interval (catching up if the frame was long). Public so it's unit-testable.</summary>
        public void Step(float dt) => Step(dt, combatRound: false);

        // timeevent_inc_datetime adds 1000 ms per round. Real-time simulation uses 8 game seconds
        // per real second. Per-actor stun goals already advance when their subturn is skipped.
        internal void StepCombatRound() => Step(0.125f, combatRound: true);

        private static readonly ProfilerMarker SimulationMarker = new ProfilerMarker("Arcanum.Sector.Simulation");

        private void Step(float dt, bool combatRound)
        {
            using var sample = SimulationMarker.Auto();
            if (dt <= 0f) return;

            // Per-frame: advance effect durations so timed buffs/spells expire smoothly — and drop stale
            // registrations while we're walking the list. Without this the list only ever grew: every NPC
            // that turned hostile or panicked registered here and nothing but Party.MemberLeft removed one,
            // so each dead/streamed-out critter stayed pinned (with its body, inventory and effects) and
            // kept costing a tick every frame. Reverse-iterate so the swap-remove is safe.
            for (int i = _critters.Count - 1; i >= 0; i--)
            {
                Critter c = _critters[i];
                if (IsStale(c))
                {
                    _critters[i] = _critters[_critters.Count - 1];
                    _critters.RemoveAt(_critters.Count - 1);
                    continue;
                }
                try
                {
                    TickCritter(c, dt, combatRound);
                }
                catch (System.Exception e)
                {
                    _faults.Report($"The timers of {NameOf(c)} failed", e, c.Body);
                }
            }

            FinishPoisoned();
            AdvanceMagick(dt, false);
            SpellResources.Tick(dt);

            // Heartbeat: slow periodic updates (cap catch-up so a long pause can't freeze in this loop).
            _beatTimer += dt;
            int guard = 0;
            while (_beatTimer >= HeartbeatInterval && guard++ < 8)
            {
                _beatTimer -= HeartbeatInterval;
                Heartbeat();
            }

            // Registered recurring tasks (object/AI heartbeats, …) on their own intervals.
            for (int i = 0; i < _tasks.Count; i++)
            {
                Recurring t = _tasks[i];
                t.Accum += dt;
                int due = 0;
                for (; t.Accum >= t.Interval && due < 8; due++) t.Accum -= t.Interval;
                _tasks[i] = t;
                for (; due > 0; due--) RunTask(t);
            }

            // One-shot delays (reverse-iterate: an expired action may Delay() new ones).
            for (int i = _delays.Count - 1; i >= 0; i--)
            {
                Delayed d = _delays[i];
                d.Remaining -= dt;
                if (d.Remaining > 0f) { _delays[i] = d; continue; }
                _delays.RemoveAt(i);
                try
                {
                    d.Action();
                }
                catch (System.Exception e)
                {
                    _faults.Report($"The delayed {NameOf(d.Action)} failed", e, this);
                }
            }
        }

        private void RunTask(Recurring task)
        {
            try
            {
                using (task.Marker.Auto()) task.Action();
            }
            catch (System.Exception e)
            {
                _faults.Report($"The task {NameOf(task.Action)} failed", e, this);
            }
        }

        private static string NameOf(System.Action action) => $"{action.Method.DeclaringType?.Name}.{action.Method.Name}";

        private static string NameOf(Critter critter) => critter.Body ? $"'{critter.Body.DisplayName}' ({critter.Body.Oid})" : critter.GetType().Name;

        private void TickCritter(Critter c, float dt, bool combatRound)
        {
            AdvanceFatigueTimer(c, dt * TimeOfDay.GameSecondsPerRealSecond);
            c.Effects?.Tick(dt);
            if (!combatRound && c.Status.TickSpellStun(dt) && c.Body) c.Body.CritterFlags &= ~0x20;
            if (c.Stats.PoisonLevel > 0 || c.Stats.PoisonDamageSeconds >= 0f || c.Stats.PoisonRecoverySeconds >= 0f)
            {
                bool wasAlive = c.Stats.Hp > 0 && (!c.Body || !c.Body.IsDead);
                PoisonEffects.Tick(c, dt * 8f); // Native timeevents run in game time (8 game seconds per real second).
                if (wasAlive && c.Stats.Hp <= 0) _poisoned.Add(c);
            }
            if (c.Stats.EncumbranceDamageSeconds >= 0f) Encumbrance.Tick(c, dt * 8f); // a game-time event as well
        }

        // Maintained spells: upkeep timers (fatigue drain per period; ends spells the caster can't afford), with the
        // recoveries that fall between them.
        private void AdvanceMagick(float seconds, bool jumped)
        {
            try
            {
                AdvanceSpellsAndRecovery(seconds, jumped);
            }
            catch (System.Exception e)
            {
                _faults.Report("The upkeep of spells failed", e, this);
            }
        }

        private void AdvanceFatigueTimer(Critter actor, float gameSeconds)
        {
            CritterStats stats = actor.Stats;
            if (stats.FatigueRecoverySeconds < 0f) return;
            float remaining = stats.FatigueRecoverySeconds - gameSeconds;
            stats.FatigueRecoverySeconds = Mathf.Max(0f, remaining);
            if (remaining <= 0f) _recoveries.Add((actor, -remaining));
        }

        private void AdvanceSpellsAndRecovery(float seconds, bool jumped)
        {
            if (_recoveries.Count == 0)
            {
                Maintenance?.Advance(seconds, jumped);
                return;
            }

            // A jump can cross both deadlines. Dispatch the older event first. At equal
            // deadlines the upkeep scheduled after the initial debit precedes recovery.
            if (_recoveries.Count > 1) _recoveries.Sort((a, b) => a.Overdue.CompareTo(b.Overdue));
            try
            {
                Maintenance?.Advance(seconds, jumped, RecoverBefore);
            }
            finally
            {
                RecoverBefore(-1f);
            }
        }

        private void RecoverBefore(float overdueGameSeconds)
        {
            while (_recoveries.Count != 0)
            {
                int last = _recoveries.Count - 1;
                (Critter actor, float overdue) = _recoveries[last];
                if (overdue <= overdueGameSeconds) break;
                _recoveries.RemoveAt(last);
                CritterStats stats = actor.Stats;
                stats.FatigueRecoverySeconds = -1f;
                if (IsStale(actor) || stats.Hp <= 0 || (actor.Body && actor.Body.IsDead) || stats.FatigueDamage <= 0) continue;

                // critter_fatigue_timeevent_process scales a single late event by elapsed
                // periods. Writing the damage arms a fresh event only if damage remains.
                int periods = 1 + (int)(overdue / CritterStats.FatigueRecoveryInterval);
                stats.FatigueDamage -= DerivedStats.HealRate(actor) * periods;
            }
        }

        /// <summary>The game clock jumped by <paramref name="gameSeconds"/> (an hour slept or waited).
        /// The engine's time events that were due meanwhile fire once each: a critter with fatigue damage
        /// recovers the heal rate times a tenth of the eighth of the seconds (0x45E610 — about 45 times
        /// the rate for an hour), and poison deals one tick of damage and one of recovery.</summary>
        public void ClockJumped(int gameSeconds)
        {
            if (gameSeconds <= 0) return;
            foreach (Critter actor in _critters)
                if (!IsStale(actor)) AdvanceFatigueTimer(actor, gameSeconds);
            float seconds = gameSeconds / TimeOfDay.GameSecondsPerRealSecond;
            SpellResources.Tick(seconds);
            AdvanceMagick(seconds, true);
            for (int i = 0; i < _critters.Count; i++)
            {
                Critter c = _critters[i];
                if (IsStale(c) || (c.Body && c.Body.IsDead)) continue;
                try
                {
                    bool wasAlive = c.Stats.Hp > 0;
                    PoisonEffects.FireOverdue(c);
                    if (wasAlive && c.Stats.Hp <= 0) _poisoned.Add(c);
                    Encumbrance.Tick(c, gameSeconds);
                }
                catch (System.Exception e)
                {
                    _faults.Report($"The timers of {NameOf(c)} failed", e, c.Body);
                }
            }
            FinishPoisoned();
        }

        // A death takes the creature off the list, and its script may put others on it: not while the list is gone through.
        private void FinishPoisoned()
        {
            while (_poisoned.Count > 0)
            {
                Critter dead = _poisoned[_poisoned.Count - 1];
                _poisoned.RemoveAt(_poisoned.Count - 1);
                try
                {
                    OnPoisonDeath?.Invoke(dead);
                }
                catch (System.Exception e)
                {
                    _faults.Report($"The death of {NameOf(dead)} failed", e, dead.Body);
                }
            }
        }

        private void Heartbeat()
        {
            for (int i = 0; i < _critters.Count; i++)
            {
                Critter c = _critters[i];
                if (c == null || (c.Body && c.Body.IsDead)) continue;
                try
                {
                    WeighLoad(c);
                }
                catch (System.Exception e)
                {
                    _faults.Report($"The load of {NameOf(c)} could not be weighed", e, c.Body);
                }
            }
        }

        private void WeighLoad(Critter c)
        {
            int strength = c.Stats.LastingStrength, weighed = c.Stats.WeighedStrength;
            if (strength == weighed) return;
            c.Stats.WeighedStrength = strength;
            if (weighed >= 0) OnStrengthChanged?.Invoke(c, c.Stats.Effective(Stat.Strength) + weighed - strength);
            // Old saves may have the load but no timer. Arm never restarts a restored tick.
            else if (c.Body && c.Effects.Count(Encumbrance.EffectId) >= Encumbrance.Significant)
                Encumbrance.Arm(c.Stats, Encumbrance.Level(c.Body, c));
        }
    }
}
