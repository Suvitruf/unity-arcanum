using NUnit.Framework;
using Arcanum.Runtime.Character;

namespace Arcanum.Formats.Tests
{
    /// <summary>Locks the real-prototype stat loading: OBJ_F_CRITTER_STAT_BASE_IDX (keyed by STAT_*:
    /// STR..CHA = 0..7, LEVEL = 17) → <see cref="CritterStats.FromStatBase"/> → derived HP.</summary>
    public class CritterStatsTests
    {
        [Test]
        public void FromStatBase_LoadsPrimaries_AndDerivesHpFromLevel()
        {
            var arr = new int[28];
            arr[(int)Stat.Strength] = 20;
            arr[(int)Stat.Constitution] = 15;
            arr[(int)Stat.Willpower] = 12;
            arr[17] = 5; // STAT_LEVEL

            var s = CritterStats.FromStatBase(arr);

            Assert.AreEqual(20, s.Base(Stat.Strength));
            Assert.AreEqual(15, s.Base(Stat.Constitution));
            Assert.AreEqual(12, s.Base(Stat.Willpower));
            // MaxHp = HpAdj(0) + 4·HpPts(0) + WP(12) + 2·(STR(20)+LVL(5)) + 4 = 66
            Assert.AreEqual(66, s.MaxHp);
        }

        [Test]
        public void FromStatBase_ZeroStat_FallsBackTo8_AndLevelDefaults1()
        {
            var arr = new int[28]; // sparse array stored nothing → every key reads 0

            var s = CritterStats.FromStatBase(arr);

            Assert.AreEqual(8, s.Base(Stat.Strength)); // 0 (absent) → fallback 8, not a crippled critter
            // level defaults to 1: MaxHp = WP(8) + 2·(STR(8)+1) + 4 = 30 (same as Default())
            Assert.AreEqual(30, s.MaxHp);
            Assert.AreEqual(CritterStats.Default().MaxHp, s.MaxHp);
        }

        [Test]
        public void FromStatBase_Null_ReturnsDefault()
        {
            var s = CritterStats.FromStatBase(null);
            Assert.AreEqual(8, s.Base(Stat.Strength));
            Assert.AreEqual(CritterStats.Default().MaxHp, s.MaxHp);
        }

        [Test]
        public void Effective_IsBasePlusAdjustment_ClampedToMin1()
        {
            var s = CritterStats.Default(); // all base 8
            s.SetAdjustment(Stat.Strength, 4);
            Assert.AreEqual(12, s.Effective(Stat.Strength));
            s.SetAdjustment(Stat.Strength, -20);
            Assert.AreEqual(1, s.Effective(Stat.Strength)); // can't drain below 1
        }

        [Test]
        public void Adjustment_ChangesMaxHp_OnRecalc()
        {
            var s = CritterStats.Default();    // STR 8, lvl 1 → MaxHp 30
            Assert.AreEqual(30, s.MaxHp);
            s.SetAdjustment(Stat.Strength, 5);
            s.RecalculateDerived();            // parameterless — uses the remembered Level
            Assert.AreEqual(40, s.MaxHp);      // +2·5
        }

        [Test]
        public void ClampToAlive_KeepsLivingAlive_WhenMaxHpDrops()
        {
            var s = CritterStats.Default();
            s.SetAdjustment(Stat.Strength, 5);
            s.RecalculateDerived();            // MaxHp 40
            s.HpDamage = 39;                   // 1 HP, wearing the "+5 STR item"

            s.SetAdjustment(Stat.Strength, 0); // remove it
            s.RecalculateDerived();            // MaxHp back to 30 → current HP would be −9
            s.ClampToAlive();

            Assert.AreEqual(29, s.HpDamage);   // capped to MaxHp − 1
            Assert.AreEqual(1, s.Hp);          // alive, not dead
        }
    }
}
