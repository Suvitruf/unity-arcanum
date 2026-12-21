using System;
using Arcanum.Runtime.UI;
using UnityEditor;
using UnityEngine;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Inspector for <see cref="UiSpriteRef"/>: the default fields plus a "Browse art/interface…" button
    /// (opens the searchable picker) and a preview of the currently-referenced art.
    /// </summary>
    [CustomEditor(typeof(UiSpriteRef))]
    public sealed class UiSpriteRefEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var t = (UiSpriteRef)target;

            if (GUILayout.Button("Browse art/interface…"))
            {
                UiArtPickerWindow.Open(t.ArtPath, picked =>
                {
                    if (t == null) return;
                    var so = new SerializedObject(t);
                    so.FindProperty("ArtPath").stringValue = StripExt(picked);
                    so.ApplyModifiedProperties(); // registers undo + fires OnValidate → refreshes the preview
                });
            }

            if (!string.IsNullOrEmpty(t.ArtPath))
            {
                Sprite s = EditorUiArt.Preview(t.ArtPath);
                if (s != null && s.texture != null)
                {
                    Rect r = GUILayoutUtility.GetRect(0, 120, GUILayout.ExpandWidth(true));
                    GUI.DrawTexture(r, s.texture, ScaleMode.ScaleToFit, true);
                }
                else
                {
                    EditorGUILayout.HelpBox($"No sprite found for '{t.ArtPath}'.", MessageType.Warning);
                }
            }
        }

        private static string StripExt(string p)
            => p.EndsWith(".art", StringComparison.OrdinalIgnoreCase) ? p.Substring(0, p.Length - 4) : p;
    }
}
