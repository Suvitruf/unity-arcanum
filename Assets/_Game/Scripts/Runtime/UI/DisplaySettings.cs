using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The window size and fullscreen choice of this device (PlayerPrefs, like the volumes and the keys).
    /// Applied when the game starts and whenever the Display page changes it. Desktop players only:
    /// a phone or a browser tab has no window to size.
    /// </summary>
    public static class DisplaySettings
    {
        public const string WidthPref = "display.width";
        public const string HeightPref = "display.height";
        public const string FullscreenPref = "display.fullscreen";

        /// <summary>Whether this platform lets the player choose a window size. The Editor shows the page
        /// too, though its Game view ignores the size.</summary>
        public static bool Supported
        {
            get
            {
                switch (Application.platform)
                {
                    case RuntimePlatform.OSXPlayer:
                    case RuntimePlatform.WindowsPlayer:
                    case RuntimePlatform.LinuxPlayer:
                    case RuntimePlatform.OSXEditor:
                    case RuntimePlatform.WindowsEditor:
                    case RuntimePlatform.LinuxEditor:
                        return true;
                    default:
                        return false;
                }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplySaved()
        {
            if (!Supported || !PlayerPrefs.HasKey(WidthPref)) return;
            Apply(PlayerPrefs.GetInt(WidthPref), PlayerPrefs.GetInt(HeightPref),
                PlayerPrefs.GetInt(FullscreenPref, 1) != 0);
        }

        /// <summary>Switches to the size and mode and remembers them for the next start.</summary>
        public static void Apply(int width, int height, bool fullscreen)
        {
            if (width <= 0 || height <= 0) return;
            Screen.SetResolution(width, height, fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
            PlayerPrefs.SetInt(WidthPref, width);
            PlayerPrefs.SetInt(HeightPref, height);
            PlayerPrefs.SetInt(FullscreenPref, fullscreen ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>The sizes to offer, smallest first: the display's own modes without repeats for a
        /// refresh rate, and the current size when the display does not list it (a resized window).</summary>
        public static List<Vector2Int> Choices(IEnumerable<Resolution> modes, Vector2Int current)
        {
            var sizes = new List<Vector2Int>();
            foreach (Resolution mode in modes) AddSize(sizes, new Vector2Int(mode.width, mode.height));
            AddSize(sizes, current);
            sizes.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            return sizes;
        }

        public static string Label(Vector2Int size) => $"{size.x} x {size.y}";

        private static void AddSize(List<Vector2Int> sizes, Vector2Int size)
        {
            if (size.x > 0 && size.y > 0 && !sizes.Contains(size)) sizes.Add(size);
        }
    }
}
