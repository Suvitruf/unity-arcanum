using System;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// A license-clean UI sprite slot. A window prefab's <see cref="Image"/> carries the <em>original art
    /// path</em> (e.g. <c>art/interface/dialog_bg</c>) instead of a baked sprite — only the path string
    /// ships in the build. At runtime <see cref="UiSpriteBinder"/> fills the slot from the player's
    /// install via <see cref="UiSpriteProvider"/>.
    ///
    /// In the editor an installed-art preview is shown while authoring (wired by the Arcanum editor
    /// assembly via <see cref="EditorPreviewLoader"/>). The preview is a <em>runtime</em> sprite, not a
    /// persistent asset, so Unity serializes the Image's sprite as null — no Arcanum art is baked.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Image))]
    public sealed class UiSpriteRef : MonoBehaviour
    {
        [Tooltip("Art path in the install, e.g. art/interface/dialog_bg (the .art extension is optional).")]
        public string ArtPath;

        [Tooltip("Frame index for multi-Frame art.")]
        public int Frame;

        [Tooltip("9-slice Border in pixels (x=left, y=bottom, z=right, w=top). Zero = stretch the whole sprite.")]
        public Vector4 Border;

        /// <summary>Editor-only: supplies a preview sprite from the install while authoring. Null at runtime.</summary>
        public static Func<string, int, Vector4, Sprite> EditorPreviewLoader;

        /// <summary>Loads this slot's sprite from <paramref name="source"/> and applies it to the Image.</summary>
        public void Apply(UiSpriteProvider source)
        {
            if (source != null) ApplySprite(source.GetSprite(ArtPath, Frame, Border));
        }

        private void ApplySprite(Sprite s)
        {
            if (s == null || string.IsNullOrEmpty(ArtPath)) return;
            var img = GetComponent<Image>();
            img.sprite = s;
            // A Filled image (e.g. the character sheet's skill gauges, driven by fillAmount) keeps its
            // authored type — forcing Simple here silently disabled the fill and drew the bar full.
            if (img.type != Image.Type.Filled)
                img.type = Border == Vector4.zero ? Image.Type.Simple : Image.Type.Sliced;
        }

#if UNITY_EDITOR
        private void OnEnable()
        {
            if (!Application.isPlaying) PreviewInEditor();
        }

        private void OnValidate()
        {
            // Defer out of OnValidate so assigning the sprite doesn't trip "SendMessage during OnValidate".
            if (Application.isPlaying) return;
            UnityEditor.EditorApplication.delayCall += PreviewInEditor;
        }

        private void PreviewInEditor()
        {
            if (this == null || Application.isPlaying) return;
            if (EditorPreviewLoader != null && !string.IsNullOrEmpty(ArtPath))
                ApplySprite(EditorPreviewLoader(ArtPath, Frame, Border));
        }
#endif
    }
}
