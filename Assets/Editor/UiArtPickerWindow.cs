using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Searchable picker for <c>art/interface</c> UI sprites: lists the install's interface art with
    /// thumbnails and returns the chosen path via a callback. Opened by the UiSpriteRef inspector.
    /// </summary>
    public sealed class UiArtPickerWindow : EditorWindow
    {
        private const int MaxShown = 80;

        private Action<string> _onPick;
        private List<string> _all;
        private string _search = "";
        private Vector2 _scroll;

        public static void Open(string current, Action<string> onPick)
        {
            var w = GetWindow<UiArtPickerWindow>(true, "Arcanum UI Art");
            w._onPick = onPick;
            w._all = EditorUiArt.InterfaceArtPaths();
            w.minSize = new Vector2(440, 520);
            if (!string.IsNullOrEmpty(current)) // seed the search from the current name
            {
                int slash = current.LastIndexOf('/');
                w._search = slash >= 0 ? current.Substring(slash + 1) : current;
            }
            w.Show();
        }

        private void OnGUI()
        {
            if (_all == null) _all = EditorUiArt.InterfaceArtPaths();

            EditorGUILayout.LabelField($"art/interface — {_all.Count} sprites in the install", EditorStyles.boldLabel);
            _search = EditorGUILayout.TextField("Search", _search);

            List<string> filtered = string.IsNullOrEmpty(_search)
                ? _all
                : _all.Where(p => p.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            EditorGUILayout.LabelField(filtered.Count <= MaxShown
                ? $"{filtered.Count} match(es)"
                : $"{filtered.Count} matches — showing the first {MaxShown}; refine the search.");

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            int shown = 0;
            foreach (string path in filtered)
            {
                if (shown++ >= MaxShown) break;
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);

                Rect tr = GUILayoutUtility.GetRect(48, 48, GUILayout.Width(48), GUILayout.Height(48));
                Sprite s = EditorUiArt.Preview(path);
                if (s != null && s.texture != null) GUI.DrawTexture(tr, s.texture, ScaleMode.ScaleToFit, true);

                // The engine interface art number (the id used in code, e.g. EditorUiArt.InterfacePath(279)) —
                // selectable so it can be copied. "—" if the sprite isn't listed in interface.mes.
                int num = EditorUiArt.InterfaceNumber(path);
                EditorGUILayout.SelectableLabel(num >= 0 ? num.ToString() : "—", GUILayout.Width(40), GUILayout.Height(48));

                string label = path.StartsWith("art/interface/") ? path.Substring("art/interface/".Length) : path;
                if (GUILayout.Button(label, GUILayout.Height(48)))
                {
                    _onPick?.Invoke(path);
                    Close();
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
