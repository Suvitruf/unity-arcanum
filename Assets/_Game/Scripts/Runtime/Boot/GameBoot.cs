using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Arcanum.Runtime.Boot
{
    /// <summary>
    /// Global boot state + coordinator. Runs every registered <see cref="IGameSystem"/>'s async init (parallel
    /// within a phase, phases in ascending order), tracks each one's <see cref="SystemStatus"/> and progress,
    /// and raises <see cref="Ready"/> once <b>all</b> systems are initialised — the gate the game waits on
    /// before it's shown. A failed system stops the boot and raises <see cref="SystemFailed"/>.
    /// </summary>
    public sealed class GameBoot : MonoBehaviour
    {
        public enum BootPhase { Booting, Ready, Failed }

        private readonly List<IGameSystem> _systems = new List<IGameSystem>();
        private readonly Dictionary<IGameSystem, SystemStatus> _status = new Dictionary<IGameSystem, SystemStatus>();
        private readonly Dictionary<IGameSystem, float> _progress = new Dictionary<IGameSystem, float>();
        private bool _running;

        public BootPhase Phase { get; private set; } = BootPhase.Booting;
        /// <summary>Overall progress, 0..1 (mean of all systems' reported progress).</summary>
        public float Progress { get; private set; }
        public bool IsReady => Phase == BootPhase.Ready;

        public IReadOnlyList<IGameSystem> Systems => _systems;
        public SystemStatus StatusOf(IGameSystem system) => _status.TryGetValue(system, out SystemStatus s) ? s : SystemStatus.Pending;

        public event Action<IGameSystem, SystemStatus> SystemStatusChanged;
        public event Action<float> ProgressChanged;
        public event Action Ready;
        public event Action<IGameSystem, Exception> SystemFailed;

        public void Register(IGameSystem system)
        {
            if (system == null || _systems.Contains(system)) return;
            _systems.Add(system);
            _status[system] = SystemStatus.Pending;
            _progress[system] = 0f;
        }

        public void Register(IEnumerable<IGameSystem> systems)
        {
            if (systems == null) return;
            foreach (IGameSystem s in systems) Register(s);
        }

        /// <summary>Begins initialising all registered systems (once). When all are ready, raises <see cref="Ready"/>.</summary>
        public void Begin()
        {
            if (_running) return;
            _running = true;
            StartCoroutine(BootRoutine());
        }

        private IEnumerator BootRoutine()
        {
            foreach (int phase in _systems.Select(s => s.Phase).Distinct().OrderBy(p => p))
            {
                int remaining = 0;
                foreach (IGameSystem s in _systems.Where(s => s.Phase == phase))
                {
                    remaining++;
                    StartCoroutine(RunSystem(s, () => remaining--)); // coroutines are cooperative (main thread) — no race on `remaining`
                }
                while (remaining > 0) yield return null;
                if (Phase == BootPhase.Failed) yield break; // a system in this phase failed
            }

            Phase = BootPhase.Ready;
            EmitProgress();
            Debug.Log($"GameBoot: all {_systems.Count} system(s) ready.");
            Ready?.Invoke();
        }

        private IEnumerator RunSystem(IGameSystem system, Action onComplete)
        {
            SetStatus(system, SystemStatus.Initializing);
            IEnumerator init = system.InitAsync(p => { _progress[system] = Mathf.Clamp01(p); EmitProgress(); });

            // Manual iteration so we can catch a system's exception (can't try/catch around a yield).
            while (true)
            {
                bool moved;
                Exception error = null;
                try { moved = init.MoveNext(); }
                catch (Exception ex) { error = ex; moved = false; }

                if (error != null)
                {
                    Debug.LogError($"GameBoot: system '{system.Name}' failed: {error}");
                    SetStatus(system, SystemStatus.Failed);
                    Phase = BootPhase.Failed;
                    SystemFailed?.Invoke(system, error);
                    onComplete();
                    yield break;
                }
                if (!moved) break;
                yield return init.Current;
            }

            _progress[system] = 1f;
            SetStatus(system, SystemStatus.Ready);
            EmitProgress();
            onComplete();
        }

        private void SetStatus(IGameSystem system, SystemStatus status)
        {
            _status[system] = status;
            SystemStatusChanged?.Invoke(system, status);
        }

        private void EmitProgress()
        {
            float sum = 0f;
            foreach (IGameSystem s in _systems) sum += _progress[s];
            Progress = _systems.Count > 0 ? sum / _systems.Count : 1f;
            ProgressChanged?.Invoke(Progress);
        }
    }
}
