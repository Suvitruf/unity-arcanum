namespace Arcanum.Runtime.Combat
{
    /// <summary>Retail combat.c damage-pool rounding and critter.c's separate 20% kill award.</summary>
    public static class CombatExperience
    {
        public static int DamageAward(int worth, int pool, int maxHp, int hpDamage)
        {
            if (worth <= 0 || pool <= 0 || maxHp <= 0 || hpDamage <= 0) return 0;
            long ratio = 100L * hpDamage / maxHp;
            long award = worth * ratio / 100; // preserve the engine's TWO integer divisions
            return (int)System.Math.Min(award, pool);
        }

        public static int KillAward(int worth) => worth > 0 ? (int)(20L * worth / 100) : 0;
    }
}
