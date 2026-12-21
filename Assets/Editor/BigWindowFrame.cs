using UnityEngine;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// The place of the engine's "big window" (<c>intgame_big_window_create</c>, 0x557230): screen rect
    /// {0, 41, 800, 400}, between the interface's top bar and its bottom bar. The character sheet, the
    /// inventory, the logbook and the schematics all borrow that one window
    /// (<c>intgame_big_window_lock</c>); the reading window (<c>written_ui</c>) makes its own at the same
    /// rect.
    /// </summary>
    public static class BigWindowFrame
    {
        public const int Top = 41, Width = 800, Height = 400;

        private const int ScreenHeight = 600;

        /// <summary>Sizes and places a window root. Windows are parented to a space centred on the 800×600
        /// screen, so the root hangs from its top edge, <c>300 − 41</c> above that centre.
        /// <paramref name="extraHeight"/> adds room below the engine's 400 px for a part of ours.</summary>
        public static void Apply(RectTransform root, int extraHeight = 0)
        {
            root.sizeDelta = new Vector2(Width, Height + extraHeight);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 1f);
            root.anchoredPosition = new Vector2(0, ScreenHeight / 2 - Top);
        }
    }
}
