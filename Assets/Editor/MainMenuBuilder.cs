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
            TMP_Text optTitle = Label("Title", optionsPage.transform, 410, 86, 300, 30, 24);
            optTitle.alignment = TextAlignmentOptions.Center;
            optTitle.text = "Options";
            optTitle.color = Gold;

            // The engine's Brightness (options_ui.mes 200), ten marks from 0.
            Slider brightness = LabeledSlider(optionsPage.transform, "Brightness", 114, 304, 86, out TMP_Text brightnessLabel);
            brightness.maxValue = 9;
            brightness.wholeNumbers = true;
            brightness.value = 0;
            // The engine's three volumes, in its order and under its names (options_ui.mes 300-302).
            Slider effects = LabeledSlider(optionsPage.transform, "Effects", 114, 391, 60, out _);
            Slider voice = LabeledSlider(optionsPage.transform, "Voice", 114, 460, 60, out _);
            Slider music = LabeledSlider(optionsPage.transform, "Music", 114, 529, 60, out _);
            // The engine's Difficulty option (options_ui.mes 101): three steps, moderate in the middle.
            Slider difficulty = LabeledSlider(optionsPage.transform, "Difficulty", 150, 330, 138, out TMP_Text difficultyLabel);
            difficulty.maxValue = 2;
            difficulty.wholeNumbers = true;
            difficulty.value = 1;
            Slider duration = LabeledSlider(optionsPage.transform, "Text Duration", 150, 490, 138, out TMP_Text durationLabel);
            duration.maxValue = 10;
            duration.wholeNumbers = true;
            duration.value = 6;
            // The engine's Floats and Float Speed (options_ui.mes 202 and 203).
            Slider floats = LabeledSlider(optionsPage.transform, "Floats", 186, 330, 138, out TMP_Text floatsLabel);
            floats.maxValue = 2;
            floats.wholeNumbers = true;
            floats.value = 1;
            Slider floatSpeed = LabeledSlider(optionsPage.transform, "Float Speed", 186, 490, 138, out TMP_Text floatSpeedLabel);
            floatSpeed.maxValue = 10;
            floatSpeed.wholeNumbers = true;
            floatSpeed.value = 2;
            // Seventeen rows between the sliders and the buttons.
            int Row(int index) => 219 + 13 * index;
            // The engine's own option, off as in retail: no torn bodies, no pools of blood.
            Toggle violence = LabeledToggle(optionsPage.transform, "Violence filter", Row(0));
            Toggle autoAttack = LabeledToggle(optionsPage.transform, "Auto attack", Row(1));
            // The engine's own option, off as in retail.
            Toggle autoSwitch = LabeledToggle(optionsPage.transform, "Auto switch weapons", Row(2));
            Toggle alwaysRun = LabeledToggle(optionsPage.transform, "Always run", Row(3));
            // The engine's own options (options_ui.mes 204 and 107), on by default as in retail.
            Toggle combatTaunts = LabeledToggle(optionsPage.transform, "Combat taunts", Row(4));
            Toggle followerSkills = LabeledToggle(optionsPage.transform, "Follower skills", Row(5));
            // Gameplay divergence toggles (per-profile defaults in GameplaySettings).
            Toggle scripted = LabeledToggle(optionsPage.transform, "Scripted damage gives XP", Row(6));
            Toggle noLevelLimit = LabeledToggle(optionsPage.transform, "No level limit", Row(7));
            Toggle followerSchemes = LabeledToggle(optionsPage.transform, "Choose follower schemes", Row(8));
            Toggle mapNotes = LabeledToggle(optionsPage.transform, "World map notes", Row(9));
            Toggle mapZoom = LabeledToggle(optionsPage.transform, "World map zoom (wheel)", Row(10));
            Toggle viewZoom = LabeledToggle(optionsPage.transform, "World view zoom (wheel, + and -)", Row(11));
            Toggle wideLens = LabeledToggle(optionsPage.transform, "Wide lens and smooth map", Row(12));
            Toggle questNotices = LabeledToggle(optionsPage.transform, "Quest and party notices", Row(13));
            Toggle groundItems = LabeledToggle(optionsPage.transform, "Ground item labels (Alt, LT)", Row(14));
            Toggle extraCombatHud = LabeledToggle(optionsPage.transform, "Extra combat HUD", Row(15));
            // Interface choice (client-side, default OFF = the original interface — UiSkinSettings).
            Toggle modernUi = LabeledToggle(optionsPage.transform, "Modern interface (on next load)", Row(16));
            (Button display, _) = TextButton("Display", optionsPage.transform, 326, 444, "Display", 20, 80);
            (Button controls, _) = TextButton("Controls", optionsPage.transform, 412, 444, "Controls", 20, 84);
            (Button back, _) = TextButton("Back", optionsPage.transform, 494, 444, "Back", 20, 60);
            optionsPage.SetActive(false);

            ControlsPage controlsPage = BuildControlsPage(rt, out Button controlsBack);
            DisplayPage displayPage = BuildDisplayPage(rt, out Button displayBack, out Toggle projectedShadows, out Toggle smoothDaylight, out Toggle smoothRoofs);

            ModsPage modsPage = BuildModsPage(rt);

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
            so.FindProperty("TextDuration").objectReferenceValue = duration;
            so.FindProperty("DurationLabel").objectReferenceValue = durationLabel;
            so.FindProperty("BrightnessSlider").objectReferenceValue = brightness;
            so.FindProperty("DisplaySettings").objectReferenceValue = displayPage;
            so.FindProperty("DisplayButton").objectReferenceValue = display;
            so.FindProperty("ModsList").objectReferenceValue = modsPage;
            so.FindProperty("DisplayBackButton").objectReferenceValue = displayBack;
            so.FindProperty("BrightnessLabel").objectReferenceValue = brightnessLabel;
            so.FindProperty("FloatsSlider").objectReferenceValue = floats;
            so.FindProperty("FloatsLabel").objectReferenceValue = floatsLabel;
            so.FindProperty("FloatSpeedSlider").objectReferenceValue = floatSpeed;
            so.FindProperty("FloatSpeedLabel").objectReferenceValue = floatSpeedLabel;
            so.FindProperty("DifficultySlider").objectReferenceValue = difficulty;
            so.FindProperty("DifficultyLabel").objectReferenceValue = difficultyLabel;
            so.FindProperty("_effectsSlider").objectReferenceValue = effects;
            so.FindProperty("_musicSlider").objectReferenceValue = music;
            so.FindProperty("VoiceSlider").objectReferenceValue = voice;
            so.FindProperty("ViolenceFilterToggle").objectReferenceValue = violence;
            so.FindProperty("AutoAttackToggle").objectReferenceValue = autoAttack;
            so.FindProperty("AutoSwitchWeaponsToggle").objectReferenceValue = autoSwitch;
            so.FindProperty("AlwaysRunToggle").objectReferenceValue = alwaysRun;
            so.FindProperty("ProjectedShadowsToggle").objectReferenceValue = projectedShadows;
            so.FindProperty("SmoothDaylightToggle").objectReferenceValue = smoothDaylight;
            so.FindProperty("SmoothRoofsToggle").objectReferenceValue = smoothRoofs;
            so.FindProperty("_scriptedKillsToggle").objectReferenceValue = scripted;
            so.FindProperty("NoLevelLimitToggle").objectReferenceValue = noLevelLimit;
            so.FindProperty("FollowerSchemesToggle").objectReferenceValue = followerSchemes;
            so.FindProperty("_mapNotesToggle").objectReferenceValue = mapNotes;
            so.FindProperty("_mapZoomToggle").objectReferenceValue = mapZoom;
            so.FindProperty("ViewZoomToggle").objectReferenceValue = viewZoom;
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

        // The mods (not in the original game) on the wooden panel of the saved games: the list on the left, what is told of
        // the chosen one on the right, and under it what can be done with it.
        private static ModsPage BuildModsPage(RectTransform root)
        {
            var page = Child("ModsPage", root, typeof(RectTransform));
            Place((RectTransform)page.transform, 0, 0, 800, 600);
            Transform parent = page.transform;
            ListPanel(parent);
            var component = page.AddComponent<ModsPage>();
            var so = new SerializedObject(component);
            void Bind(string name, Object value) => so.FindProperty(name).objectReferenceValue = value;

            Bind("Back", ArtButton(parent, "ModsBack", 323, 69, 55, 61, 61));
            Bind("Remove", ArtButton(parent, "ModsRemove", 32, 115, 396, 38, 37));
            BuildRows(parent, so, "Mod", "Rows", "RowNames", "ScrollUp", "ScrollDown");

            TMP_Text heading = Label("ModsHeading", parent, 515, 102, 432, 32, 24);
            heading.alignment = TextAlignmentOptions.Center;
            heading.color = Gold;
            heading.text = "Mods";
            TMP_Text details = Label("ModsDetails", parent, 515, 136, 440, 158, 15);
            details.alignment = TextAlignmentOptions.TopLeft;
            details.richText = false;
            details.enableAutoSizing = true;
            details.fontSizeMin = 10;
            details.fontSizeMax = 15;
            Bind("Details", details);
            TMP_Text message = Label("ModsMessage", parent, 515, 296, 440, 44, 14);
            message.alignment = TextAlignmentOptions.Center;
            message.richText = false;
            message.color = Gold;
            message.enableAutoSizing = true;
            message.fontSizeMin = 10;
            message.fontSizeMax = 14;
            Bind("Message", message);

            var actions = Child("ModsActions", parent, typeof(RectTransform));
            Place((RectTransform)actions.transform, 0, 0, 800, 600);
            Bind("Actions", actions);
            const int upperRow = 340, lowerRow = 366;
            (Button turn, TMP_Text turnLabel) = TextButton("ModsSwitch", actions.transform, 340, lowerRow, "Turn on", 17, 100);
            Bind("Switch", turn);
            Bind("SwitchLabel", turnLabel);
            Bind("Sooner", TextButton("ModsSooner", actions.transform, 440, lowerRow, "Up", 17, 60).Item1);
            Bind("Later", TextButton("ModsLater", actions.transform, 540, lowerRow, "Down", 17, 70).Item1);
            (Button kind, TMP_Text kindLabel) = TextButton("ModsKind", actions.transform, 340, upperRow, "Kind", 17, 100);
            Bind("Kind", kind);
            Bind("KindLabel", kindLabel);
            Bind("Letters", TextButton("ModsLetters", actions.transform, 440, upperRow, "Letters", 17, 90).Item1);
            Bind("Add", TextButton("ModsAdd", actions.transform, 680, lowerRow, "Add...", 17, 90).Item1);

            var answers = Child("ModsAnswers", parent, typeof(RectTransform));
            Place((RectTransform)answers.transform, 0, 0, 800, 600);
            Bind("Answers", answers);
            (Button first, TMP_Text firstLabel) = TextButton("ModsFirst", answers.transform, 360, 360, "Copy", 18, 110);
            Bind("First", first);
            Bind("FirstLabel", firstLabel);
            (Button second, TMP_Text secondLabel) = TextButton("ModsSecond", answers.transform, 515, 360, "Read there", 18, 130);
            Bind("Second", second);
            Bind("SecondLabel", secondLabel);
            Bind("Cancel", TextButton("ModsCancel", answers.transform, 670, 360, "Cancel", 18, 110).Item1);
            answers.SetActive(false);

            var browser = Child("ModsBrowser", parent, typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            Place((RectTransform)browser.transform, 200, 52, 560, 372);
            browser.GetComponent<Image>().color = new Color(0.10f, 0.10f, 0.12f, 1f);
            var column = browser.GetComponent<VerticalLayoutGroup>();
            column.padding = new RectOffset(10, 10, 8, 8);
            column.spacing = 5;
            column.childForceExpandHeight = false;
            column.childControlWidth = column.childControlHeight = true;
            browser.SetActive(false);
            Bind("BrowserPanel", browser.transform);

            so.ApplyModifiedPropertiesWithoutUndo();
            page.SetActive(false);
            return component;
        }

        // The wooden panel of mainmenu_ui.c, MM_WINDOW_SAVE_GAME and MM_WINDOW_LOAD_GAME. The stock picture is transparent
        // inside the preview frame.
        private static void ListPanel(Transform parent)
        {
            var shield = Child("Backdrop", parent, typeof(Image));
            Place((RectTransform)shield.transform, -1600, 0, 4000, 600);
            shield.GetComponent<Image>().color = new Color(0, 0, 0, 0.6f);
            var panel = Child("Panel", parent, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)panel.transform, 0, 41, 800, 400);
            panel.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(745);
            var inset = Child("Preview", parent, typeof(Image));
            Place((RectTransform)inset.transform, 281, 96, 468, 300);
            inset.GetComponent<Image>().color = new Color(0.055f, 0.039f, 0.028f);
        }

        private static Button ArtButton(Transform parent, string name, int art, int x, int y, int width, int height)
        {
            var go = Child(name, parent, typeof(Image), typeof(Button), typeof(UiSpriteRef));
            Place((RectTransform)go.transform, x, y, width, height);
            go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
            Button button = go.GetComponent<Button>();
            button.targetGraphic = go.GetComponent<Image>();
            return button;
        }

        // The eleven rows of the black list on the panel and the two marks that move it.
        private static void BuildRows(Transform parent, SerializedObject window, string prefix, string buttonsField, string labelsField, string upField, string downField)
        {
            window.FindProperty(upField).objectReferenceValue = TextButton("Up", parent, 219, 152, "+", 16, 20).Item1;
            window.FindProperty(downField).objectReferenceValue = TextButton("Down", parent, 219, 355, "-", 16, 20).Item1;
            SerializedProperty buttons = window.FindProperty(buttonsField);
            SerializedProperty labels = window.FindProperty(labelsField);
            buttons.arraySize = labels.arraySize = 11;
            for (int i = 0; i < buttons.arraySize; i++)
            {
                var (button, label) = TextButton($"{prefix}{i}", parent, 123, 161 + 20 * i, "", 14, 162);
                Place((RectTransform)button.transform, 42, 161 + 20 * i, 162, 20);
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.overflowMode = TextOverflowModes.Ellipsis;
                label.richText = false;
                buttons.GetArrayElementAtIndex(i).objectReferenceValue = button;
                labels.GetArrayElementAtIndex(i).objectReferenceValue = label;
            }
        }

        private static void BuildSlots(RectTransform root, SerializedObject window)
        {
            var page = Child("SlotsPage", root, typeof(RectTransform));
            Place((RectTransform)page.transform, 0, 0, 800, 600);
            Transform parent = page.transform;
            ListPanel(parent);
            void Bind(string name, Object value) => window.FindProperty(name).objectReferenceValue = value;
            Bind("SlotsPage", page);
            Bind("SlotBack", ArtButton(parent, "SlotBack", 323, 69, 55, 61, 61));
            Bind("SlotAccept", ArtButton(parent, "SlotAccept", 321, 675, 55, 61, 61));
            Bind("SlotDelete", ArtButton(parent, "SlotDelete", 32, 115, 396, 38, 37));
            BuildRows(parent, window, "Slot", "SlotButtons", "SlotNames", "SlotUp", "SlotDown");
            TMP_Text Text(string name, int y, int height, int size)
            {
                TMP_Text label = Label(name, parent, 515, y, 432, height, size);
                label.alignment = TextAlignmentOptions.Center;
                label.richText = false;
                Bind(name, label);
                return label;
            }
            Text("SlotHeading", 122, 38, 25).color = Gold;
            TMP_Text details = Text("SlotDetails", 160, 168, 18);
            details.enableAutoSizing = true; // the story takes two to four lines
            details.fontSizeMin = 12;
            details.fontSizeMax = 18;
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

        // The key list (not in the original game): the touch screen's choice on top, a scrolled column
        // of "action — key" rows made at runtime from the inactive row template, a status line, and
        // Defaults / Back.
        // The resolution as a drop-down list and the full-screen switch.
        private static DisplayPage BuildDisplayPage(RectTransform root, out Button back, out Toggle projectedShadows, out Toggle smoothDaylight,
            out Toggle smoothRoofs)
        {
            const int left = 296, width = 228, labelWidth = 80, rowY = 172, rowHeight = 24;

            var page = Child("DisplayPage", root, typeof(RectTransform));
            Place((RectTransform)page.transform, 0, 0, 800, 600);
            TMP_Text title = Label("Title", page.transform, 410, 120, 300, 34, 28);
            title.alignment = TextAlignmentOptions.Center;
            title.text = "Display";
            title.color = Gold;

            TMP_Text caption = Label("ResolutionLabel", page.transform, left + labelWidth / 2, rowY, labelWidth, rowHeight, 14);
            caption.alignment = TextAlignmentOptions.MidlineLeft;
            caption.textWrappingMode = TextWrappingModes.NoWrap;
            caption.text = "Resolution";
            TMP_Dropdown resolution = Dropdown("Resolution", page.transform, left + labelWidth, rowY, width - labelWidth, rowHeight, 8);
            Toggle fullScreen = LabeledToggle(page.transform, "Full screen", rowY + 34);

            TMP_Text hint = Label("Hint", page.transform, 410, rowY + 62, width, 60, 13);
            hint.alignment = TextAlignmentOptions.TopLeft;
            hint.text = "The world is drawn pixel for pixel: at a lower resolution it is larger, and you see less of it.";

            // Kept with the profile (GameplaySettings), off as in retail. The Options page has no row left.
            projectedShadows = LabeledToggle(page.transform, "Shadows by the sun and lamps", rowY + 126);
            smoothDaylight = LabeledToggle(page.transform, "Smooth change of daylight", rowY + 146);
            smoothRoofs = LabeledToggle(page.transform, "Roofs and near walls fade", rowY + 166);

            // Client-side, like the interface: LanguageSettings and ClientSettings.
            const int languageY = rowY + 192;
            TMP_Text languageCaption = Label("LanguageLabel", page.transform, left + labelWidth / 2, languageY, labelWidth, rowHeight, 14);
            languageCaption.alignment = TextAlignmentOptions.MidlineLeft;
            languageCaption.textWrappingMode = TextWrappingModes.NoWrap;
            languageCaption.text = "Language";
            TMP_Dropdown language = Dropdown("Language", page.transform, left + labelWidth, languageY, width - labelWidth, rowHeight, LanguageSettings.Known.Length);
            Toggle originalFonts = LabeledToggle(page.transform, "Fonts of the original", languageY + 31);
            TMP_Text languageHint = Label("LanguageHint", page.transform, 410, languageY + 49, width, 18, 13);
            languageHint.alignment = TextAlignmentOptions.TopLeft;
            languageHint.text = "Both change with the next load.";

            (back, _) = TextButton("Back", page.transform, 410, 444, "Back", 22, 90);
            page.SetActive(false);

            var component = page.AddComponent<DisplayPage>();
            var so = new SerializedObject(component);
            so.FindProperty("ResolutionChoice").objectReferenceValue = resolution;
            so.FindProperty("FullScreenToggle").objectReferenceValue = fullScreen;
            so.FindProperty("LanguageChoice").objectReferenceValue = language;
            so.FindProperty("OriginalFontsToggle").objectReferenceValue = originalFonts;
            GameObject[] screenModeParts = { caption.gameObject, resolution.gameObject, fullScreen.gameObject, hint.gameObject };
            SerializedProperty parts = so.FindProperty("ScreenModeParts");
            parts.arraySize = screenModeParts.Length;
            for (int i = 0; i < screenModeParts.Length; i++) parts.GetArrayElementAtIndex(i).objectReferenceValue = screenModeParts[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            return component;
        }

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
            touchLabel.text = "Touch attack";
            Fit(touchLabel);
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
            Fit(nameText);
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
            Fit(t);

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
            Place((RectTransform)go.transform, 410 - 120, y, 240, 14);

            var boxGo = Child("Box", go.transform, typeof(Image));
            var boxRt = (RectTransform)boxGo.transform;
            boxRt.anchorMin = boxRt.anchorMax = new Vector2(0f, 0.5f);
            boxRt.pivot = new Vector2(0f, 0.5f);
            boxRt.anchoredPosition = Vector2.zero;
            boxRt.sizeDelta = new Vector2(12, 12);
            boxGo.GetComponent<Image>().color = new Color(0.1f, 0.08f, 0.05f, 0.9f);

            var checkGo = Child("Check", boxGo.transform, typeof(Image));
            var checkRt = (RectTransform)checkGo.transform;
            Stretch(checkRt);
            checkRt.offsetMin = new Vector2(3, 3);
            checkRt.offsetMax = new Vector2(-3, -3);
            checkGo.GetComponent<Image>().color = Gold;

            TMP_Text label = Label("Caption", go.transform, 0, 0, 210, 14, 13);
            var labelRt = (RectTransform)label.transform;
            labelRt.anchorMin = new Vector2(0f, 0.5f);
            labelRt.anchorMax = new Vector2(0f, 0.5f);
            labelRt.pivot = new Vector2(0f, 0.5f);
            labelRt.anchoredPosition = new Vector2(28, 0);
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.text = caption;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = true; // Let a click on the caption reach the parent toggle.

            var toggle = go.GetComponent<Toggle>();
            toggle.targetGraphic = boxGo.GetComponent<Image>();
            toggle.graphic = checkGo.GetComponent<Image>();
            toggle.isOn = false; // MainMenuWindow applies the profile when opened.
            return toggle;
        }

        private static Slider LabeledSlider(Transform parent, string caption, int y, int x, int width, out TMP_Text label)
        {
            label = Label(caption.Replace(" ", ""), parent, x, y, width + 8, 20, 16); // a caption with its value is wider than a narrow slider
            label.alignment = TextAlignmentOptions.Center;
            label.text = caption;
            Fit(label);

            var go = Child(caption.Replace(" ", "") + "Slider", parent, typeof(RectTransform), typeof(Slider));
            Place((RectTransform)go.transform, x - width / 2, y + 20, width, 12);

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
            handleRt.sizeDelta = new Vector2(8, 2);
            handleGo.GetComponent<Image>().color = ParchmentBright;

            var slider = go.GetComponent<Slider>();
            slider.fillRect = (RectTransform)fillGo.transform;
            slider.handleRect = handleRt;
            slider.targetGraphic = handleGo.GetComponent<Image>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = 1f;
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

        // On one line, and smaller when that is wider than its room: the words of another language are longer.
        private static void Fit(TMP_Text text)
        {
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.enableAutoSizing = true;
            text.fontSizeMax = text.fontSize;
            text.fontSizeMin = text.fontSize * 0.65f;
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
