using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The resolution of the picture and whether it fills the screen (the Display page of the Options, not in
    /// the original game, which is drawn at 800×600 or what its command line says). Unity keeps the choice by
    /// itself, for the next start as well.
    /// <para>On a Mac a player that fills the screen ignores every request for another resolution, and for a
    /// window too (measured with Unity 6000.3.15 on macOS 26), while a window takes them
    /// all. So there the window is first taken out of full screen by the system itself (<see cref="MacWindow"/>)
    /// and then asked for what is wanted, which takes about a second with the system's animation.</para>
    /// </summary>
    public sealed class ScreenModes : MonoBehaviour
    {
        private const int LeastWidth = 800, LeastHeight = 600; // the interface is laid out in these
        private const float AspectTolerance = 0.02f;
        private const float LeaveSeconds = 3f; // the system's animation takes less than one

        private (Vector2Int Size, bool IsFull)? _wanted;

        /// <summary>Whether this kind of machine has a resolution to choose: a computer with a window.</summary>
        public static bool IsSupported => !Application.isMobilePlatform && Application.platform != RuntimePlatform.WebGLPlayer;

        /// <summary>A change has been asked for and is not finished.</summary>
        public bool IsSwitching { get; private set; }

        /// <summary>The resolutions to choose from now, the largest first.</summary>
        public static List<Vector2Int> Available()
        {
            var modes = new List<Vector2Int>();
            foreach (Resolution mode in Screen.resolutions) modes.Add(new Vector2Int(mode.width, mode.height));
            return Choices(modes, new Vector2Int(Screen.width, Screen.height));
        }

        /// <summary>The largest of the display's modes: the one without scaling.</summary>
        public static Vector2Int Native(IReadOnlyList<Vector2Int> modes)
        {
            var native = Vector2Int.zero;
            foreach (Vector2Int mode in modes)
                if ((long)mode.x * mode.y > (long)native.x * native.y) native = mode;
            return native;
        }

        /// <summary>The display's modes in its own proportions, and half of the full one: the world is drawn
        /// pixel for pixel, so there its art is exactly twice as large, and systems do not list it. What is
        /// shown <paramref name="now"/> is among them whatever it is.</summary>
        public static List<Vector2Int> Choices(IReadOnlyList<Vector2Int> modes, Vector2Int now)
        {
            Vector2Int native = Native(modes);
            var choices = new List<Vector2Int>();
            void Add(Vector2Int size, bool always = false)
            {
                if (size.x > 0 && !choices.Contains(size) && (always || (size.x >= LeastWidth && size.y >= LeastHeight))) choices.Add(size);
            }

            Add(native);
            foreach (Vector2Int mode in modes)
            {
                // As wide as the full one and not as high: the same picture less a strip (beside a notch).
                bool isStripShort = mode.x == native.x;
                float aspect = mode.x * (float)native.y / (mode.y * (float)native.x);
                if (!isStripShort && Mathf.Abs(aspect - 1f) <= AspectTolerance) Add(mode);
            }
            Add(native / 2);
            Add(now, always: true);
            choices.Sort((a, b) => a.x != b.x ? b.x.CompareTo(a.x) : b.y.CompareTo(a.y));
            return choices;
        }

        public void Apply(Vector2Int size, bool fillsScreen)
        {
            _wanted = (size, fillsScreen); // of two in a row the last one counts
            if (!IsSwitching) StartCoroutine(Switch());
        }

        private IEnumerator Switch()
        {
            IsSwitching = true;
            while (_wanted.HasValue)
            {
                (Vector2Int size, bool isFull) = _wanted.Value;
                _wanted = null;
                if (Screen.width == size.x && Screen.height == size.y && Screen.fullScreen == isFull) continue;
                if (Screen.fullScreen && MacWindow.LeaveFullScreen())
                {
                    float until = Time.realtimeSinceStartup + LeaveSeconds;
                    while (Screen.fullScreen && Time.realtimeSinceStartup < until) yield return null;
                }
                Screen.SetResolution(size.x, size.y, isFull ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
                yield return null; // it is applied at the end of the frame
                yield return null;
            }
            IsSwitching = false;
        }
    }
}
