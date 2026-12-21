using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Fills every <see cref="UiSpriteRef"/> under a hierarchy from the player's install via
    /// <see cref="UiSpriteProvider"/>. A window calls this once it's shown (after the provider is
    /// available) so its slots get their original-art sprites at runtime.
    /// </summary>
    public static class UiSpriteBinder
    {
        public static void BindAll(GameObject root, UiSpriteProvider source)
        {
            if (root == null || source == null) return;
            UiSpriteRef[] refs = root.GetComponentsInChildren<UiSpriteRef>(true);
            for (int i = 0; i < refs.Length; i++) refs[i].Apply(source);
        }
    }
}
