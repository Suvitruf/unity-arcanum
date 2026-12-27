using System.IO;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the in-game main menu prefab (engine <c>mainmenu_ui.c</c> <c>MM_TYPE_IN_PLAY</c>): the
    /// 800×600 mirror-frame background (interface art #329, <c>MainMenuBack.ART</c>) with the five text
    /// options centered at x=410, y 143..343 (50px pitch — <c>mainmenu_ui_mainmenu_in_play_buttons</c>),
    /// plus an Options page (audio volume sliders, gameplay toggles) swapped in place of the button list
    /// and a Controls page (the key list, <see cref="ControlsPage"/>) behind it. Labels are placeholders
    /// here; the window rebinds them from <c>mes/mainmenu.mes</c> at runtime.
    /// Re-run: Arcanum/UI/Create Main Menu Prefab.
    /// </summary>
    public static class MainMenuBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/MainMenuWindow.prefab";

        private static readonly Color Parchment = new Color(0.85f, 0.78f, 0.63f);
        private static readonly Color ParchmentBright = new Color(1f, 0.95f, 0.8f);
        private static readonly Color Gold = new Color(1f, 0.84f, 0.4f);

        private static readonly string[] Fallbacks = { "Save Game", "Load Game", "Options", "Quit Game", "Continue" };

        [MenuItem("Arcanum/UI/Create Main Menu Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            var root = new GameObject("MainMenuWindow", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var rt = (RectTransform)root.transform;
            rt.sizeDelta = new Vector2(800, 600);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            root.GetComponent<Canvas>().overrideSorting = true;

            // The full-screen mirror-frame background (MainMenuBack.ART).
            var bg = Child("Background", rt, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)bg.transform, 0, 0, 800, 600);
            bg.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(329);

            // ── Main page: the five engine text buttons, centered at x=410 (in the frame).
            var mainPage = Child("MainPage", rt, typeof(RectTransform));
            Place((RectTransform)mainPage.transform, 0, 0, 800, 600);
            var buttons = new Button[5];
            var labels = new TMP_Text[5];
            for (int i = 0; i < 5; i++)
                (buttons[i], labels[i]) = TextButton($"Option{i}", mainPage.transform, 410, 143 + 50 * i, Fallbacks[i], 30);

            TMP_Text status = Label("Status", mainPage.transform, 410, 420, 360, 22, 15);
            status.alignment = TextAlignmentOptions.Center;
            status.color = new Color(0.7f, 1f, 0.7f);

            // ── Options page (in place of the list): audio sliders + back.
            var optionsPage = Child("OptionsPage", rt, typeof(RectTransform));
            Place((RectTransform)optionsPage.transform, 0, 0, 800, 600);
            TMP_Text optTitle = Label("Title", optionsPage.transform, 410, 100, 300, 34, 28);
            optTitle.alignment = TextAlignmentOptions.Center;
            optTitle.text = "Options";
            optTitle.color = Gold;

            Slider effects = LabeledSlider(optionsPage.transform, "Effects Volume", 136);
            Slider music = LabeledSlider(optionsPage.transform, "Music Volume", 181);
            // Twelve rows of 18 px between the sliders and the buttons.
            int Row(int index) => 226 + 18 * index;
            Toggle autoAttack = LabeledToggle(optionsPage.transform, "Auto attack", Row(0));
            Toggle alwaysRun = LabeledToggle(optionsPage.transform, "Always run", Row(1));
            // The engine's own options (options_ui.mes 204 and 107), on by default as in retail.
            Toggle combatTaunts = LabeledToggle(optionsPage.transform, "Combat taunts", Row(2));
            Toggle followerSkills = LabeledToggle(optionsPage.transform, "Follower skills", Row(3));
            // Gameplay divergence toggles (per-profile defaults in GameplaySettings).
            Toggle scripted = LabeledToggle(optionsPage.transform, "Scripted damage gives XP", Row(4));
            Toggle mapNotes = LabeledToggle(optionsPage.transform, "World map notes", Row(5));
            Toggle mapZoom = LabeledToggle(optionsPage.transform, "World map zoom (wheel)", Row(6));
            Toggle wideLens = LabeledToggle(optionsPage.transform, "Wide lens and smooth map", Row(7));
            Toggle questNotices = LabeledToggle(optionsPage.transform, "Quest and party notices", Row(8));
            Toggle groundItems = LabeledToggle(optionsPage.transform, "Ground item labels (Alt, LT)", Row(9));
            Toggle extraCombatHud = LabeledToggle(optionsPage.transform, "Extra combat HUD", Row(10));
            // Interface choice (client-side, default OFF = the original interface — UiSkinSettings).
            Toggle modernUi = LabeledToggle(optionsPage.transform, "Modern interface (on next load)", Row(11));
            (Button controls, _) = TextButton("Controls", optionsPage.transform, 335, 444, "Controls", 20, 90);
            (Button display, _) = TextButton("Display", optionsPage.transform, 420, 444, "Display", 20, 74);
            (Button back, _) = TextButton("Back", optionsPage.transform, 495, 444, "Back", 20, 54);
            optionsPage.SetActive(false);

            ControlsPage controlsPage = BuildControlsPage(rt, out Button controlsBack);
            DisplayPage displayPage = BuildDisplayPage(rt, out Button displayBack);

            var win = root.AddComponent<MainMenuWindow>();
            var so = new SerializedObject(win);
            SerializedProperty btns = so.FindProperty("_buttons");
            SerializedProperty lbls = so.FindProperty("_labels");
            btns.arraySize = lbls.arraySize = 5;
            for (int i = 0; i < 5; i++)
            {
                btns.GetArrayElementAtIndex(i).objectReferenceValue = buttons[i];
                lbls.GetArrayElementAtIndex(i).objectReferenceValue = labels[i];
            }
            so.FindProperty("_mainPage").objectReferenceValue = mainPage;
            so.FindProperty("_optionsPage").objectReferenceValue = optionsPage;
            so.FindProperty("_effectsSlider").objectReferenceValue = effects;
            so.FindProperty("_musicSlider").objectReferenceValue = music;
            so.FindProperty("AutoAttackToggle").objectReferenceValue = autoAttack;
            so.FindProperty("AlwaysRunToggle").objectReferenceValue = alwaysRun;
            so.FindProperty("_scriptedKillsToggle").objectReferenceValue = scripted;
            so.FindProperty("_mapNotesToggle").objectReferenceValue = mapNotes;
            so.FindProperty("_mapZoomToggle").objectReferenceValue = mapZoom;
            so.FindProperty("QuestNoticesToggle").objectReferenceValue = questNotices;
            so.FindProperty("GroundItemLabelsToggle").objectReferenceValue = groundItems;
            so.FindProperty("WideMapLensToggle").objectReferenceValue = wideLens;
            so.FindProperty("ExtraCombatHudToggle").objectReferenceValue = extraCombatHud;
            so.FindProperty("CombatTauntsToggle").objectReferenceValue = combatTaunts;
            so.FindProperty("FollowerSkillsToggle").objectReferenceValue = followerSkills;
            so.FindProperty("_modernUiToggle").objectReferenceValue = modernUi;
            so.FindProperty("_optionsBackBtn").objectReferenceValue = back;
            so.FindProperty("_controlsPage").objectReferenceValue = controlsPage;
            so.FindProperty("_controlsBtn").objectReferenceValue = controls;
            so.FindProperty("_controlsBackBtn").objectReferenceValue = controlsBack;
            so.FindProperty("_displayPage").objectReferenceValue = displayPage;
            so.FindProperty("_displayBtn").objectReferenceValue = display;
            so.FindProperty("_displayBackBtn").objectReferenceValue = displayBack;
            so.FindProperty("_statusText").objectReferenceValue = status;
            so.FindProperty("Background").objectReferenceValue = bg.GetComponent<Image>();
            BuildSlots(rt, so);
            so.ApplyModifiedProperties();

            Directory.CreateDirectory(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created {Path} — ESC opens it.");
        }

        private static void BuildSlots(RectTransform root, SerializedObject window)
        {
            // mainmenu_ui.c, MM_WINDOW_SAVE_GAME and MM_WINDOW_LOAD_GAME share the partial window.
            var page = Child("SlotsPage", root, typeof(RectTransform));
            Place((RectTransform)page.transform, 0, 0, 800, 600);
            Transform parent = page.transform;
            var shield = Child("Backdrop", parent, typeof(Image));
            Place((RectTransform)shield.transform, -1600, 0, 4000, 600);
            shield.GetComponent<Image>().color = new Color(0, 0, 0, 0.6f);
            var panel = Child("Panel", parent, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)panel.transform, 0, 41, 800, 400);
            panel.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(745);
            // The stock background is transparent inside the preview frame.
            var inset = Child("Preview", parent, typeof(Image));
            Place((RectTransform)inset.transform, 281, 96, 468, 300);
            inset.GetComponent<Image>().color = new Color(0.055f, 0.039f, 0.028f);
            void Bind(string name, Object value) => window.FindProperty(name).objectReferenceValue = value;
            Bind("SlotsPage", page);
            void ArtButton(string name, int art, int x, int y, int width, int height)
            {
                var go = Child(name, parent, typeof(Image), typeof(Button), typeof(UiSpriteRef));
                Place((RectTransform)go.transform, x, y, width, height);
                go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
                Button button = go.GetComponent<Button>();
                button.targetGraphic = go.GetComponent<Image>();
                Bind(name, button);
            }
            ArtButton("SlotBack", 323, 69, 55, 61, 61);
            ArtButton("SlotAccept", 321, 675, 55, 61, 61);
            ArtButton("SlotDelete", 32, 115, 396, 38, 37);
            var (up, _) = TextButton("Up", parent, 219, 152, "+", 16, 20);
            var (down, _) = TextButton("Down", parent, 219, 355, "-", 16, 20);
            Bind("SlotUp", up);
            Bind("SlotDown", down);
            SerializedProperty buttons = window.FindProperty("SlotButtons");
            SerializedProperty labels = window.FindProperty("SlotNames");
            buttons.arraySize = labels.arraySize = 11;
            for (int i = 0; i < buttons.arraySize; i++)
            {
                var (button, label) = TextButton($"Slot{i}", parent, 123, 161 + 20 * i, "", 14, 162);
                Place((RectTransform)button.transform, 42, 161 + 20 * i, 162, 20);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.overflowMode = TextOverflowModes.Ellipsis;
                label.richText = false;
                buttons.GetArrayElementAtIndex(i).objectReferenceValue = button;
                labels.GetArrayElementAtIndex(i).objectReferenceValue = label;
            }
            TMP_Text Text(string name, int y, int height, int size)
            {
                TMP_Text label = Label(name, parent, 515, y, 432, height, size);
                label.alignment = TextAlignmentOptions.Center;
                label.richText = false;
                Bind(name, label);
                return label;
            }
            Text("SlotHeading", 122, 38, 25).color = Gold;
            Text("SlotDetails", 170, 114, 18);
            Text("SlotMessage", 329, 50, 16).color = Gold;
            var input = Child("SaveName", parent, typeof(Image), typeof(TMP_InputField));
            Place((RectTransform)input.transform, 342, 277, 346, 35);
            input.GetComponent<Image>().color = new Color(0.19f, 0.13f, 0.08f);
            TMP_Text value = Label("Value", input.transform, 173, 2, 330, 31, 18);
            value.richText = false;
            value.alignment = TextAlignmentOptions.Center;
            value.textWrappingMode = TextWrappingModes.NoWrap;
            TMP_InputField field = input.GetComponent<TMP_InputField>();
            field.textViewport = (RectTransform)input.transform;
            field.textComponent = value;
            field.characterLimit = 23;
            Bind("SaveName", field);
            page.SetActive(false);
        }

        // The window size (not in the original game): a drop-down of the sizes the screen offers, a
        // fullscreen box and Back.
        private static DisplayPage BuildDisplayPage(RectTransform root, out Button back)
        {
            var page = Child("DisplayPage", root, typeof(RectTransform));
            Place((RectTransform)page.transform, 0, 0, 800, 600);
            TMP_Text title = Label("Title", page.transform, 410, 120, 300, 34, 28);
            title.alignment = TextAlignmentOptions.Center;
            title.text = "Display";
            title.color = Gold;

            TMP_Text sizeLabel = Label("ResolutionLabel", page.transform, 410, 190, 300, 20, 16);
            sizeLabel.alignment = TextAlignmentOptions.Center;
            sizeLabel.text = "Resolution";
            TMP_Dropdown size = Dropdown("Resolution", page.transform, 410 - 100, 216, 200, 24, 6);
            Toggle fullscreen = LabeledToggle(page.transform, "Fullscreen", 262);

            (back, _) = TextButton("Back", page.transform, 410, 444, "Back", 22, 90);

            var display = page.AddComponent<DisplayPage>();
            var so = new SerializedObject(display);
            so.FindProperty("ResolutionChoice").objectReferenceValue = size;
            so.FindProperty("FullscreenToggle").objectReferenceValue = fullscreen;
            so.ApplyModifiedProperties();
            page.SetActive(false);
            return display;
        }

        // The key list (not in the original game): the touch screen's choice on top, a scrolled column
        // of "action — key" rows made at runtime from the inactive row template, a status line, and
        // Defaults / Back.
        private static ControlsPage BuildControlsPage(RectTransform root, out Button back)
        {
            const int listX = 292, listY = 190, listWidth = 236, listHeight = 214, rowHeight = 22, barWidth = 6, keyWidth = 96;
            const int touchY = 160, touchHeight = 24, touchLabelWidth = 92;

            var page = Child("ControlsPage", root, typeof(RectTransform));
            Place((RectTransform)page.transform, 0, 0, 800, 600);
            TMP_Text title = Label("Title", page.transform, 410, 120, 300, 34, 28);
            title.alignment = TextAlignmentOptions.Center;
            title.text = "Controls";
            title.color = Gold;

            TMP_Text touchLabel = Label("TouchLabel", page.transform, listX + 4 + touchLabelWidth / 2, touchY, touchLabelWidth, touchHeight, 14);
            touchLabel.alignment = TextAlignmentOptions.MidlineLeft;
            touchLabel.textWrappingMode = TextWrappingModes.NoWrap;
            touchLabel.text = "Touch attack";
            TMP_Dropdown touch = Dropdown("TouchSecondary", page.transform, listX + 4 + touchLabelWidth, touchY,
                listWidth - 4 - touchLabelWidth, touchHeight, 4);

            var list = Child("List", page.transform, typeof(RectTransform), typeof(ScrollRect));
            Place((RectTransform)list.transform, listX, listY, listWidth, listHeight);

            var viewport = Child("Viewport", list.transform, typeof(Image), typeof(RectMask2D));
            Place((RectTransform)viewport.transform, 0, 0, listWidth - barWidth - 4, listHeight);
            viewport.GetComponent<Image>().color = new Color(0.1f, 0.08f, 0.05f, 0.45f); // also what the wheel and a drag hit

            var content = Child("Content", viewport.transform, typeof(RectTransform));
            var contentRt = (RectTransform)content.transform;
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0f, 1f);
            contentRt.sizeDelta = new Vector2(0f, rowHeight);
            contentRt.anchoredPosition = Vector2.zero;

            var row = Child("RowTemplate", content.transform, typeof(RectTransform));
            var rowRt = (RectTransform)row.transform;
            rowRt.anchorMin = new Vector2(0f, 1f);
            rowRt.anchorMax = new Vector2(1f, 1f);
            rowRt.pivot = new Vector2(0f, 1f);
            rowRt.sizeDelta = new Vector2(0f, rowHeight);
            rowRt.anchoredPosition = Vector2.zero;

            var nameGo = Child("Name", row.transform, typeof(TextMeshProUGUI));
            var nameRt = (RectTransform)nameGo.transform;
            Stretch(nameRt);
            nameRt.offsetMin = new Vector2(4f, 0f);
            nameRt.offsetMax = new Vector2(-keyWidth, 0f);
            var nameText = nameGo.GetComponent<TextMeshProUGUI>();
            nameText.fontSize = 14;
            nameText.alignment = TextAlignmentOptions.MidlineLeft;
            nameText.textWrappingMode = TextWrappingModes.NoWrap;
            nameText.overflowMode = TextOverflowModes.Ellipsis;
            nameText.color = Parchment;
            nameText.raycastTarget = false;
            nameText.text = "Action";

            var keyGo = Child("Key", row.transform, typeof(TextMeshProUGUI), typeof(Button));
            var keyRt = (RectTransform)keyGo.transform;
            keyRt.anchorMin = new Vector2(1f, 0f);
            keyRt.anchorMax = new Vector2(1f, 1f);
            keyRt.pivot = new Vector2(1f, 0.5f);
            keyRt.sizeDelta = new Vector2(keyWidth - 4, 0f);
            keyRt.anchoredPosition = new Vector2(-4f, 0f);
            var keyText = keyGo.GetComponent<TextMeshProUGUI>();
            keyText.fontSize = 14;
            keyText.alignment = TextAlignmentOptions.MidlineRight;
            keyText.textWrappingMode = TextWrappingModes.NoWrap;
            keyText.color = Color.white; // the button's tint multiplies
            keyText.text = "Key";
            var keyButton = keyGo.GetComponent<Button>();
            keyButton.targetGraphic = keyText;
            ColorBlock keyColors = keyButton.colors;
            keyColors.normalColor = Gold;
            keyColors.highlightedColor = ParchmentBright;
            keyColors.pressedColor = Color.white;
            keyColors.selectedColor = Gold;
            keyButton.colors = keyColors;
            row.SetActive(false);

            var bar = Child("Scrollbar", list.transform, typeof(Image), typeof(Scrollbar));
            Place((RectTransform)bar.transform, listWidth - barWidth, 0, barWidth, listHeight);
            bar.GetComponent<Image>().color = new Color(0.1f, 0.08f, 0.05f, 0.9f);
            var slide = Child("SlidingArea", bar.transform, typeof(RectTransform));
            Stretch((RectTransform)slide.transform);
            var handle = Child("Handle", slide.transform, typeof(Image));
            Stretch((RectTransform)handle.transform);
            handle.GetComponent<Image>().color = Gold;
            var scrollbar = bar.GetComponent<Scrollbar>();
            scrollbar.handleRect = (RectTransform)handle.transform;
            scrollbar.targetGraphic = handle.GetComponent<Image>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;

            var scroll = list.GetComponent<ScrollRect>();
            scroll.viewport = (RectTransform)viewport.transform;
            scroll.content = contentRt;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = rowHeight * 3; // pixels per notch of the wheel (UiInput): three rows
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

            TMP_Text status = Label("Status", page.transform, 410, 406, 250, 34, 12);
            status.alignment = TextAlignmentOptions.Center;
            status.color = new Color(0.7f, 1f, 0.7f);

            (Button defaults, _) = TextButton("Defaults", page.transform, 355, 442, "Defaults", 22, 130);
            (back, _) = TextButton("Back", page.transform, 480, 442, "Back", 22, 90);

            var component = page.AddComponent<ControlsPage>();
            var so = new SerializedObject(component);
            so.FindProperty("Content").objectReferenceValue = contentRt;
            so.FindProperty("RowTemplate").objectReferenceValue = row;
            so.FindProperty("DefaultsButton").objectReferenceValue = defaults;
            so.FindProperty("Status").objectReferenceValue = status;
            so.FindProperty("RowHeight").floatValue = rowHeight;
            so.FindProperty("TouchSecondaryChoice").objectReferenceValue = touch;
            so.ApplyModifiedPropertiesWithoutUndo();
            page.SetActive(false);
            return component;
        }

        // An engine-style text option: the label IS the button graphic (hover brightens, press golds).
        private static (Button, TMP_Text) TextButton(string name, Transform parent, int centerX, int y, string caption,
            int fontSize, int width = 300)
        {
            var go = Child(name, parent, typeof(TextMeshProUGUI), typeof(Button));
            Place((RectTransform)go.transform, centerX - width / 2, y, width, fontSize + 12);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.text = caption;
            t.fontSize = fontSize;
            t.fontStyle = FontStyles.Bold;
            t.alignment = TextAlignmentOptions.Center;
            t.color = Parchment;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = t;
            ColorBlock colors = btn.colors;
            colors.normalColor = Parchment;
            colors.highlightedColor = ParchmentBright;
            colors.pressedColor = Gold;
            colors.selectedColor = Parchment;
            btn.colors = colors;
            // The graphic tint multiplies — keep the text white so the ColorBlock drives the shade.
            t.color = Color.white;
            return (btn, t);
        }

        // A checkbox row: gold-framed box on the left, caption to its right. Mirrors LabeledSlider's style.
        private static Toggle LabeledToggle(Transform parent, string caption, int y)
        {
            var go = Child(caption.Replace(" ", "") + "Toggle", parent, typeof(RectTransform), typeof(Toggle));
            Place((RectTransform)go.transform, 410 - 120, y, 240, 18);

            var boxGo = Child("Box", go.transform, typeof(Image));
            var boxRt = (RectTransform)boxGo.transform;
            boxRt.anchorMin = boxRt.anchorMax = new Vector2(0f, 0.5f);
            boxRt.pivot = new Vector2(0f, 0.5f);
            boxRt.anchoredPosition = Vector2.zero;
            boxRt.sizeDelta = new Vector2(16, 16);
            boxGo.GetComponent<Image>().color = new Color(0.1f, 0.08f, 0.05f, 0.9f);

            var checkGo = Child("Check", boxGo.transform, typeof(Image));
            var checkRt = (RectTransform)checkGo.transform;
            Stretch(checkRt);
            checkRt.offsetMin = new Vector2(4, 4);
            checkRt.offsetMax = new Vector2(-4, -4);
            checkGo.GetComponent<Image>().color = Gold;

            TMP_Text label = Label("Caption", go.transform, 0, 0, 210, 18, 14);
            var labelRt = (RectTransform)label.transform;
            labelRt.anchorMin = new Vector2(0f, 0.5f);
            labelRt.anchorMax = new Vector2(0f, 0.5f);
            labelRt.pivot = new Vector2(0f, 0.5f);
            labelRt.anchoredPosition = new Vector2(28, 0);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.text = caption;
            label.raycastTarget = true; // Let a click on the caption reach the parent toggle.

            var toggle = go.GetComponent<Toggle>();
            toggle.targetGraphic = boxGo.GetComponent<Image>();
            toggle.graphic = checkGo.GetComponent<Image>();
            toggle.isOn = false; // MainMenuWindow applies the profile when opened.
            return toggle;
        }

        private static Slider LabeledSlider(Transform parent, string caption, int y)
        {
            TMP_Text label = Label(caption.Replace(" ", ""), parent, 410, y, 300, 20, 16);
            label.alignment = TextAlignmentOptions.Center;
            label.text = caption;

            var go = Child(caption.Replace(" ", "") + "Slider", parent, typeof(RectTransform), typeof(Slider));
            Place((RectTransform)go.transform, 410 - 120, y + 24, 240, 18);

            var bgGo = Child("Background", go.transform, typeof(Image));
            Stretch((RectTransform)bgGo.transform);
            bgGo.GetComponent<Image>().color = new Color(0.1f, 0.08f, 0.05f, 0.9f);

            var fillArea = Child("FillArea", go.transform, typeof(RectTransform));
            Stretch((RectTransform)fillArea.transform);
            var fillGo = Child("Fill", fillArea.transform, typeof(Image));
            Stretch((RectTransform)fillGo.transform);
            fillGo.GetComponent<Image>().color = Gold;

            var handleArea = Child("HandleArea", go.transform, typeof(RectTransform));
            Stretch((RectTransform)handleArea.transform);
            var handleGo = Child("Handle", handleArea.transform, typeof(Image));
            var handleRt = (RectTransform)handleGo.transform;
            handleRt.sizeDelta = new Vector2(14, 22);
            handleGo.GetComponent<Image>().color = ParchmentBright;

            var slider = go.GetComponent<Slider>();
            slider.fillRect = (RectTransform)fillGo.transform;
            slider.handleRect = handleRt;
            slider.targetGraphic = handleGo.GetComponent<Image>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = 0.8f;
            return slider;
        }

        // A drop-down list in the page's colours: Unity's stock one (the caption, the arrow, the list
        // it unrolls from an inactive template) with its white boxes repainted and its two pictures —
        // there is none to give them — turned into small gold lozenges. The list shows `rows` choices
        // without scrolling.
        private static TMP_Dropdown Dropdown(string name, Transform parent, int x, int y, int w, int h, int rows)
        {
            const int itemHeight = 24;
            var dark = new Color(0.1f, 0.08f, 0.05f, 1f);

            GameObject go = TMP_DefaultControls.CreateDropdown(new TMP_DefaultControls.Resources());
            go.name = name;
            go.transform.SetParent(parent, false);
            Place((RectTransform)go.transform, x, y, w, h);
            var dropdown = go.GetComponent<TMP_Dropdown>();
            go.GetComponent<Image>().color = new Color(0.3f, 0.24f, 0.15f, 0.95f); // dimmed by the tint below
            ColorBlock colors = dropdown.colors;
            colors.normalColor = new Color(0.5f, 0.5f, 0.5f);
            colors.highlightedColor = new Color(0.75f, 0.75f, 0.75f);
            colors.pressedColor = Color.white;
            colors.selectedColor = colors.normalColor;
            dropdown.colors = colors;
            dropdown.navigation = new Navigation { mode = Navigation.Mode.None };

            StyleDropdownText(dropdown.captionText, Gold);
            RectTransform caption = dropdown.captionText.rectTransform;
            caption.offsetMin = new Vector2(6f, 0f);
            caption.offsetMax = new Vector2(-20f, 0f);
            Lozenge(go.transform.Find("Arrow"), 7f);

            RectTransform template = dropdown.template;
            template.sizeDelta = new Vector2(0f, rows * itemHeight + 4);
            template.GetComponent<Image>().color = dark;
            var scroll = template.GetComponent<ScrollRect>();
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.content.sizeDelta = new Vector2(0f, itemHeight + 4);
            if (scroll.verticalScrollbar)
            {
                scroll.verticalScrollbar.GetComponent<Image>().color = dark;
                scroll.verticalScrollbar.targetGraphic.color = Gold;
            }

            var item = (RectTransform)dropdown.itemText.transform.parent;
            item.sizeDelta = new Vector2(0f, itemHeight);
            StyleDropdownText(dropdown.itemText, Parchment);
            var toggle = item.GetComponent<Toggle>();
            toggle.targetGraphic.color = new Color(1f, 1f, 1f, 0.12f); // the row under the pointer
            Lozenge(toggle.graphic.transform, 6f);                     // the tick of the chosen row
            RectTransform itemLabel = dropdown.itemText.rectTransform;
            itemLabel.offsetMin = new Vector2(18f, 0f);
            itemLabel.offsetMax = new Vector2(-4f, 0f);
            toggle.navigation = new Navigation { mode = Navigation.Mode.None };
            ColorBlock rowColors = toggle.colors;
            rowColors.normalColor = new Color(1f, 1f, 1f, 0f);
            rowColors.highlightedColor = Color.white;
            rowColors.pressedColor = Color.white;
            rowColors.selectedColor = new Color(1f, 1f, 1f, 0f);
            toggle.colors = rowColors;

            dropdown.ClearOptions();
            dropdown.AddOptions(new System.Collections.Generic.List<string> { "Choice" });
            return dropdown;
        }

        // A gold square stood on its corner, in place of a picture the stock control expects.
        private static void Lozenge(Transform mark, float size)
        {
            if (!mark) return;
            var rect = (RectTransform)mark;
            rect.sizeDelta = new Vector2(size, size);
            rect.localRotation = Quaternion.Euler(0f, 0f, 45f);
            mark.GetComponent<Image>().color = Gold;
        }

        private static void StyleDropdownText(TMP_Text text, Color color)
        {
            text.fontSize = 14;
            text.color = color;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
        }

        private static TMP_Text Label(string name, Transform parent, int centerX, int y, int w, int h, int fontSize)
        {
            var go = Child(name, parent, typeof(TextMeshProUGUI));
            Place((RectTransform)go.transform, centerX - w / 2, y, w, h);
            var t = go.GetComponent<TextMeshProUGUI>();
            t.fontSize = fontSize;
            t.color = Parchment;
            t.raycastTarget = false;
            return t;
        }

        private static void Place(RectTransform rt, int x, int y, int w, int h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, -y);
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        }

        private static GameObject Child(string name, Transform parent, params System.Type[] comps)
        {
            var go = new GameObject(name, comps);
            go.transform.SetParent(parent, false);
            return go;
        }
    }
}
