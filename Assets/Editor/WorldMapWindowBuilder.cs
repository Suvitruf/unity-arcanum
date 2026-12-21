using System.IO;
using Arcanum.Runtime.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the world-map window prefab — engine <c>wmap_ui.c</c> WORLD and CONTINENT modes — on the
    /// shared map frame (<see cref="MapWindowChrome"/>). The viewport clips a content rect the window
    /// fills with the overland image and its markers at runtime, and holds the 365×365 continent picture
    /// at the engine's {218,52}. Re-run: Arcanum/UI/Create World Map Window Prefab.
    /// </summary>
    public static class WorldMapWindowBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/WorldMapWindow.prefab";

        [MenuItem("Arcanum/UI/Create World Map Window Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            MapWindowChrome.Parts parts = MapWindowChrome.Build("WorldMapWindow");

            var content = (RectTransform)MapWindowChrome.Child("Content", parts.Viewport, typeof(RectTransform)).transform;
            content.anchorMin = content.anchorMax = content.pivot = new Vector2(0f, 1f);
            content.sizeDelta = new Vector2(2000, 2000);
            content.anchoredPosition = Vector2.zero;

            // The continent view: black canvas with the overview in the middle (wmap_ui.c:4160-4173).
            GameObject continent = MapWindowChrome.Child("Continent", parts.Viewport, typeof(RawImage));
            MapWindowChrome.Place((RectTransform)continent.transform, ContinentX - ViewportX, 0, ContinentSize, ContinentSize);
            var continentImage = continent.GetComponent<RawImage>();
            continentImage.raycastTarget = false;
            continent.SetActive(false);

            MapWindowChrome.AddNavigation(ref parts);

            // The Message Quill (cut from retail, GameplaySettings.PlayerMapNotes): no art or place for
            // its button survives, so it borrows the note marker button (art 146) between the two view
            // buttons. The window hides it unless the profile plays with map notes.
            Button quill = MapWindowChrome.AddButton("QuillButton", parts.Page, QuillX, QuillY, 23, 23, 146);
            MapNoteEditor editor = BuildNoteEditor(parts.Page);

            var window = parts.Root.AddComponent<WorldMapWindow>();
            var so = new SerializedObject(window);
            so.FindProperty("Viewport").objectReferenceValue = parts.Viewport;
            so.FindProperty("Content").objectReferenceValue = content;
            so.FindProperty("ContinentImage").objectReferenceValue = continentImage;
            so.FindProperty("CoordX").objectReferenceValue = parts.CoordX;
            so.FindProperty("CoordY").objectReferenceValue = parts.CoordY;
            so.FindProperty("MapViewButton").objectReferenceValue = parts.MapViewButton;
            so.FindProperty("ContinentButton").objectReferenceValue = parts.ContinentButton;
            so.FindProperty("TravelButton").objectReferenceValue = parts.TravelButton;
            so.FindProperty("LensButton").objectReferenceValue = parts.LensButton;
            so.FindProperty("NavigateButton").objectReferenceValue = parts.NavigateButton;
            so.FindProperty("QuillButton").objectReferenceValue = quill;
            so.FindProperty("NoteEditor").objectReferenceValue = editor;
            so.ApplyModifiedPropertiesWithoutUndo();

            Directory.CreateDirectory(Dir);
            PrefabUtility.SaveAsPrefabAsset(parts.Root, Path);
            Object.DestroyImmediate(parts.Root);
            AssetDatabase.Refresh();
            Debug.Log($"Created {Path}.");
        }

        private const int QuillX = 64, QuillY = 274;
        private const int ViewportX = 150, ContinentX = 218, ContinentSize = 365;

        // The engine's ROTWIN_TYPE_MAP_NOTE face of the HUD's rotating window, at its screen coordinates
        // (intgame.c): frame art 200 at 196,492; text frame {262,508,303,24}; Clear 201 at 396,550,
        // Cancel 202 at 511,550, Done 203 at 281,549; the marker kinds 146 / 148 / 145 at 213,509 /
        // 213,536 / 213,563. It lies over the HUD's message window, outside the map window's own frame.
        private static MapNoteEditor BuildNoteEditor(RectTransform page)
        {
            const int panelX = 196, panelY = 492;
            GameObject panel = MapWindowChrome.Child("NotePanel", page, typeof(Image), typeof(UiSpriteRef));
            var panelRt = (RectTransform)panel.transform;
            MapWindowChrome.Place(panelRt, panelX, panelY, 410, 107);
            panel.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(200);

            GameObject field = MapWindowChrome.Child("TextField", panelRt, typeof(Image));
            MapWindowChrome.Place((RectTransform)field.transform, 262 - panelX, 508 - panelY, 303, 24);
            field.GetComponent<Image>().color = Color.black;
            GameObject text = MapWindowChrome.Child("Text", field.transform, typeof(RawImage));
            MapWindowChrome.Stretch((RectTransform)text.transform);
            var textImage = text.GetComponent<RawImage>();
            textImage.raycastTarget = false;
            textImage.color = Color.white;

            Button clear = MapWindowChrome.AddButton("ClearButton", panelRt, 396 - panelX, 550 - panelY, 38, 37, 201);
            Button restore = MapWindowChrome.AddButton("CancelButton", panelRt, 511 - panelX, 550 - panelY, 38, 37, 202);
            Button done = MapWindowChrome.AddButton("DoneButton", panelRt, 281 - panelX, 549 - panelY, 38, 37, 203);
            int[] kindArt = { 146, 148, 145 };
            int[] kindY = { 509, 536, 563 };
            var kinds = new Button[kindArt.Length];
            for (int i = 0; i < kindArt.Length; i++)
                kinds[i] = MapWindowChrome.AddButton($"Kind{i}", panelRt, 213 - panelX, kindY[i] - panelY, 23, 23, kindArt[i]);

            var editor = panel.AddComponent<MapNoteEditor>();
            var so = new SerializedObject(editor);
            so.FindProperty("TextFrame").objectReferenceValue = textImage;
            so.FindProperty("ClearButton").objectReferenceValue = clear;
            so.FindProperty("RestoreButton").objectReferenceValue = restore;
            so.FindProperty("DoneButton").objectReferenceValue = done;
            SerializedProperty list = so.FindProperty("KindButtons");
            list.arraySize = kinds.Length;
            for (int i = 0; i < kinds.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = kinds[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            panel.SetActive(false);
            return editor;
        }
    }
}
