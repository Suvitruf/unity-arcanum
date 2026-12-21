using System.IO;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the character-creation window prefab — the engine's main-menu NEW_CHAR screen on art 765
    /// (<c>CreateCharacterBase.ART</c>, an <b>800×400</b> big-window; regions measured off the shipped
    /// art): portrait interior (95,27,128,128) flanked by the Big_Grn arrow sockets, the name band at
    /// (39,184,244,22), three stepper bands with end sockets at y 241/291/341, the Initial Stats panel
    /// interior (350,26..126) and the description panel (350,162..372). A 60px strip below the art holds
    /// the pregame bottom-bar buttons: BackBut 323, and NextBut 321 (to allocation).
    /// Re-run: Arcanum/UI/Create Character Creation Window Prefab; the skin catalog registers it (UiSkinCatalogBuilder).
    /// </summary>
    public static class CharacterCreationBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/CharacterCreationWindow.prefab";
        private static readonly Color Parchment = new Color(0.91f, 0.85f, 0.69f);
        private static readonly Color Dim = new Color(0.78f, 0.72f, 0.58f);

        [MenuItem("Arcanum/UI/Create Character Creation Window Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            var root = new GameObject("CharacterCreationWindow", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var rt = (RectTransform)root.transform;
            rt.sizeDelta = new Vector2(800, 460); // art 400 + the 60px bottom button strip
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            root.GetComponent<Canvas>().overrideSorting = true;

            var bg = Child("Background", rt, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)bg.transform, 0, 0, 800, 400);
            bg.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(765);

            var preview = Child("PregenBackground", rt, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)preview.transform, 0, 0, 800, 400);
            preview.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(766);
            preview.SetActive(false);

            var strip = Child("BottomStrip", rt, typeof(Image));
            Place((RectTransform)strip.transform, 0, 400, 800, 60);
            strip.GetComponent<Image>().color = new Color(0.09f, 0.06f, 0.04f, 0.92f);

            // Portrait interior (measured: x 95..223, y 27..155 — exactly 128×128, the _b portrait size)
            // with the Big_Grn arrows in the round sockets flanking the frame.
            var portrait = Child("Portrait", rt, typeof(Image));
            Place((RectTransform)portrait.transform, 95, 27, 128, 128);
            portrait.GetComponent<Image>().raycastTarget = false;
            portrait.GetComponent<Image>().enabled = false;
            Button portraitPrev = ArtButton("PortraitPrev", rt, 44, 74, 283, 34, 34);
            Button portraitNext = ArtButton("PortraitNext", rt, 234, 74, 284, 34, 34);

            // Name band (measured y 184..205, x 39..283).
            TMP_InputField nameInput = InputField("Name", rt, 48, 184, 226, 21);

            // Stepper bands (measured y 241..262 / 291..312 / 341..362) with round end sockets.
            Image genderArea = HoverArea("GenderArea", rt, 231, 39);
            Image raceArea = HoverArea("RaceArea", rt, 281, 40);
            TMP_Text genderText = RowLabel("Gender", rt, 242);
            (Button genderPrev, Button genderNext) = RowArrows("Gender", rt, 243);
            TMP_Text raceText = RowLabel("Race", rt, 292);
            (Button racePrev, Button raceNext) = RowArrows("Race", rt, 293);
            TMP_Text bgText = RowLabel("Background", rt, 342);
            (Button bgPrev, Button bgNext) = RowArrows("Background", rt, 343);

            // ── Initial Stats panel (interior ~350..770 × 26..126) — the retail layout: title, primaries
            // in two columns (ST CN DX BE / IN WP PE CH), the derived block in two more.
            TMP_Text statsTitle = Label("StatsTitle", rt, 355, 28, 410, 16, 13, Parchment);
            statsTitle.alignment = TextAlignmentOptions.Center;
            statsTitle.fontStyle = FontStyles.Bold;

            var statValues = new TMP_Text[8];
            var labels = new TMP_Text[15];
            // Column 1: ST CN DX BE · column 2: IN WP PE CH (retail order; array indexed by Stat enum).
            var col1 = new[] { Arcanum.Runtime.Character.Stat.Strength, Arcanum.Runtime.Character.Stat.Constitution,
                               Arcanum.Runtime.Character.Stat.Dexterity, Arcanum.Runtime.Character.Stat.Beauty };
            var col2 = new[] { Arcanum.Runtime.Character.Stat.Intelligence, Arcanum.Runtime.Character.Stat.Willpower,
                               Arcanum.Runtime.Character.Stat.Perception, Arcanum.Runtime.Character.Stat.Charisma };
            for (int row = 0; row < 4; row++)
            {
                int y = 48 + 18 * row;
                labels[(int)col1[row]] = Label($"StatC1R{row}Lbl", rt, 350, y, 30, 14, 11, Dim);
                statValues[(int)col1[row]] = Label($"StatC1R{row}Val", rt, 380, y, 26, 14, 11, Parchment);
                labels[(int)col2[row]] = Label($"StatC2R{row}Lbl", rt, 410, y, 30, 14, 11, Dim);
                statValues[(int)col2[row]] = Label($"StatC2R{row}Val", rt, 440, y, 26, 14, 11, Parchment);
            }

            // Derived block (stat.c): Carry Weight / Damage Bonus / AC Adjustment / Speed, then
            // Heal Rate / Poison Recovery / Reaction Modifier — retail's two right columns.
            var derived = new TMP_Text[7];
            for (int i = 0; i < 4; i++)
            {
                labels[i + 8] = Label($"Der{i}Lbl", rt, 472, 48 + 18 * i, 105, 14, 11, Dim);
                derived[i] = Label($"Der{i}Val", rt, 577, 48 + 18 * i, 35, 14, 11, Parchment);
            }
            for (int i = 4; i < 7; i++)
            {
                labels[i + 8] = Label($"Der{i}Lbl", rt, 618, 48 + 18 * (i - 4), 120, 14, 11, Dim);
                derived[i] = Label($"Der{i}Val", rt, 738, 48 + 18 * (i - 4), 30, 14, 11, Parchment);
            }
            // ── Description panel (interior ~350..775 × 162..372): "Race" text or the background blurb.
            TMP_Text descTitle = Label("DescTitle", rt, 355, 166, 410, 18, 14, Parchment);
            descTitle.alignment = TextAlignmentOptions.Center;
            descTitle.fontStyle = FontStyles.Bold;
            TMP_Text descBody = Label("DescBody", rt, 358, 190, 404, 178, 12, Dim);
            descBody.textWrappingMode = TextWrappingModes.Normal;
            descBody.overflowMode = TextOverflowModes.Ellipsis;
            descBody.alignment = TextAlignmentOptions.TopLeft;

            // ── Bottom strip: the pregame bar's BackBut / NextBut.
            Button back = ArtButton("Back", rt, 84, 406, 323, 62, 48);
            Button next = ArtButton("Next", rt, 654, 406, 321, 62, 48);

            var win = root.AddComponent<CharacterCreationWindow>();
            var so = new SerializedObject(win);
            so.FindProperty("CustomArt").objectReferenceValue = bg;
            so.FindProperty("PregenArt").objectReferenceValue = preview;
            so.FindProperty("_nameInput").objectReferenceValue = nameInput;
            so.FindProperty("_genderText").objectReferenceValue = genderText;
            so.FindProperty("_raceText").objectReferenceValue = raceText;
            so.FindProperty("_bgText").objectReferenceValue = bgText;
            so.FindProperty("_statsTitle").objectReferenceValue = statsTitle;
            so.FindProperty("_descTitle").objectReferenceValue = descTitle;
            so.FindProperty("_descBody").objectReferenceValue = descBody;
            so.FindProperty("_portrait").objectReferenceValue = portrait.GetComponent<Image>();
            so.FindProperty("_portraitPrev").objectReferenceValue = portraitPrev;
            so.FindProperty("_portraitNext").objectReferenceValue = portraitNext;
            so.FindProperty("_genderPrev").objectReferenceValue = genderPrev;
            so.FindProperty("_genderNext").objectReferenceValue = genderNext;
            so.FindProperty("_racePrev").objectReferenceValue = racePrev;
            so.FindProperty("_raceNext").objectReferenceValue = raceNext;
            so.FindProperty("_bgPrev").objectReferenceValue = bgPrev;
            so.FindProperty("_bgNext").objectReferenceValue = bgNext;
            so.FindProperty("_doneBtn").objectReferenceValue = next;
            so.FindProperty("_backBtn").objectReferenceValue = back;
            so.FindProperty("GenderArea").objectReferenceValue = genderArea;
            so.FindProperty("RaceArea").objectReferenceValue = raceArea;
            FillArray(so, "StatLabels", labels);
            FillArray(so, "_statValues", statValues);
            FillArray(so, "_derivedValues", derived);
            so.ApplyModifiedProperties();

            Directory.CreateDirectory(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created {Path} — opens on a new game.");
        }

        private static void FillArray(SerializedObject so, string field, Object[] values)
        {
            SerializedProperty prop = so.FindProperty(field);
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static Image HoverArea(string name, Transform parent, int y, int height)
        {
            var image = Child(name, parent, typeof(Image)).GetComponent<Image>();
            Place(image.rectTransform, 22, y, 276, height);
            image.color = Color.clear;
            return image;
        }

        private static TMP_Text RowLabel(string name, Transform parent, int y)
        {
            TMP_Text t = Label(name + "Text", parent, 70, y, 182, 20, 14, Parchment);
            t.alignment = TextAlignmentOptions.Center;
            t.fontStyle = FontStyles.Bold;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.enableAutoSizing = true;
            t.fontSizeMin = 9;
            t.fontSizeMax = 14;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        private static (Button, Button) RowArrows(string name, Transform parent, int y)
        {
            // The bands' round end sockets (measured ~x 40..66 and 256..282).
            Button prev = ArtButton(name + "Prev", parent, 44, y + 1, 757, 18, 18);
            Button next = ArtButton(name + "Next", parent, 260, y + 1, 758, 18, 18);
            return (prev, next);
        }

        private static TMP_InputField InputField(string name, Transform parent, int x, int y, int w, int h)
        {
            var go = Child(name, parent, typeof(Image), typeof(TMP_InputField));
            Place((RectTransform)go.transform, x, y, w, h);
            go.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f); // the band art IS the backdrop

            var area = Child("TextArea", go.transform, typeof(RectTransform), typeof(RectMask2D));
            Stretch((RectTransform)area.transform, 4, 1);
            var textGo = Child("Text", area.transform, typeof(TextMeshProUGUI));
            Stretch((RectTransform)textGo.transform, 0, 0);
            var text = textGo.GetComponent<TextMeshProUGUI>();
            text.fontSize = 14;
            text.color = Parchment;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;

            var input = go.GetComponent<TMP_InputField>();
            input.textViewport = (RectTransform)area.transform;
            input.textComponent = text;
            input.characterLimit = 23; // the engine's name buffer (mainmenu_ui_textedit_buffer)
            return input;
        }

        private static Button ArtButton(string name, Transform parent, int x, int y, int artNum, int w, int h)
        {
            var go = Child(name, parent, typeof(Image), typeof(Button), typeof(UiSpriteRef));
            Place((RectTransform)go.transform, x, y, w, h);
            go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(artNum);
            var btn = go.GetComponent<Button>();
            btn.targetGraphic = go.GetComponent<Image>();
            return btn;
        }

        private static TMP_Text Label(string name, Transform parent, int x, int y, int w, int h, int fontSize, Color color)
        {
            var go = Child(name, parent, typeof(TextMeshProUGUI));
            Place((RectTransform)go.transform, x, y, w, h);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.fontSize = fontSize;
            t.color = color;
            t.raycastTarget = false;
            return t;
        }

        private static void Place(RectTransform rt, int x, int y, int w, int h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, -y);
        }

        private static void Stretch(RectTransform rt, int padX, int padY)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padX, padY);
            rt.offsetMax = new Vector2(-padX, -padY);
        }

        private static GameObject Child(string name, Transform parent, params System.Type[] comps)
        {
            var go = new GameObject(name, comps);
            go.transform.SetParent(parent, false);
            return go;
        }
    }
}
