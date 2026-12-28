using System;
using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime
{
    /// <summary>
    /// Reports the faults of things that are done again and again: of a creature whose timer throws, of a script.
    /// Each is told in full the first time, then with its number at the 10th, the 100th time and so on, so one of them
    /// does not fill the log.
    /// </summary>
    internal sealed class FaultLog
    {
        private readonly Dictionary<string, int> _counts = new Dictionary<string, int>();

        /// <param name="where">What could not be done, the same words every time.</param>
        public void Report(string where, Exception error, UnityEngine.Object context = null)
        {
            string kind = $"{where} {error.GetType()}";
            _counts.TryGetValue(kind, out int count);
            _counts[kind] = ++count;
            if (count == 1) Debug.LogError($"{where}: {error}", context);
            else if (IsRound(count)) Debug.LogError($"{where}: for the {count}th time, {error.Message}", context);
        }

        private static bool IsRound(int count)
        {
            while (count % 10 == 0) count /= 10;
            return count == 1;
        }
    }
}
