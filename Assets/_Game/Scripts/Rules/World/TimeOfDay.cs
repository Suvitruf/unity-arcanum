using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Coarse time-of-day buckets (drive the HUD clock art / time-gated behaviour).</summary>
    public enum DayPhase { Night, Dawn, Day, Dusk }

    /// <summary>
    /// The game clock: the hour, the date and how fast they go. The light of the world follows it
    /// (<c>ArcanumSectorDemo.WorldLight.cs</c>); day is from 06:00 to 18:00.
    /// </summary>
    public sealed class TimeOfDay : MonoBehaviour
    {
        /// <summary>Game time runs eight times as fast as real time: <c>timeevent_ping</c> adds
        /// <c>8 * delta</c> to the game clock (timeevent.c:837). A game hour is 7.5 real minutes, a day
        /// three real hours.</summary>
        public const float GameSecondsPerRealSecond = 8f;

        /// <summary>The longest stretch of real time one frame may add: <c>timeevent_ping</c> caps its
        /// delta at 250 ms (timeevent.c:815), so a frame that took long — a sector streaming in, a hitch —
        /// moves the clock by two game seconds at most.</summary>
        public const float MaxFrameSeconds = 0.25f;

        [Tooltip("Multiplier on the original's clock (8 game seconds a real second). 1 = the original; a development knob.")]
        public float ClockSpeed = 1f;

        /// <summary>Game seconds that pass in one real second right now.</summary>
        public float Rate => GameSecondsPerRealSecond * Mathf.Max(0f, ClockSpeed);

        /// <summary>A delay the engine counts in game milliseconds (its time events run on the game
        /// clock), as the real seconds it takes at the current rate.</summary>
        public float RealSeconds(float gameMilliseconds) => Rate > 0f ? gameMilliseconds / 1000f / Rate : float.PositiveInfinity;

        /// <summary>The full game date behind the clock (engine datetime port) — day/month/year advance
        /// as the hour wraps; systems stamp moments with <c>Calendar.TotalMs</c>.</summary>
        public GameCalendar Calendar { get; } = new GameCalendar();

        /// <summary>Hour of day (0–24), backed by <see cref="Calendar"/>. Setting it re-seats the hour
        /// within the CURRENT day (legacy load path) — use <see cref="Skip"/> to pass time forward.</summary>
        public float Hour
        {
            get => Calendar.HourF;
            set => Calendar.SetHourOfDay(value);
        }

        public bool Paused;

        /// <summary>Current hour, 0–24.</summary>
        public float CurrentHour => Hour;

        /// <summary>True during daytime (engine: 06:00–18:00).</summary>
        public bool IsDay => Hour >= 6f && Hour < 18f;

        /// <summary>Coarse time-of-day bucket for the HUD clock art.</summary>
        public DayPhase Phase =>
            Hour < 5f || Hour >= 20f ? DayPhase.Night :
            Hour < 7f ? DayPhase.Dawn :
            Hour < 18f ? DayPhase.Day : DayPhase.Dusk;

        /// <summary>Advance the clock by <paramref name="hours"/> (rest / skip-time), wrapping at 24h.</summary>
        public void Skip(float hours)
        {
            Calendar.Advance(hours * (double)GameCalendar.MsPerHour); // forward through the date, not a wrap
        }

        /// <summary>One frame of the clock: the real seconds the frame took, capped (see
        /// <see cref="MaxFrameSeconds"/>), at the clock's rate. Nothing while the clock is stopped.</summary>
        public void Advance(float realSeconds)
        {
            if (!Paused && realSeconds > 0f) Calendar.Advance(Mathf.Min(realSeconds, MaxFrameSeconds) * 1000.0 * Rate);
        }

        private void Update() => Advance(Time.deltaTime);
    }
}
