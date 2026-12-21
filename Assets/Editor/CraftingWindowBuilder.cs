using System.IO;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the schematic/crafting book prefab (engine <c>schematic_ui.c</c>): the art-365 background
    /// (800×400 big window), the PC lens {50,26,89,89} with the live view under cover 231, the
    /// discipline's picture at (222,32), name at (261,30) and description at (219,71,466,75), the
    /// drawing at (240,146), the two component slots {579,181/277, 99,67} with their discipline
    /// pictures and complexity readouts, the readiness lamp at (43,338), and the buttons — engine
    /// button tables are SCREEN coords (y − 41): prev/next art 372/373 at (204/687, 16), COMBINE art
    /// 357 at (76, 324), the 8 discipline tabs down x=707 (a radio group), and the Learned/Found view
    /// pair. Every art button is a <see cref="UiArtButton"/>: the engine's frames and sounds. Re-run:
    /// Arcanum/UI/Create Crafting Window Prefab.
    /// </summary>
    public static class CraftingWindowBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/CraftingWindow.prefab";
        private static readonly Color Ink = new Color(0.14f, 0.10f, 0.06f);

        // schematic_ui_tabs (screen y − 41): Herbology..Therapeutics, arts per the engine table.
        private static readonly (int y, int art)[] Tabs =
        {
            (17, 355), (62, 356), (107, 361), (152, 362), (197, 363), (242, 364), (287, 368), (332, 369),
        };

        [MenuItem("Arcanum/UI/Create Crafting Window Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            var root = new GameObject("CraftingWindow", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var rt = (RectTransform)root.transform;
            BigWindowFrame.Apply(rt); // the engine's big window, screen {0,41,800,400}
            root.GetComponent<Canvas>().overrideSorting = true;

            var bg = Child("Background", rt, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)bg.transform, 0, 0, 800, 400);
            bg.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(365);

            // The PC lens {50,26,89,89} (schematic_ui.c:652-660, intgame.c:4385-4476): the book's art
            // has a hole there, showing a half-scale live view of the 178×178 middle of the game view
            // under ring art 231 — the same lens as the reading screen's. A click on it closes the book.
            var view = Child("LensView", rt, typeof(RawImage), typeof(LocalMapView));
            Place((RectTransform)view.transform, 50, 26, 89, 89);
            var viewImage = view.GetComponent<RawImage>();
            viewImage.raycastTarget = false;
            viewImage.uvRect = new Rect(0.125f, 0f, 0.75f, 1f); // the square middle of the 4:3 render
            var lensView = view.GetComponent<LocalMapView>();
            lensView.Target = viewImage;
            lensView.ZoomOut = 178f / 600f;
            var lens = Child("LensClose", rt, typeof(Image), typeof(UiSpriteRef), typeof(Button));
            Place((RectTransform)lens.transform, 50, 26, 89, 89);
            lens.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(231);

            // The discipline's picture (font 370, 32 px) at (222,32), black; the window picks the glyph.
            Image techGlyph = Glyph("TechGlyph", rt, 222, 32, 32);

            // The engine's title face is CasablancaAntique30 (font 371, a 38-px line) and its text face
            // Flare12 (font 229); here TextMeshPro at their sizes, shrinking a title that would run
            // into the arrow at x 687.
            TMP_Text name = Label("Name", rt, 261, 30, 420, 38, 28);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.alignment = TextAlignmentOptions.TopLeft;
            name.enableAutoSizing = true;
            name.fontSizeMin = 16;
            name.fontSizeMax = 28;
            TMP_Text desc = Label("Desc", rt, 219, 71, 466, 75, 12);
            desc.textWrappingMode = TextWrappingModes.Normal;
            desc.overflowMode = TextOverflowModes.Ellipsis;
            desc.alignment = TextAlignmentOptions.TopLeft;
            desc.enableAutoSizing = true;
            desc.fontSizeMin = 10;
            desc.fontSizeMax = 12;

            // The schematic drawing (dynamic interface art — the window binds it per page).
            var drawing = Child("Drawing", rt, typeof(Image));
            Place((RectTransform)drawing.transform, 240, 146, 220, 180);
            drawing.GetComponent<Image>().raycastTarget = false;
            drawing.GetComponent<Image>().enabled = false;

            // Component slots (schematic_ui_component_rects) + requirement readouts.
            var slotBg = new Image[2];
            var slotItem = new Image[2];
            var slotReq = new TMP_Text[2];
            var slotGlyph = new Image[2];
            var slotHover = new UiHover[2];
            int[] slotY = { 181, 277 };
            for (int i = 0; i < 2; i++)
            {
                var slot = Child($"Slot{i}", rt, typeof(Image));
                Place((RectTransform)slot.transform, 579, slotY[i], 99, 67);
                slotBg[i] = slot.GetComponent<Image>();
                slotBg[i].enabled = false;
                // The component's art, centred in the slot (the window fits it). The rollover belongs
                // to the whole 99×67 slot — the engine's invisible button (schematic_ui.c:636-648) —,
                // not to the art, which is smaller.
                var hover = Child($"Slot{i}Hover", slot.transform, typeof(Image), typeof(UiHover));
                var hoverRt = (RectTransform)hover.transform;
                hoverRt.anchorMin = Vector2.zero;
                hoverRt.anchorMax = Vector2.one;
                hoverRt.offsetMin = hoverRt.offsetMax = Vector2.zero;
                hover.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0f);
                slotHover[i] = hover.GetComponent<UiHover>();
                var item = Child($"Slot{i}Item", slot.transform, typeof(Image));
                var itemRt = (RectTransform)item.transform;
                itemRt.anchorMin = itemRt.anchorMax = itemRt.pivot = new Vector2(0.5f, 0.5f);
                itemRt.anchoredPosition = Vector2.zero;
                itemRt.sizeDelta = new Vector2(99, 67);
                slotItem[i] = item.GetComponent<Image>();
                slotItem[i].color = Color.clear;
                slotItem[i].raycastTarget = false;
                // The discipline the component asks its expertise in (font 300, 17 px, at {583, y+1}).
                slotGlyph[i] = Glyph($"Slot{i}Glyph", rt, 583, slotY[i] + 1, 17);
                // Required expertise: the bare number, in ink (engine font 229 at {658, y+51}).
                slotReq[i] = Label($"Slot{i}Req", rt, 658, slotY[i] + 51, 50, 14, 12);
                slotReq[i].color = Color.black;
            }

            // Readiness lamp (blit dst 43,338 — window-relative as-is).
            var readiness = Child("Readiness", rt, typeof(Image));
            Place((RectTransform)readiness.transform, 43, 338, 32, 32);
            readiness.GetComponent<Image>().raycastTarget = false;
            readiness.GetComponent<Image>().enabled = false;

            UiArtButton combine = ArtButton("Combine", rt, 76, 324, 357);
            UiArtButton prev = ArtButton("Prev", rt, 204, 16, 372);
            UiArtButton next = ArtButton("Next", rt, 687, 16, 373);

            // The eight tabs are one radio group (schematic_ui.c:618-625): the current one stays pressed.
            var tabs = new UiArtButton[8];
            for (int i = 0; i < 8; i++)
            {
                tabs[i] = ArtButton($"Tech{i}", rt, 707, Tabs[i].y, Tabs[i].art);
                tabs[i].IsRadio = true;
            }

            // Learned / Found view pair (engine art 6 at x=29, screen y 201/289). Plain buttons in
            // retail — nothing marks the view shown (0x56D3B3 makes one radio group, the tabs).
            UiArtButton learned = ArtButton("Learned", rt, 29, 160, 6);
            UiArtButton found = ArtButton("Found", rt, 29, 248, 6);

            var win = root.AddComponent<CraftingWindow>();
            var so = new SerializedObject(win);
            so.FindProperty("_nameText").objectReferenceValue = name;
            so.FindProperty("_descText").objectReferenceValue = desc;
            so.FindProperty("_drawing").objectReferenceValue = drawing.GetComponent<Image>();
            so.FindProperty("_readiness").objectReferenceValue = readiness.GetComponent<Image>();
            so.FindProperty("_combineBtn").objectReferenceValue = combine;
            so.FindProperty("_prevBtn").objectReferenceValue = prev;
            so.FindProperty("_nextBtn").objectReferenceValue = next;
            so.FindProperty("_learnedBtn").objectReferenceValue = learned;
            so.FindProperty("_foundBtn").objectReferenceValue = found;
            so.FindProperty("_lensClose").objectReferenceValue = lens.GetComponent<Button>();
            so.FindProperty("TechGlyph").objectReferenceValue = techGlyph;
            FillArray(so, "SlotGlyphs", slotGlyph);
            FillArray(so, "SlotHovers", slotHover);
            FillArray(so, "_slotBg", slotBg);
            FillArray(so, "_slotItem", slotItem);
            FillArray(so, "_slotReq", slotReq);
            FillArray(so, "_techTabs", tabs);
            so.ApplyModifiedProperties();

            Directory.CreateDirectory(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created {Path} — the HUD schematics button / T opens it.");
        }

        private static void FillArray(SerializedObject so, string field, Object[] values)
        {
            SerializedProperty prop = so.FindProperty(field);
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        // An engine button: the art's frames by state and the two button sounds (UiArtButton); the
        // window sizes it to its art.
        private static UiArtButton ArtButton(string name, Transform parent, int x, int y, int artNum)
        {
            var go = Child(name, parent, typeof(Image), typeof(UiSpriteRef), typeof(UiArtButton));
            Place((RectTransform)go.transform, x, y, 26, 26);
            go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(artNum);
            return go.GetComponent<UiArtButton>();
        }

        // A place for one glyph of an icon font, drawn in the book's black ink.
        private static Image Glyph(string name, Transform parent, int x, int y, int size)
        {
            var go = Child(name, parent, typeof(Image));
            Place((RectTransform)go.transform, x, y, size, size);
            var image = go.GetComponent<Image>();
            image.color = Color.black;
            image.raycastTarget = false;
            image.enabled = false;
            return image;
        }

        private static TMP_Text Label(string name, Transform parent, int x, int y, int w, int h, int fontSize)
        {
            var go = Child(name, parent, typeof(TextMeshProUGUI));
            Place((RectTransform)go.transform, x, y, w, h);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.fontSize = fontSize;
            t.color = Ink;
            t.raycastTarget = false;
            return t;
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
