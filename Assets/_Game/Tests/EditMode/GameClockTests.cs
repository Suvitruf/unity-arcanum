using Arcanum.Runtime.World;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>The pace of the game clock (timeevent_ping, timeevent.c:837): eight game seconds a real
    /// second, and what a delay the engine counts on that clock comes to in real time.</summary>
    public sealed class GameClockTests
    {
        private GameObject _root;
        private TimeOfDay _clock;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("clock test");
            _root.SetActive(false);
            _clock = _root.AddComponent<TimeOfDay>();
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        [Test]
        public void GameTimeRunsEightTimesAsFastAsRealTime()
        {
            Assert.That(TimeOfDay.GameSecondsPerRealSecond, Is.EqualTo(8f));
            Assert.That(_clock.Rate, Is.EqualTo(8f));
            // A game hour is seven and a half real minutes, a day three real hours.
            Assert.That(_clock.RealSeconds(GameCalendar.MsPerHour), Is.EqualTo(450f));
            Assert.That(_clock.RealSeconds(GameCalendar.MsPerDay), Is.EqualTo(10800f));
        }

        [Test]
        public void AnAiTickIsCountedOnTheGameClock()
        {
            // ai_timeevent_delay (ai.c:3001): 250 game ms beside the player, 5000 at thirty tiles.
            Assert.That(_clock.RealSeconds(250f), Is.EqualTo(0.03125f).Within(1e-6f));
            Assert.That(_clock.RealSeconds(5000f), Is.EqualTo(0.625f).Within(1e-6f));
        }

        [Test]
        public void AFrameMovesTheClockByAQuarterOfARealSecondAtMost()
        {
            // timeevent_ping caps its delta at 250 ms (timeevent.c:815): a long frame is two game seconds.
            long start = _clock.Calendar.TotalMs;
            _clock.Advance(0.1f);
            Assert.That(_clock.Calendar.TotalMs - start, Is.EqualTo(800));
            _clock.Advance(3f);
            Assert.That(_clock.Calendar.TotalMs - start, Is.EqualTo(800 + 2000));
        }

        [Test]
        public void AStoppedClockDoesNotMove()
        {
            // Turn-based combat stops the game clock (timeevent.c:836).
            long start = _clock.Calendar.TotalMs;
            _clock.Paused = true;
            _clock.Advance(0.2f);
            Assert.That(_clock.Calendar.TotalMs, Is.EqualTo(start));
        }

        [Test]
        public void TheDevelopmentKnobScalesTheClockAndStopsIt()
        {
            _clock.ClockSpeed = 18f;
            Assert.That(_clock.Rate, Is.EqualTo(144f));
            Assert.That(_clock.RealSeconds(GameCalendar.MsPerDay), Is.EqualTo(600f));
            _clock.ClockSpeed = 0f;
            Assert.That(_clock.Rate, Is.EqualTo(0f));
            Assert.That(float.IsPositiveInfinity(_clock.RealSeconds(1000f)), Is.True);
        }
    }
}
