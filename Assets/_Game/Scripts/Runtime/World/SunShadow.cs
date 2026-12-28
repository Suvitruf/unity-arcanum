using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>The shadow the sun throws at an hour, for the option <c>GameplaySettings.ProjectedShadows</c>. The
    /// original has no sun: the numbers are ours. It stands behind the figures all day, from the right in the
    /// morning to the left in the evening; a shadow that fell the other way would be hidden by the house that
    /// throws it.</summary>
    internal readonly struct SunShadow
    {
        private const float Sunrise = 6f, Sunset = 18f; // the day of the original's street lamps (light.c:sub_4DDD90)
        private const float WidestTurn = 50f * Mathf.Deg2Rad;
        private const float ShortestLength = 0.35f, LongestLength = 1.3f; // at noon and on the horizon
        private const float Flatness = 0.8f; // the ground is seen from the side: a shadow towards the viewer is shorter

        /// <summary>Where the shadow of a point one pixel above the ground falls, in pixels from the point under it:
        /// x to the right, y down the picture.</summary>
        public readonly Vector2 Shift;

        /// <summary>0 at night, 1 for most of the day; it comes and goes within an hour and a quarter.</summary>
        public readonly float Strength;

        private SunShadow(Vector2 shift, float strength)
        {
            Shift = shift;
            Strength = strength;
        }

        public static SunShadow At(float hour)
        {
            if (hour <= Sunrise || hour >= Sunset) return default;
            float day = (hour - Sunrise) / (Sunset - Sunrise);
            float elevation = Mathf.Sin(day * Mathf.PI);
            float turn = (2f * day - 1f) * WidestTurn;
            float length = Mathf.Lerp(LongestLength, ShortestLength, elevation);
            return new SunShadow(new Vector2(Mathf.Sin(turn), Mathf.Cos(turn) * Flatness) * length,
                Mathf.SmoothStep(0f, 1f, Mathf.Min(elevation * 3f, 1f)));
        }
    }
}
