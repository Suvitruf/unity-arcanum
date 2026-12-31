using System.IO;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the logbook window prefab — the engine's two-page book on the 800×400 big window
    /// (<c>ui/logbook_ui.c</c>): the wood sidebar with the PC lens (art 264, lens circle at 25,24 — click
    /// closes), the open book (art 260 at x165), the border overlay (art 261 at 172,23), seven 2-frame tab
    /// buttons on the book's right edge (the active tab shows its pressed frame), the two page headers /
    /// content rects / <c>-N-</c> footers, and the corner page-turn arrows (art 272/273).
    /// NOTE: the engine's button tables are SCREEN coords including the 41px intgame top bar (window y =
    /// table y − 41); blit/text rects are window-relative as-is. <see cref="LogbookWindow"/> flows entries
    /// across the spread at runtime. Re-run: Arcanum/UI/Create Logbook Window Prefab.
    /// </summary>
    public static class LogbookWindowBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/LogbookWindow.prefab";
        private static readonly Color Ink = Color.black;

        // logbook_ui_tab_buttons (screen y − 41). Order = LogbookSection; 2 frames (idle/pressed).
        private static readonly (LogbookSection section, int x, int y, int art)[] Tabs =
        {
            (LogbookSection.RumorsNotes,     696, 42,  265),
            (LogbookSection.Quests,          696, 88,  267),
            (LogbookSection.Reputations,     696, 134, 271),
            (LogbookSection.BlessingsCurses, 695, 180, 266),
            (LogbookSection.KillsInjuries,   696, 226, 270),
            (LogbookSection.Background,      696, 272, 268),
            (LogbookSection.Keys,            696, 318, 269),
        };

        [MenuItem("Arcanum/UI/Create Logbook Window Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            var root = new GameObject("LogbookWindow", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var rt = (RectTransform)root.transform;
            BigWindowFrame.Apply(rt); // the engine's big window, screen {0,41,800,400}
            root.GetComponent<Canvas>().overrideSorting = true;

            // Layering per logbook_ui.c draw order: sidebar wood (264) → book (260 at x165) → border (261).
            AddImage("Sidebar", rt, 0, 0, 165, 400, 264);
            AddImage("Book", rt, 165, 0, 635, 400, 260);
            AddImage("Border", rt, 172, 23, 561, 355, 261);

            // The PC lens circle (logbook_ui_pc_lens_rect {25,24,89,89}) — clicking it closes the book.
            var view = Child("LensView", rt, typeof(RawImage), typeof(LocalMapView));
            Place((RectTransform)view.transform, 25, 24, 89, 89);
            var lens = view.GetComponent<LocalMapView>();
            lens.Target = view.GetComponent<RawImage>();
            lens.Target.uvRect = new Rect(0.125f, 0f, 0.75f, 1f);
            lens.Target.raycastTarget = false;
            lens.ZoomOut = 178f / 600f;
            Button cover = ArtButton("LensClose", rt, 25, 24, 89, 89, 198);

            // Section tabs on the book's right edge — LogbookTab switches the section; the window flips
            // the active tab's art to frame 1 (the engine's radio-group pressed state).
            var tabArts = new UiSpriteRef[7];
            foreach ((LogbookSection section, int x, int y, int art) in Tabs)
            {
                var go = Child($"Tab_{section}", rt, typeof(Image), typeof(Button), typeof(UiSpriteRef), typeof(LogbookTab));
                Place((RectTransform)go.transform, x, y, 46, 41);
                go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
                go.GetComponent<Button>().targetGraphic = go.GetComponent<Image>();
                go.GetComponent<LogbookTab>().Section = section;
                tabArts[(int)section] = go.GetComponent<UiSpriteRef>();
            }

            // Two-page spread: headers {236/482, 43, 187, 19}, content {222/468, 72, 215, 270},
            // footers {222/468, 346, 215, 15} (logbook_ui page rect tables, window-relative).
            TMP_Text leftHeader = PageText("LeftHeader", rt, 236, 43, 187, 19, 13, TextAlignmentOptions.Center, FontStyles.Bold, OriginalFont.Morph15);
            TMP_Text rightHeader = PageText("RightHeader", rt, 482, 43, 187, 19, 13, TextAlignmentOptions.Center, FontStyles.Bold, OriginalFont.Morph15);
            RectTransform leftContent = ContentRect("LeftContent", rt, 222, 72);
            RectTransform rightContent = ContentRect("RightContent", rt, 468, 72);
            TMP_Text leftFooter = PageText("LeftFooter", rt, 222, 346, 215, 15, 11, TextAlignmentOptions.Center, FontStyles.Normal);
            TMP_Text rightFooter = PageText("RightFooter", rt, 468, 346, 215, 15, 11, TextAlignmentOptions.Center, FontStyles.Normal);

            // Page-turn arrows (logbook_ui_page_buttons, screen y − 41): prev art 272, next art 273.
            Button prev = ArtButton("PrevPage", rt, 213, 36, 18, 22, 272);
            Button next = ArtButton("NextPage", rt, 675, 36, 18, 22, 273);

            // Row template (one rich-text entry), inactive — cloned into the page contents.
            var tmpl = Child("EntryTemplate", rt, typeof(TextMeshProUGUI));
            var tmplText = tmpl.GetComponent<TextMeshProUGUI>();
            SetLabel(tmplText, 12, TextAlignmentOptions.TopLeft, FontStyles.Normal);
            tmplText.textWrappingMode = TextWrappingModes.Normal;
            OriginalFont.Set(tmplText, OriginalFont.Flare12);
            tmpl.SetActive(false);

            var win = root.AddComponent<LogbookWindow>();
            var so = new SerializedObject(win);
            so.FindProperty("_leftHeader").objectReferenceValue = leftHeader;
            so.FindProperty("_rightHeader").objectReferenceValue = rightHeader;
            so.FindProperty("_leftContent").objectReferenceValue = leftContent;
            so.FindProperty("_rightContent").objectReferenceValue = rightContent;
            so.FindProperty("_leftFooter").objectReferenceValue = leftFooter;
            so.FindProperty("_rightFooter").objectReferenceValue = rightFooter;
            so.FindProperty("_prevBtn").objectReferenceValue = prev;
            so.FindProperty("_nextBtn").objectReferenceValue = next;
            so.FindProperty("_lensView").objectReferenceValue = lens;
            so.FindProperty("_lensClose").objectReferenceValue = cover;
            so.FindProperty("_entryTemplate").objectReferenceValue = tmplText;
            SerializedProperty arts = so.FindProperty("_tabArts");
            arts.arraySize = tabArts.Length;
            for (int i = 0; i < tabArts.Length; i++) arts.GetArrayElementAtIndex(i).objectReferenceValue = tabArts[i];
            so.ApplyModifiedProperties();

            Directory.CreateDirectory(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created {Path} — two-page logbook. The HUD logbook button / J open it.");
        }

        // A clipping page-content rect (the engine's 215×270 flow area) — rows are placed manually.
        private static RectTransform ContentRect(string name, Transform parent, int x, int y)
        {
            var go = Child(name, parent, typeof(RectTransform), typeof(RectMask2D));
            var rt = (RectTransform)go.transform;
            Place(rt, x, y, 215, 270);
            return rt;
        }

        private static TMP_Text PageText(string name, Transform parent, int x, int y, int w, int h,
            int fontSize, TextAlignmentOptions align, FontStyles style, int font = OriginalFont.Flare12)
        {
            var go = Child(name, parent, typeof(TextMeshProUGUI));
            Place((RectTransform)go.transform, x, y, w, h);
            var t = go.GetComponent<TextMeshProUGUI>();
            SetLabel(t, fontSize, align, style);
            OriginalFont.Set(t, font);
            return t;
        }

        private static Button ArtButton(string name, Transform parent, int x, int y, int w, int h, int art)
        {
            var go = Child(name, parent, typeof(Image), typeof(Button), typeof(UiSpriteRef));
            Place((RectTransform)go.transform, x, y, w, h);
            go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
            var btn = go.GetComponent<Button>();
            btn.targetGraphic = go.GetComponent<Image>();
            return btn;
        }

        private static void AddImage(string name, Transform parent, int x, int y, int w, int h, int art)
        {
            var go = Child(name, parent, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)go.transform, x, y, w, h);
            go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
            go.GetComponent<Image>().raycastTarget = false;
        }

        private static void SetLabel(TextMeshProUGUI t, float size, TextAlignmentOptions align, FontStyles style)
        {
            t.text = "";
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = Ink;
            t.richText = true;
            t.raycastTarget = false;
        }

        // Top-left placement inside the 800×400 window (engine window-relative coords).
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
