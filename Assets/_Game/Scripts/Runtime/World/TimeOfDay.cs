using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Arcanum.Runtime.World
{
    /// <summary>Coarse time-of-day buckets (drive the HUD clock art / time-gated behaviour).</summary>
    public enum DayPhase { Night, Dawn, Day, Dusk }

    /// <summary>
    /// A game clock that drives a global <see cref="Light2D"/> through a day/night cycle. Mirrors the
    /// engine's outdoor-tint model (light.c): the world is multiplied by a colour that cycles with the
    /// hour — deep blue at night, warm at dawn/dusk, bright white at noon (day = 06:00–18:00). The colour
    /// and intensity ramps are evaluated from hour keyframes so dawn/dusk blend smoothly rather than snap.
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

        private Light2D _global;

        /// <summary>Current hour, 0–24.</summary>
        public float CurrentHour => Hour;

        /// <summary>True during daytime (engine: 06:00–18:00).</summary>
        public bool IsDay => Hour >= 6f && Hour < 18f;

        /// <summary>Coarse time-of-day bucket for the HUD clock art.</summary>
        public DayPhase Phase =>
            Hour < 5f || Hour >= 20f ? DayPhase.Night :
            Hour < 7f ? DayPhase.Dawn :
            Hour < 18f ? DayPhase.Day : DayPhase.Dusk;

        /// <summary>Advance the clock by <paramref name="hours"/> (rest / skip-time), wrapping at 24h, and
        /// re-evaluate the light at once so the world reflects the new time without waiting for the next frame.</summary>
        public void Skip(float hours)
        {
            Calendar.Advance(hours * (double)GameCalendar.MsPerHour); // forward through the date, not a wrap
            RecomputeSun();
            if (_global != null) { _global.color = ColorAt(Hour); _global.intensity = IntensityAt(Hour); }
        }

        /// <summary>Sun-cast shadow lean (−1 at dawn → 0 noon → +1 dusk); horizontal skew of projected shadows.</summary>
        public float ShadowLean { get; private set; }
        /// <summary>Projected shadow length factor (short at noon, long at dawn/dusk).</summary>
        public float ShadowLength { get; private set; } = 0.5f;
        /// <summary>Projected shadow opacity (0 at night, fades in/out at dawn/dusk).</summary>
        public float ShadowAlpha { get; private set; }

        private void RecomputeSun()
        {
            if (Hour < 6f || Hour >= 18f) { ShadowAlpha = 0f; return; } // night: no sun shadow
            float t = (Hour - 6f) / 12f;                 // 0 dawn → 0.5 noon → 1 dusk
            float elevation = Mathf.Sin(t * Mathf.PI);   // 0 at horizon, 1 at noon
            ShadowLean = (t - 0.5f) * 2f;                // −1 dawn → +1 dusk
            ShadowLength = Mathf.Lerp(1.3f, 0.35f, elevation); // long at the edges, short at noon
            ShadowAlpha = Mathf.SmoothStep(0f, 1f, Mathf.Min(elevation * 3f, 1f)) * 0.5f;
        }

        public void Bind(Light2D global) => _global = global;

        /// <summary>One frame of the clock: the real seconds the frame took, capped (see
        /// <see cref="MaxFrameSeconds"/>), at the clock's rate. Nothing while the clock is stopped.</summary>
        public void Advance(float realSeconds)
        {
            if (!Paused && realSeconds > 0f) Calendar.Advance(Mathf.Min(realSeconds, MaxFrameSeconds) * 1000.0 * Rate);
        }

        private void Update()
        {
            Advance(Time.deltaTime);

            RecomputeSun();

            if (_global != null)
            {
                _global.color = ColorAt(Hour);
                _global.intensity = IntensityAt(Hour);
            }
        }

        // Colour keyframes across the day (hour, tint). Cool blue night → warm sunrise → white noon →
        // warm sunset → blue night. Hours wrap at 24.
        private static readonly float[] Hours = { 0f, 5f, 7f, 12f, 17f, 19f, 21f, 24f };
        private static readonly Color[] Tints =
        {
            new Color(0.20f, 0.28f, 0.55f), // 00:00 deep night blue
            new Color(0.22f, 0.30f, 0.55f), // 05:00 pre-dawn
            new Color(0.95f, 0.70f, 0.50f), // 07:00 warm sunrise
            new Color(1.00f, 0.98f, 0.92f), // 12:00 bright noon
            new Color(1.00f, 0.85f, 0.65f), // 17:00 golden afternoon
            new Color(0.85f, 0.50f, 0.45f), // 19:00 sunset red
            new Color(0.28f, 0.32f, 0.58f), // 21:00 dusk → night
            new Color(0.20f, 0.28f, 0.55f), // 24:00 = 00:00
        };

        // Light intensity across the day (hour, 0–1). Dark at night, full at midday, ramped at dawn/dusk.
        private static readonly float[] IntensityHours = { 0f, 5f, 6f, 8f, 16f, 18f, 20f, 24f };
        private static readonly float[] Intensities = { 0.35f, 0.35f, 0.50f, 1.00f, 1.00f, 0.55f, 0.35f, 0.35f };

        /// <summary>Outdoor tint colour at the given hour (smoothly interpolated between keyframes).</summary>
        public static Color ColorAt(float hour) => Sample(Hours, Tints, Mathf.Repeat(hour, 24f));

        /// <summary>Global light intensity at the given hour.</summary>
        public static float IntensityAt(float hour) => Sample(IntensityHours, Intensities, Mathf.Repeat(hour, 24f));

        private static Color Sample(float[] keys, Color[] vals, float h)
        {
            for (int i = 1; i < keys.Length; i++)
            {
                if (h <= keys[i])
                {
                    float t = Mathf.InverseLerp(keys[i - 1], keys[i], h);
                    return Color.Lerp(vals[i - 1], vals[i], t);
                }
            }
            return vals[vals.Length - 1];
        }

        private static float Sample(float[] keys, float[] vals, float h)
        {
            for (int i = 1; i < keys.Length; i++)
            {
                if (h <= keys[i])
                {
                    float t = Mathf.InverseLerp(keys[i - 1], keys[i], h);
                    return Mathf.Lerp(vals[i - 1], vals[i], t);
                }
            }
            return vals[vals.Length - 1];
        }
    }
}
