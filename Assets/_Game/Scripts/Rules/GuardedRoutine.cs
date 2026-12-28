using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime
{
    /// <summary>
    /// Runs a coroutine that must not disappear without a word. Unity never goes on with a coroutine whose inner one
    /// has thrown: whoever waits for it waits for good, and its <c>finally</c> blocks do not run. Here the routine and
    /// the ones it waits for stand on a stack of their own. When one throws, the others are closed from the inside to
    /// the outside, so their <c>finally</c> blocks run, the exception is handed over, and whoever waits goes on.
    /// </summary>
    internal static class GuardedRoutine
    {
        /// <summary>Runs <paramref name="routine"/> to its end. What it yields and is no routine itself is left to Unity,
        /// but a <c>Coroutine</c> started by hand has a stack of its own and is not covered.</summary>
        public static IEnumerator Run(IEnumerator routine, Action<Exception> failed)
        {
            var running = new Stack<IEnumerator>();
            running.Push(routine);
            try
            {
                while (running.Count > 0)
                {
                    object wait = null;
                    Exception error = null;
                    bool isOver = false;
                    try
                    {
                        IEnumerator current = running.Peek();
                        if (current.MoveNext()) wait = current.Current;
                        else isOver = true;
                    }
                    catch (Exception e)
                    {
                        error = e;
                    }

                    if (error != null)
                    {
                        Close(running);
                        Report(failed, error);
                        yield break;
                    }

                    if (isOver) running.Pop();
                    else if (wait is IEnumerator inner) running.Push(inner);
                    else yield return wait;
                }
            }
            finally
            {
                Close(running);
            }
        }

        /// <summary>One step of several that do not depend on each other: a fault in it is reported and does not keep
        /// the ones after it from being done.</summary>
        public static bool Try(Action step, UnityEngine.Object context = null)
        {
            try
            {
                step();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e, context);
                return false;
            }
        }

        private static void Close(Stack<IEnumerator> running)
        {
            while (running.Count > 0)
                if (running.Pop() is IDisposable routine) Try(routine.Dispose);
        }

        private static void Report(Action<Exception> failed, Exception error)
        {
            if (failed == null) Debug.LogException(error);
            else Try(() => failed(error));
        }
    }
}
