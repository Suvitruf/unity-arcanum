using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// The experience-per-level table (<c>rules/xp_level.mes</c>) plus the level-up rules from the engine
    /// (<c>level.c</c>). <c>Threshold(L)</c> is the cumulative XP required to <i>be</i> level L
    /// (level 1 = 0, level 2 = 2100, …). Level-up grants character points: <b>one per level, plus one
    /// extra every fifth level</b> (<c>calculate_bonus_character_points</c>) — spent later on stats/skills.
    /// <para>Retail stops at level 50. With <c>GameplaySettings.NoLevelLimit</c> the table goes on past its
    /// last row by the rule its own rows follow (<see cref="NextCost"/>).</para>
    /// </summary>
    public sealed class LevelTable
    {
        /// <summary>The highest level retail ever awards.</summary>
        public const int RetailMaxLevel = AutoLevel.MaxLevel - 1;

        private const int MaxExperience = 2000000000; // STAT_EXPERIENCE_POINTS maximum (stat.c:98)
        private const int AtTheTop = 999999;          // level_experience_points_to_next_level with no next level

        // Index = level, value = cumulative XP to reach it: the rows of the file, then the continuation.
        private readonly List<int> _xpForLevel = new List<int> { 0, 0 };
        private readonly int _lastRetailRow;

        /// <summary>The highest level awarded under retail's limit.</summary>
        public int MaxLevel { get; }

        /// <summary>The highest level there is without the limit: the last one whose threshold the
        /// experience stat can hold.</summary>
        public int LastLevel => _xpForLevel.Count - 1;

        public LevelTable(MesFile mes)
        {
            // The mes is keyed by level (1..N). Read until the keys run out.
            while (!string.IsNullOrEmpty(mes?.Get(_xpForLevel.Count))) _xpForLevel.Add(ParseInt(mes.Get(_xpForLevel.Count)));

            int rows = LastLevel;
            _lastRetailRow = Math.Min(rows, AutoLevel.MaxLevel);
            MaxLevel = Math.Min(rows, RetailMaxLevel);
            if (rows > 1) Continue(_xpForLevel[rows] - _xpForLevel[rows - 1]);
        }

        private void Continue(int cost)
        {
            long total = _xpForLevel[LastLevel];
            while (true)
            {
                cost = NextCost(cost);
                total += cost;
                if (total > MaxExperience) return;
                _xpForLevel.Add((int)total);
            }
        }

        /// <summary>What the level after one of this cost costs: 4 % more and 412, to the nearest hundred.
        /// The stock file follows this rule: a line through its costs, each against the one before (levels
        /// 2 to 50), has the slope 1.0400 and the offset 411, and a curve of this kind passes within 60 XP
        /// of every total in the file, which are themselves rounded to 100.</summary>
        public static int NextCost(int cost) => (int)((Math.Max(0, cost) * 104L + 41200 + 5000) / 10000 * 100);

        /// <summary>Cumulative XP required to be <paramref name="level"/>; 0 if out of range.</summary>
        public int Threshold(int level)
            => (level >= 1 && level < _xpForLevel.Count) ? _xpForLevel[level] : 0;

        public int Remaining(int level, int xp, bool isUnlimited = false)
            => level >= (isUnlimited ? LastLevel : _lastRetailRow) ? AtTheTop : Threshold(level + 1) - xp;

        /// <summary>Progress through the current level's XP span, 0-1000 (<c>level_progress_towards_next_level</c>,
        /// retail 0x4A6900): the bottom bar's ten-segment gauge lights <c>segment &lt; permille/100</c> of them.</summary>
        public int ProgressPermille(int level, int xp, bool isUnlimited = false)
        {
            if (level >= (isUnlimited ? LastLevel : _lastRetailRow)) return 0;
            if (level == 0) return 999; // retail's "something's wrong" fallback
            int span = Threshold(level + 1) - Threshold(level);
            int remaining = Threshold(level + 1) - xp;
            if (span <= 0 || remaining < 0) return 999;
            // Long: NoLevelLimit's extended rows can push a span (and so 1000*remaining) past Int32.
            return (int)(1000 - 1000L * remaining / span);
        }

        /// <summary>Character points granted advancing from <paramref name="oldLevel"/> to
        /// <paramref name="newLevel"/>: 1 per level, +1 every 5th level.</summary>
        public static int BonusPoints(int oldLevel, int newLevel)
        {
            int points = 0;
            for (int level = oldLevel + 1; level <= newLevel; level++)
            {
                points++;
                if (level % 5 == 0) points++;
            }
            return points;
        }

        /// <summary>
        /// Levels a critter up as far as its XP allows. Increments <see cref="Critter.Level"/>, adds the
        /// earned <see cref="Critter.UnspentPoints"/>, and recomputes derived stats (MaxHp/MaxFatigue grow
        /// with level). Returns the number of levels gained (0 = none).
        /// </summary>
        public int LevelUp(Critter c, Action<Critter> onLevel = null)
            => LevelUp(c, out _, onLevel);

        // Retail 0x4A6A47–0x4A6A81 treats row 51 as a threshold, never an awarded level.
        // On crossing it, reset XP to row 50. The follower update receives the loop cursor (51).
        public int LevelUp(Critter c, out int followerLevel, Action<Critter> onLevel = null, bool isUnlimited = false)
        {
            followerLevel = c?.Level ?? 0;
            if (c == null) return 0;
            int gained = 0;
            int top = isUnlimited ? LastLevel : MaxLevel;
            while (c.Level < top)
            {
                int need = Threshold(c.Level + 1);
                if (need <= 0 || c.Xp < need) break;
                c.Level++;
                c.UnspentPoints += BonusPoints(c.Level - 1, c.Level);
                c.Stats.RecalculateDerived(c.Level);
                onLevel?.Invoke(c);
                gained++;
            }
            followerLevel = c.Level;
            if (!isUnlimited && c.Level == MaxLevel && _lastRetailRow > MaxLevel
                && Threshold(_lastRetailRow) > 0 && c.Xp >= Threshold(_lastRetailRow))
            {
                c.Xp = Threshold(MaxLevel);
                followerLevel = _lastRetailRow;
            }
            return gained;
        }

        private static int ParseInt(string s)
            => int.TryParse(s?.Trim(), out int v) ? v : 0;
    }
}
