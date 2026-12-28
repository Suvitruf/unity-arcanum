using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Arcanum.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Arcanum.Formats.Tests
{
    /// <summary>A coroutine whose inner one throws ends in order: the ones around it are closed, the fault is handed
    /// over, and whoever waits goes on.</summary>
    public sealed class GuardedRoutineTests
    {
        private readonly List<string> _log = new List<string>();

        [SetUp]
        public void SetUp() => _log.Clear();

        [Test]
        public void ARoutineAndItsInnerOnesRunInOrderWithoutAFrameBetweenThem()
        {
            IEnumerator run = GuardedRoutine.Run(Outer(fault: false), e => _log.Add("failed"));
            Assert.IsTrue(run.MoveNext());
            CollectionAssert.AreEqual(new[] { "outer begins", "inner begins" }, _log);
            Assert.AreEqual("a frame", run.Current, "what is no routine is left to Unity");
            Assert.IsFalse(run.MoveNext());
            CollectionAssert.AreEqual(new[] { "outer begins", "inner begins", "inner ends", "inner closed", "outer ends", "outer closed" }, _log);
        }

        [Test]
        public void AFaultDeepInsideClosesTheRoutinesAroundItAndIsHandedOver()
        {
            Exception fault = null;
            IEnumerator run = GuardedRoutine.Run(Outer(fault: true), e => { fault = e; _log.Add("failed"); });
            Assert.IsTrue(run.MoveNext());
            Assert.IsFalse(run.MoveNext());
            Assert.AreEqual("torn", fault.Message);
            CollectionAssert.AreEqual(new[] { "outer begins", "inner begins", "inner closed", "outer closed", "failed" }, _log);
            Assert.IsFalse(run.MoveNext());
        }

        [Test]
        public void WhoeverWaitsForAGuardedRoutineGoesOn()
        {
            IEnumerator Caller()
            {
                yield return GuardedRoutine.Run(Outer(fault: true), e => _log.Add("inner failed"));
                _log.Add("goes on");
            }

            IEnumerator run = GuardedRoutine.Run(Caller(), e => _log.Add("caller failed"));
            while (run.MoveNext()) { }
            CollectionAssert.Contains(_log, "inner failed");
            CollectionAssert.Contains(_log, "goes on");
            CollectionAssert.DoesNotContain(_log, "caller failed");
        }

        [Test]
        public void ARoutineThatIsGivenUpIsClosed()
        {
            IEnumerator run = GuardedRoutine.Run(Outer(fault: false), null);
            Assert.IsTrue(run.MoveNext());
            ((IDisposable)run).Dispose();
            CollectionAssert.AreEqual(new[] { "outer begins", "inner begins", "inner closed", "outer closed" }, _log);
        }

        [Test]
        public void AStepThatFailsIsReportedAndTheNextOneIsDone()
        {
            LogAssert.Expect(LogType.Exception, new Regex("torn"));
            Assert.IsFalse(GuardedRoutine.Try(() => throw new InvalidOperationException("torn")));
            Assert.IsTrue(GuardedRoutine.Try(() => _log.Add("next")));
            CollectionAssert.AreEqual(new[] { "next" }, _log);
        }

        private IEnumerator Outer(bool fault)
        {
            try
            {
                _log.Add("outer begins");
                yield return Inner(fault);
                _log.Add("outer ends");
            }
            finally
            {
                _log.Add("outer closed");
            }
        }

        private IEnumerator Inner(bool fault)
        {
            try
            {
                _log.Add("inner begins");
                yield return "a frame";
                if (fault) throw new InvalidOperationException("torn");
                _log.Add("inner ends");
            }
            finally
            {
                _log.Add("inner closed");
            }
        }
    }
}
