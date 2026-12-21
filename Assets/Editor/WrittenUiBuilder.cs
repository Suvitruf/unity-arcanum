using System.IO;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the written-item reading window prefab (engine <c>written_ui.c</c>): an 800×400 big window —
    /// sidebar art 494 at x0, the per-type background at x132 (bound at runtime: book 477 / note 489 /
    /// newspaper 487 or Vendigroth 817 / telegram 491 / plaque 633 / image = the art itself). All content
    /// rects and element positions are the engine's exact window coordinates (0x5CA4F8–0x5CA728).
    /// The window sits at screen y=41, over the game view only, like the engine's. A newspaper's text
    /// is drawn at runtime with the engine's bitmap fonts into one full-window image; the other types
    /// approximate those fonts with TMP sizes. Re-run: Arcanum/UI/Create Written Window
    /// Prefab; registered through the skin catalog.
    /// </summary>
    public static class WrittenUiBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/WrittenWindow.prefab";

        private static readonly Color Ink = new Color(0.08f, 0.06f, 0.04f); // "black" print

        [MenuItem("Arcanum/UI/Create Written Window Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            var root = new GameObject("WrittenWindow", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var rt = (RectTransform)root.transform;
            // written_ui_frame {0,41,800,400}: between the top and the bottom bar of the interface.
            BigWindowFrame.Apply(rt);
            root.GetComponent<Canvas>().overrideSorting = true;

            // Sidebar art 494 (written_ui.c:574) + the runtime-bound type background at (132,0).
            AddArt("Sidebar", rt, 0, 0, 132, 400, 494);
            var bg = Child("Background", rt, typeof(Image));
            Place((RectTransform)bg.transform, 132, 0, 668, 400);
            bg.GetComponent<Image>().raycastTarget = false;

            // The PC lens {25,24,89,89} (written_ui.c:576-586): the sidebar art has a hole there, showing
            // a half-scale live view of the 178×178 middle of the game view under ring art 231. A click
            // on it closes the window.
            var view = Child("LensView", rt, typeof(RawImage), typeof(LocalMapView));
            Place((RectTransform)view.transform, 25, 24, 89, 89);
            var viewImage = view.GetComponent<RawImage>();
            viewImage.raycastTarget = false;
            viewImage.uvRect = new Rect(0.125f, 0f, 0.75f, 1f); // the square middle of the 4:3 render
            var lensView = view.GetComponent<LocalMapView>();
            lensView.Target = viewImage;
            lensView.ZoomOut = 178f / 600f;
            var lens = Child("LensClose", rt, typeof(Image), typeof(UiSpriteRef), typeof(Button));
            Place((RectTransform)lens.transform, 25, 24, 89, 89);
            lens.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(231);

            // ── BOOK: two 200×290 pages + page-turn buttons 495/496 at window (213,36)/(675,36).
            var bookGroup = Group(rt, "BookGroup");
            TMP_Text bookLeft = Text("PageLeft", bookGroup, 227, 57, 200, 290, 16, Ink);
            TMP_Text bookRight = Text("PageRight", bookGroup, 476, 57, 200, 290, 16, Ink);
            Button prev = ArtButton("Prev", bookGroup, 213, 36, 18, 22, 495);
            Button next = ArtButton("Next", bookGroup, 675, 36, 18, 22, 496);

            // ── NOTE: one column {349,49,215,300}.
            var noteGroup = Group(rt, "NoteGroup");
            TMP_Text note = Text("Note", noteGroup, 349, 49, 215, 300, 16, Ink);

            // ── TELEGRAM: 11 decorative header elements (0x5CA538), disclaimer {335,90,234,20},
            //    body {327,126,250,240}. Font 481 ≈ 9pt, 479 ≈ 12pt, body 480 ≈ 13pt.
            var telegramGroup = Group(rt, "TelegramGroup");
            (int font, int x, int y, char align)[] tele =
            {
                (481, 342, 35, 'C'), (481, 342, 41, 'C'), (481, 321, 50, 'L'), (481, 321, 59, 'L'),
                (481, 321, 68, 'L'), (479, 450, 36, 'C'), (479, 450, 61, 'C'), (481, 558, 35, 'C'),
                (481, 539, 50, 'L'), (481, 539, 60, 'L'), (481, 539, 69, 'L'),
            };
            var teleHeaders = new TMP_Text[tele.Length];
            for (int i = 0; i < tele.Length; i++)
                teleHeaders[i] = Element($"TeleHeader{i}", telegramGroup, tele[i].x, tele[i].y,
                    tele[i].align, tele[i].font == 479 ? 12 : 9, Ink);
            TMP_Text disclaimer = Text("Disclaimer", telegramGroup, 335, 90, 234, 20, 8, Ink);
            TMP_Text teleBody = Text("Body", telegramGroup, 327, 126, 250, 240, 13, Ink);

            // ── NEWSPAPER: the masthead, the headline and the four columns are composed at runtime
            //    (NewspaperLayout) with the engine's fonts onto one image covering the window.
            var newsGroup = Group(rt, "NewsGroup");
            var newsCanvas = Child("Page", newsGroup, typeof(RawImage));
            Place((RectTransform)newsCanvas.transform, 0, 0, 800, 400);
            newsCanvas.GetComponent<RawImage>().raycastTarget = false;
            newsCanvas.GetComponent<RawImage>().color = Color.white;

            // ── PLAQUE: one big pane {269,40,428,327}, WHITE text (written_ui.c:1044).
            var plaqueGroup = Group(rt, "PlaqueGroup");
            TMP_Text plaque = Text("Plaque", plaqueGroup, 269, 40, 428, 327, 20, Color.white);

            var win = root.AddComponent<WrittenWindow>();
            var so = new SerializedObject(win);
            so.FindProperty("_background").objectReferenceValue = bg.GetComponent<Image>();
            so.FindProperty("_bookGroup").objectReferenceValue = bookGroup.gameObject;
            so.FindProperty("_noteGroup").objectReferenceValue = noteGroup.gameObject;
            so.FindProperty("_telegramGroup").objectReferenceValue = telegramGroup.gameObject;
            so.FindProperty("_newsGroup").objectReferenceValue = newsGroup.gameObject;
            so.FindProperty("_plaqueGroup").objectReferenceValue = plaqueGroup.gameObject;
            so.FindProperty("_bookLeft").objectReferenceValue = bookLeft;
            so.FindProperty("_bookRight").objectReferenceValue = bookRight;
            so.FindProperty("_prevBtn").objectReferenceValue = prev;
            so.FindProperty("_nextBtn").objectReferenceValue = next;
            so.FindProperty("_note").objectReferenceValue = note;
            FillArray(so, "_telegramHeaders", teleHeaders);
            so.FindProperty("_telegramDisclaimer").objectReferenceValue = disclaimer;
            so.FindProperty("_telegramBody").objectReferenceValue = teleBody;
            so.FindProperty("_newsCanvas").objectReferenceValue = newsCanvas.GetComponent<RawImage>();
            so.FindProperty("_plaque").objectReferenceValue = plaque;
            so.FindProperty("_lensClose").objectReferenceValue = lens.GetComponent<Button>();
            so.ApplyModifiedProperties();

            Directory.CreateDirectory(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created {Path}.");
        }

        private static void FillArray(SerializedObject so, string field, TMP_Text[] items)
        {
            SerializedProperty p = so.FindProperty(field);
            p.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++)
                p.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        private static Transform Group(RectTransform rt, string name)
        {
            var go = Child(name, rt, typeof(RectTransform));
            Place((RectTransform)go.transform, 0, 0, 800, 400);
            go.SetActive(false);
            return go.transform;
        }

        // A one-line decorative element anchored at the engine's (x, y): centered elements center on x,
        // right-aligned end at x, left-aligned start at x.
        private static TMP_Text Element(string name, Transform parent, int x, int y, char align, int size, Color color)
        {
            const int w = 150, h = 18;
            int left = align == 'C' ? x - w / 2 : align == 'R' ? x - w : x;
            TMP_Text t = Text(name, parent, left, y - 2, w, h, size, color);
            t.alignment = align == 'C' ? TextAlignmentOptions.Top
                : align == 'R' ? TextAlignmentOptions.TopRight : TextAlignmentOptions.TopLeft;
            return t;
        }

        private static TMP_Text Text(string name, Transform parent, int x, int y, int w, int h, int size, Color color)
        {
            var go = Child(name, parent, typeof(TextMeshProUGUI));
            Place((RectTransform)go.transform, x, y, w, h);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAlignmentOptions.TopLeft;
            t.overflowMode = TextOverflowModes.Truncate;
            t.richText = true;
            t.raycastTarget = false;
            return t;
        }

        private static void AddArt(string name, Transform parent, int x, int y, int w, int h, int artNum)
        {
            var go = Child(name, parent, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)go.transform, x, y, w, h);
            go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(artNum);
            go.GetComponent<Image>().raycastTarget = false;
        }

        private static Button ArtButton(string name, Transform parent, int x, int y, int w, int h, int artNum)
        {
            var go = Child(name, parent, typeof(Image), typeof(UiSpriteRef), typeof(Button));
            Place((RectTransform)go.transform, x, y, w, h);
            go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(artNum);
            return go.GetComponent<Button>();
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
