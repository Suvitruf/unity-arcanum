using System.IO;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the fate window prefab (engine <c>fate_ui.c</c>, <c>fate_ui_create</c> 0x56FC70): art 292
    /// <c>Fate_Base</c>, 250×237, at screen (0, 41); twelve labels at x 11, y 3 + 18·row, 18 high; twelve
    /// toggle buttons, art 293 <c>FateBut</c> 18×13, at x 223, y 4 + 18·row (table 0x5CAAE8). The
    /// window does not stop the game underneath. Re-run: Arcanum/UI/Create Fate Window Prefab;
    /// registered through the skin catalog.
    /// </summary>
    public static class FateWindowBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/FateWindow.prefab";
        private const int Width = 250, Height = 237, RowStep = 18;

        [MenuItem("Arcanum/UI/Create Fate Window Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            var root = new GameObject("FateWindow", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var rt = (RectTransform)root.transform;
            // Windows hang in a space centred on the 800×600 screen: the window's top-left corner goes
            // to screen (0, 41).
            rt.sizeDelta = new Vector2(Width, Height);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(-BigWindowFrame.Width / 2, 600 / 2 - BigWindowFrame.Top);
            root.GetComponent<Canvas>().overrideSorting = true;

            var background = Child("Background", rt, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)background.transform, 0, 0, Width, Height);
            background.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(292);

            var labels = new TMP_Text[FateRules.Count];
            var buttons = new Button[FateRules.Count];
            var arts = new UiSpriteRef[FateRules.Count];
            for (int i = 0; i < FateRules.Count; i++)
            {
                var label = Child("Label" + i, rt, typeof(TextMeshProUGUI));
                Place((RectTransform)label.transform, 11, 3 + RowStep * i, 208, RowStep);
                var text = label.GetComponent<TextMeshProUGUI>();
                text.fontSize = 12;
                text.color = Color.white;
                text.alignment = TextAlignmentOptions.MidlineLeft;
                text.overflowMode = TextOverflowModes.Truncate;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.raycastTarget = false;
                labels[i] = text;

                var button = Child("Button" + i, rt, typeof(Image), typeof(UiSpriteRef), typeof(Button));
                Place((RectTransform)button.transform, 223, 4 + RowStep * i, 18, 13);
                arts[i] = button.GetComponent<UiSpriteRef>();
                arts[i].ArtPath = EditorUiArt.InterfacePath(293);
                buttons[i] = button.GetComponent<Button>();
                buttons[i].targetGraphic = button.GetComponent<Image>();
                buttons[i].navigation = new Navigation { mode = Navigation.Mode.None };
                buttons[i].transition = Selectable.Transition.None; // the two frames of the art are the button's states
            }

            var window = root.AddComponent<FateWindow>();
            var so = new SerializedObject(window);
            Fill(so, "Labels", labels);
            Fill(so, "Buttons", buttons);
            Fill(so, "ButtonArts", arts);
            so.FindProperty("_blockInteractionBehind").boolValue = false; // the game goes on under it
            so.ApplyModifiedProperties();

            Directory.CreateDirectory(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created {Path}.");
        }

        private static void Fill(SerializedObject so, string field, Object[] items)
        {
            SerializedProperty property = so.FindProperty(field);
            property.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        private static void Place(RectTransform rt, int x, int y, int w, int h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, -y);
        }

        private static GameObject Child(string name, Transform parent, params System.Type[] comps)
        {
            var go = new GameObject(name, comps);
            go.transform.SetParent(parent, false);
            return go;
        }
    }
}
