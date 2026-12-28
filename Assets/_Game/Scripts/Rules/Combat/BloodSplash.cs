using Arcanum.Runtime.World;

namespace Arcanum.Runtime.Combat
{
    /// <summary>The splash a wound shows: the rows of <c>Rules/AnimEyeCandy.mes</c> as
    /// <c>anim_play_blood_splotch_fx</c> (0x433020) picks them.</summary>
    public static class BloodSplash
    {
        /// <summary>OCF2_NO_BLOOD_SPLOTCHES: this creature shows neither the splash nor what follows it.</summary>
        public const uint Never = 0x100;

        private const int OfUndead = 6, OfStone = 7, Large = 8, Larger = 9, Largest = 10;
        private const uint Stoned = 0x10000;

        /// <summary>Rows 0–3 are the channels of the damage. Ordinary blood grows with the hit points taken; the
        /// undead have their own, and machines, the petrified and everybody under the Violence Filter give chips
        /// of stone.</summary>
        public static int Row(DamageType channel, int hitPoints, int critterFlags, uint spellFlags, bool violenceFilter)
        {
            if (channel != DamageType.Normal) return (int)channel;
            if (violenceFilter || (spellFlags & Stoned) != 0) return OfStone;
            if ((critterFlags & WorldObject.OcfUndead) != 0) return OfUndead;
            if ((critterFlags & WorldObject.OcfMechanical) != 0) return OfStone;
            if (hitPoints <= 5) return (int)DamageType.Normal;
            return hitPoints < 10 ? Large : hitPoints < 15 ? Larger : Largest;
        }
    }
}
