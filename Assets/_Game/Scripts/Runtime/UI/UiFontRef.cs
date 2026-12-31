using TMPro;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The font of the original a text is drawn with, by the number of its interface art, the way
    /// <see cref="UiSpriteRef"/> names a picture. The prefab keeps the project's own font;
    /// <see cref="UiSpriteBinder"/> puts the original's in its place from the player's install.
    /// </summary>
    [RequireComponent(typeof(TMP_Text))]
    public sealed class UiFontRef : MonoBehaviour
    {
        [Tooltip("The number of the font's interface art, e.g. 229 (flare12font) or 27 (morph15font).")]
        public int FontArt;

        [Tooltip("With the engine's shadow, a pixel to the right and down.")]
        public bool HasShadow;

        public void Apply(UiSpriteProvider source)
        {
            UiFont font = source?.GetTextFont(FontArt);
            if (font != null && TryGetComponent(out TMP_Text text)) font.Apply(text, HasShadow);
        }
    }
}
