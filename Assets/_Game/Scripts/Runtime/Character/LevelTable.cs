using Arcanum.Formats.Text;

namespace Arcanum.Runtime.Character
{
    /// <summary>
    /// The experience-per-level table (<c>rules/xp_level.mes</c>) plus the level-up rules from the engine
    /// (<c>level.c</c>). <c>Threshold(L)</c> is the cumulative XP required to <i>be</i> level L
    /// (level 1 = 0, level 2 = 2100, …). Level-up grants character points: <b>one per level, plus one
    /// extra every fifth level</b> (<c>calculate_bonus_character_points</c>) — spent later on stats/skills.
    /// </summary>
    public sealed class LevelTable
    {
        private readonly int[] _xpForLevel; // index = level; value = cumulative XP to reach it
        private readonly int _lastRow;
        public int MaxLevel { get; }

        public LevelTable(MesFile mes)
        {
            // The mes is keyed by level (1..N). Read until the keys run out.
            int max = 1;
            for (int lvl = 1; lvl <= AutoLevel.MaxLevel; lvl++)
                if (!string.IsNullOrEmpty(mes?.Get(lvl))) max = lvl; else if (lvl > 1) break;

            _lastRow = max;
            MaxLevel = System.Math.Min(max, AutoLevel.MaxLevel - 1);
            _xpForLevel = new int[max + 2];
            for (int lvl = 2; lvl <= max; lvl++)
                _xpForLevel[lvl] = ParseInt(mes?.Get(lvl));
        }

        /// <summary>Cumulative XP required to be <paramref name="level"/>; 0 if out of range.</summary>
        public int Threshold(int level)
            => (level >= 1 && level < _xpForLevel.Length) ? _xpForLevel[level] : 0;

        public int Remaining(int level, int xp) => level >= _lastRow ? 999999 : Threshold(level + 1) - xp;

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
        public int LevelUp(Critter c, System.Action<Critter> onLevel = null)
            => LevelUp(c, out _, onLevel);

        // Retail 0x4A6A47–0x4A6A81 treats row 51 as a threshold, never an awarded level.
        // On crossing it, reset XP to row 50. The follower update receives the loop cursor (51).
        public int LevelUp(Critter c, out int followerLevel, System.Action<Critter> onLevel = null)
        {
            followerLevel = c?.Level ?? 0;
            if (c == null) return 0;
            int gained = 0;
            while (c.Level < MaxLevel)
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
            if (c.Level == MaxLevel && _lastRow > MaxLevel && Threshold(_lastRow) > 0 && c.Xp >= Threshold(_lastRow))
            {
                c.Xp = Threshold(MaxLevel);
                followerLevel = _lastRow;
            }
            return gained;
        }

        private static int ParseInt(string s)
            => int.TryParse(s?.Trim(), out int v) ? v : 0;
    }
}
