using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The open fonts that stand for those of the original (<c>Assets/_Game/Fonts</c>). The original's are pictures of
    /// letters a dozen pixels tall and look it on a large screen; the player who wants them all the same has
    /// <see cref="ClientSettings.OriginalFonts"/>.
    /// </summary>
    public static class OpenFonts
    {
        private const int Morph15 = 27;

        /// <summary>The font for an interface art number. The one with the ornate capitals has a face with small capitals of
        /// its own, everything else is plain text.</summary>
        public static Font For(int fontArt) => Resources.Load<Font>("Fonts/" + (fontArt == Morph15 ? "AlegreyaSC-Regular" : "AlegreyaSans-Bold"));
    }
}
