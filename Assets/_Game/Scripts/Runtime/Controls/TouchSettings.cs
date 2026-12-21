using UnityEngine;

namespace Arcanum.Runtime.Controls
{
    /// <summary>
    /// How a touch screen attacks (documentation_unity/controls.md). The game's own way is the mouse's: the combat mode
    /// decides whether the primary button talks to a creature or attacks it, and the secondary button
    /// only stops the player and leaves the mode. A finger can be given a shorter way to attack, and it
    /// is the player's choice which. In every choice a finger's secondary click that lands on no
    /// creature is the secondary button as the mouse has it.
    /// </summary>
    public enum TouchSecondary
    {
        /// <summary>A finger resting in place for <see cref="TouchGestures.HoldSeconds"/> is a click of
        /// the secondary button; on a creature it attacks.</summary>
        LongPress,

        /// <summary>No shorter way: as with the mouse, a tap on a creature attacks while the combat
        /// mode is on (the button of the interface).</summary>
        CombatMode,

        /// <summary>A tap on a creature stops the game and offers to talk or to attack as buttons
        /// over it.</summary>
        ActionMenu,

        /// <summary>Two fingers tapped together are a click of the secondary button between them; on a
        /// creature it attacks.</summary>
        TwoFingerTap,
    }

    /// <summary>The touch-screen choices of this device (PlayerPrefs, like the keys).</summary>
    public static class TouchSettings
    {
        public const string SecondaryPref = "touch.secondary";

        private const int SecondaryCount = 4;

        private static bool _loaded;
        private static TouchSecondary _secondary;

        /// <summary>Read on every frame a finger is down, so it is kept here and not asked of the
        /// preferences each time.</summary>
        public static TouchSecondary Secondary
        {
            get
            {
                if (_loaded) return _secondary;
                int stored = PlayerPrefs.GetInt(SecondaryPref, (int)TouchSecondary.LongPress);
                _secondary = stored >= 0 && stored < SecondaryCount ? (TouchSecondary)stored : TouchSecondary.LongPress;
                _loaded = true;
                return _secondary;
            }
            set
            {
                _secondary = value;
                _loaded = true;
                PlayerPrefs.SetInt(SecondaryPref, (int)value);
                PlayerPrefs.Save();
            }
        }

        /// <summary>The choice as the Options show it.</summary>
        public static string Name(TouchSecondary secondary)
        {
            switch (secondary)
            {
                case TouchSecondary.LongPress: return "Long press";
                case TouchSecondary.CombatMode: return "Combat mode";
                case TouchSecondary.ActionMenu: return "Menu on tap";
                case TouchSecondary.TwoFingerTap: return "Two-finger tap";
                default: return secondary.ToString();
            }
        }
    }
}
