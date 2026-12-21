using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Which set of UI prefabs the game runs with. <see cref="Classic"/> is the original interface —
    /// the engine's 800×600 layout on the art from the player's install — and is the default.
    /// <see cref="Modern"/> is the redrawn interface on its own, larger design space; any piece it does
    /// not provide yet falls back to the classic one (see <see cref="UiSkinCatalog"/>).
    /// </summary>
    public enum UiSkin
    {
        Classic = 0,
        Modern = 1,
    }

    /// <summary>
    /// The player's interface choice. A client-side presentation setting (like volume and key
    /// bindings), so it lives in <see cref="PlayerPrefs"/> rather than the save profile: the main menu
    /// and character creation use it before any profile exists. Read once when the scene's
    /// <see cref="UiSkinHost"/> builds the interface, so a change applies on the next scene load.
    /// </summary>
    public static class UiSkinSettings
    {
        public const string PrefKey = "ui.skin";

        public static UiSkin Current
        {
            get => PlayerPrefs.GetInt(PrefKey, (int)UiSkin.Classic) == (int)UiSkin.Modern ? UiSkin.Modern : UiSkin.Classic;
            set
            {
                PlayerPrefs.SetInt(PrefKey, (int)value);
                PlayerPrefs.Save();
            }
        }
    }
}
