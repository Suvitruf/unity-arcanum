using Arcanum.Runtime.UI;
using TMPro;

namespace Arcanum.Editor.UI
{
    /// <summary>Names the original's font for a text of a window prefab (<see cref="UiFontRef"/>). The text keeps the
    /// size it was laid out with in the project's own font, for an install without the art.</summary>
    internal static class OriginalFont
    {
        public const int Morph15 = 27, Flare12 = 229;

        public static void Set(TMP_Text text, int fontArt, bool hasShadow = false)
        {
            var font = text.gameObject.AddComponent<UiFontRef>();
            font.FontArt = fontArt;
            font.HasShadow = hasShadow;
        }
    }
}
