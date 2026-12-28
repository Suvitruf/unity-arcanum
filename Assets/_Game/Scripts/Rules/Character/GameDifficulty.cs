namespace Arcanum.Runtime.Character
{
    /// <summary>The engine's "Difficulty" option (<c>GameDifficulty</c> in gamelib.h; the setting
    /// "difficulty", 1 by default). The numbers are the engine's and are what a profile stores.</summary>
    public enum GameDifficulty
    {
        Easy = 0,
        Normal = 1,
        Hard = 2,
    }

    /// <summary>What the difficulty does. The engine reads it in four places, all of them about the
    /// player's character: the experience it is given (<c>critter_give_xp</c>, 0x45F110), the
    /// effectiveness of its basic and technological skills (0x4C62E0, 0x4C69F0) and the damage it deals
    /// (<c>combat_dmg</c>, 0x4B4390). All four use the same arithmetic.</summary>
    public static class GameDifficultyRules
    {
        /// <summary>Easy adds half of the value, Hard takes a quarter away, with the engine's whole-number
        /// division. Retail takes a quarter of the experience too (0x45F15A); arcanum-ce has a half
        /// there.</summary>
        public static int Scale(int value, GameDifficulty difficulty)
        {
            switch (difficulty)
            {
                case GameDifficulty.Easy: return value + value / 2;
                case GameDifficulty.Hard: return value - value / 4;
                default: return value;
            }
        }
    }
}
