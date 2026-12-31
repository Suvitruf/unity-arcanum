using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Fills every <see cref="UiSpriteRef"/> and <see cref="UiFontRef"/> under a hierarchy from the player's
    /// install via <see cref="UiSpriteProvider"/>. A window calls this once it's shown (after the provider is
    /// available) so its slots get their original-art sprites and its texts their fonts at runtime.
    /// </summary>
    public static class UiSpriteBinder
    {
        public static void BindAll(GameObject root, UiSpriteProvider source)
        {
            if (root == null || source == null) return;
            UiSpriteRef[] refs = root.GetComponentsInChildren<UiSpriteRef>(true);
            for (int i = 0; i < refs.Length; i++) refs[i].Apply(source);
            UiFontRef[] fonts = root.GetComponentsInChildren<UiFontRef>(true);
            for (int i = 0; i < fonts.Length; i++) fonts[i].Apply(source);
        }
    }
}
