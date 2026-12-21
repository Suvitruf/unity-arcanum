using System;
using System.Collections;

namespace Arcanum.Runtime.Boot
{
    /// <summary>Lifecycle state of one <see cref="IGameSystem"/> during boot.</summary>
    public enum SystemStatus { Pending, Initializing, Ready, Failed }

    /// <summary>
    /// A game subsystem with an asynchronous (coroutine) initialisation, run by <see cref="GameBoot"/>.
    /// Systems with the same <see cref="Phase"/> initialise in parallel; all of one phase finish before the
    /// next starts (so e.g. the world can depend on resolvers being ready). An implementation spreads its work
    /// across frames and/or offloads pure-CPU work to a background <c>Task</c>, yielding until it finishes, then
    /// does any Unity-object work on the main thread.
    /// </summary>
    public interface IGameSystem
    {
        /// <summary>Short name shown on the loading screen / in logs.</summary>
        string Name { get; }

        /// <summary>Lower phases run (and complete) before higher phases; same-phase systems run concurrently.</summary>
        int Phase { get; }

        /// <summary>Initialises the system. <paramref name="reportProgress"/> (0..1) must be invoked on the main
        /// thread (call it before/after a background <c>Task</c>, not from inside it).</summary>
        IEnumerator InitAsync(Action<float> reportProgress);
    }

    /// <summary>
    /// An <see cref="IGameSystem"/> backed by a coroutine delegate — lets an existing class (e.g. the world)
    /// expose several init steps as systems without writing a class per step.
    /// </summary>
    public sealed class DelegateGameSystem : IGameSystem
    {
        private readonly Func<Action<float>, IEnumerator> _init;

        public string Name { get; }
        public int Phase { get; }

        public DelegateGameSystem(string name, int phase, Func<Action<float>, IEnumerator> init)
        {
            Name = name;
            Phase = phase;
            _init = init ?? throw new ArgumentNullException(nameof(init));
        }

        public IEnumerator InitAsync(Action<float> reportProgress) => _init(reportProgress);
    }
}
