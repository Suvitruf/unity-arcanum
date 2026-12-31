using System.IO;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the main interface HUD from the engine's real coordinates (intgame.c / tc.c). The HUD lives
    /// in an 800-wide column centred horizontally and stretched to full screen height, so — like the
    /// original with its hi-res patch — it stays native-size and centred (free space at the sides on wide
    /// screens), the top band stuck to the top and the bottom band to the bottom, with the game view
    /// showing through the middle and sides. Instantiated by UiSkinHost in the classic 800×600 design space.
    /// </summary>
    public static class InterfaceHudBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/MainInterfaceHud.prefab";
        private const int DesignH = 600; // Arcanum's native interface height

        // Interface art for the bottom-left gold/steal/stealth icons (art/interface/interface.mes): 474
        // Ammo_Icon_Gold = the HUD gold display (engine ammo/gold slot, intgame.c:1749); 280 SKL_PickPocket (steal);
        // 279 SKL_Conceal (stealth). NB: steal/stealth aren't retail HUD buttons, so their positions are estimated.
        private const int GoldArt = 474;

        [MenuItem("Arcanum/UI/Create Main Interface HUD Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            GameObject root = Build();
            Directory.CreateDirectory(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created {Path}.");
        }

        // Both builders start with the same wired interaction surfaces in their own scratch scene.
        internal static GameObject Build()
        {
            var root = new GameObject("MainInterfaceHud", typeof(RectTransform));
            var rt = (RectTransform)root.transform;
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

            // 800-wide column, centred horizontally, full screen height.
            RectTransform col = NewRect("HudColumn", rt);
            col.anchorMin = new Vector2(0.5f, 0f); col.anchorMax = new Vector2(0.5f, 1f);
            col.pivot = new Vector2(0.5f, 0.5f); col.sizeDelta = new Vector2(800, 0); col.anchoredPosition = Vector2.zero;

            AddBar("TopBar", col, 0, 0, 800, 41, "art/interface/inttop", false);
            AddBar("BottomBar", col, 0, 441, 800, 159, "art/interface/intbotom", true);

            // Top-bar primary buttons (art resolved from the engine's interface art numbers via interface.mes).
            // The primary buttons and the art each wears while it has news (intgame.c
            // intgame_ui_primary_button_normal_icons / _highlighted_icons: char_on, log_on, tmap_on, invn_on).
            AddButton("BtnCharacter", col, 4, 2, 34, 34, EditorUiArt.InterfacePath(169), HudAction.Character,
                highlightArtPath: EditorUiArt.InterfacePath(561));
            AddButton("BtnLogbook", col, 41, 2, 34, 34, EditorUiArt.InterfacePath(187), HudAction.Logbook,
                highlightArtPath: EditorUiArt.InterfacePath(560));
            AddButton("BtnMap", col, 78, 2, 34, 34, EditorUiArt.InterfacePath(193), HudAction.Map,
                highlightArtPath: EditorUiArt.InterfacePath(558));
            AddButton("BtnInventory", col, 115, 2, 34, 34, EditorUiArt.InterfacePath(186), HudAction.Inventory,
                highlightArtPath: EditorUiArt.InterfacePath(559));
            // The fate button (intgame.c:261: art 137, 23×23) and, beside it, the points left as two
            // digits (INTGAME_COUNTER_FATE {190,17,24,12}, drawn over black).
            AddButton("BtnFate", col, 157, 9, 23, 23, EditorUiArt.InterfacePath(137), HudAction.Fate);
            RectTransform fateBack = Place("FateCounterBack", col, 190, 17, 24, 13, false);
            var fateBlack = fateBack.gameObject.AddComponent<Image>();
            fateBlack.color = Color.black;
            fateBlack.raycastTarget = false;
            TMP_Text fateText = TextAt("FateText", col, 190, 17, 24, 12, 11, TextAlignmentOptions.Center, false);
            fateText.color = Color.white;
            fateText.raycastTarget = false;
            fateText.text = "00";

            // intgame_maintain_buttons: five fixed 32x32 slots in the top strip. Their icons and
            // intelligence-dependent availability are driven by spell_ui.c's maintain-bar rules.
            RectTransform maintains = Place("MaintainedSpells", col, 0, 0, 800, 41, false);
            var maintainBar = maintains.gameObject.AddComponent<MaintainedSpellBar>();
            var maintainSo = new SerializedObject(maintainBar);
            SerializedProperty maintainSlots = maintainSo.FindProperty("Slots");
            SerializedProperty maintainIcons = maintainSo.FindProperty("Icons");
            maintainSlots.arraySize = maintainIcons.arraySize = 5;
            for (int i = 0; i < 5; i++)
            {
                RectTransform slot = Place($"Maintain{i}", maintains, 281 + 50 * i, 3, 32, 32, false);
                var icon = slot.gameObject.AddComponent<Image>();
                icon.preserveAspect = true;
                var button = slot.gameObject.AddComponent<Button>();
                button.targetGraphic = icon;
                // Empty and locked slots have their own opaque art. Never apply the disabled tint.
                button.transition = Selectable.Transition.SpriteSwap;
                button.interactable = false;
                slot.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(188 + i);
                maintainSlots.GetArrayElementAtIndex(i).objectReferenceValue = button;
                maintainIcons.GetArrayElementAtIndex(i).objectReferenceValue = icon;
            }
            maintainSo.ApplyModifiedProperties();

            // Top-bar day/night clock (engine intgame_clock_frame {648,5,128,30}); DayNightClock swaps the art by
            // the game clock's phase.
            AddClock("Clock", col, 648, 5, 128, 30);
            // Top-bar rest/sleep button (engine intgame_sleep_button_info {605,9,137}).
            AddButton("BtnRest", col, 605, 9, 23, 23, EditorUiArt.InterfacePath(137), HudAction.Rest);

            // Bottom-bar secondary buttons (engine intgame_secondary_buttons): combat/shield on the left;
            // skills/spells/schematics on the right. fromBottom so they stick to the bottom band at any height.
            AddButton("BtnCombat", col, 86, 457, 39, 39, EditorUiArt.InterfacePath(470), HudAction.ToggleCombat, true);
            AddButton("BtnSkills", col, 693, 456, 39, 39, EditorUiArt.InterfacePath(472), HudAction.Skills, true);
            HudButton itemSpells = AddButton("BtnItemSpells", col, 161, 443, 35, 36, EditorUiArt.InterfacePath(563), HudAction.ItemSpells, true);
            AddButton("BtnSpells", col, 649, 494, 39, 39, EditorUiArt.InterfacePath(473), HudAction.Spells, true);
            AddButton("BtnSchematics", col, 693, 539, 39, 39, EditorUiArt.InterfacePath(471), HudAction.Schematics, true);

            // Bottom-left gold block: the gold icon is the engine ammo/gold slot {61,509} (intgame_ammo_button_info),
            // the value is the MONEY counter at {104,512} (already placed as MoneyText). Stealing and prowling
            // are buttons of the skill bar, as in the engine.
            AddBar("GoldIcon", col, 61, 509, 32, 22, EditorUiArt.InterfacePath(GoldArt), true);
            // Under the tabs of the rotating window, which stand in front of it while they are up.
            HudMessageWindow messageWindow = AddMessageWindow(col);
            SkillTray skillBar = AddSkillBar(col);
            QuantityTray quantityBar = AddQuantityBar(col);
            AddHotkeyBar(col);
            ExperienceGaugeBar experienceGauge = AddExperienceGauge(col);

            // HUD spell tray (engine intgame.c spells tab, toggled by BtnSpells): the 16 college icons
            // in a row at y=497 (intgame_college_buttons — the engine's exact x drift kept) with the
            // selected college's five spell slots at y=528 (intgame_spell_buttons). Hidden until toggled;
            // SpellTray fills the slot icons at runtime (spell icon art = college icon + 1 + level).
            RectTransform tray = Place("SpellTray", col, 0, 0, 800, 600, false);
            var trayComp = tray.gameObject.AddComponent<Arcanum.Runtime.UI.SpellTray>();

            // The spells-tab background (engine rotwin table: art 8 "spell_ro" 410×107 blitted at 196,492)
            // sits UNDER the college row and the spell slots.
            RectTransform trayBg = Place("TrayBg", tray, 196, 492, 410, 107, true);
            var trayBgImg = trayBg.gameObject.AddComponent<Image>();
            trayBg.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(8);
            trayBgImg.raycastTarget = true; // eat clicks so the tray never clicks through to the world
            var traySo = new SerializedObject(trayComp);
            RectTransform itemBg = Place("ItemBackground", tray, 196, 492, 410, 107, true);
            itemBg.gameObject.AddComponent<Image>();
            itemBg.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(564);
            traySo.FindProperty("BookBackground").objectReferenceValue = trayBg.gameObject;
            traySo.FindProperty("ItemBackground").objectReferenceValue = itemBg.gameObject;
            traySo.FindProperty("BookHint").objectReferenceValue =
                MessageText("BookHint", tray, 208, 574, 387, 18, 12, TextAlignmentOptions.Center, false);
            traySo.FindProperty("ItemHint").objectReferenceValue =
                MessageText("ItemHint", tray, 355, 506, 227, 18, 12, TextAlignmentOptions.Center, false);
            traySo.FindProperty("ChargeCount").objectReferenceValue =
                MessageText("Charges", tray, 264, 562, 50, 20, 14, TextAlignmentOptions.Center, false, font: 0);
            int[] collegeX = { 201, 226, 251, 276, 301, 326, 351, 376, 400, 425, 450, 475, 500, 525, 550, 575 };
            int[] collegeArt = { 11, 44, 38, 92, 50, 86, 56, 98, 62, 68, 74, 104, 110, 80, 116, 122 };
            SerializedProperty pBtns = traySo.FindProperty("_collegeBtns");
            SerializedProperty pArts = traySo.FindProperty("_collegeArts");
            pBtns.arraySize = pArts.arraySize = 16;
            for (int i = 0; i < 16; i++)
            {
                RectTransform c = Place($"College{i}", tray, collegeX[i], 497, 24, 24, true);
                var img = c.gameObject.AddComponent<Image>();
                img.preserveAspect = true;
                var artRef = c.gameObject.AddComponent<UiSpriteRef>();
                artRef.ArtPath = EditorUiArt.InterfacePath(collegeArt[i]);
                var btn = c.gameObject.AddComponent<Button>();
                btn.targetGraphic = img;
                pBtns.GetArrayElementAtIndex(i).objectReferenceValue = btn;
                pArts.GetArrayElementAtIndex(i).objectReferenceValue = artRef;
            }
            int[] slotX = { 284, 334, 384, 435, 485 };
            SerializedProperty pSlots = traySo.FindProperty("_slots");
            SerializedProperty pIcons = traySo.FindProperty("_slotIcons");
            pSlots.arraySize = pIcons.arraySize = 5;
            for (int i = 0; i < 5; i++)
            {
                RectTransform s = Place($"Slot{i}", tray, slotX[i], 528, 40, 40, true);
                var cell = s.gameObject.AddComponent<Image>();
                cell.color = new Color(0.06f, 0.05f, 0.03f, 0.85f); // the empty, unclickable cell
                var btn = s.gameObject.AddComponent<Button>();
                btn.targetGraphic = cell;
                btn.interactable = false;
                RectTransform iconRt = Place("Icon", s, 4, 4, 32, 32, false);
                var icon = iconRt.gameObject.AddComponent<Image>();
                icon.raycastTarget = false;
                icon.enabled = false;
                pSlots.GetArrayElementAtIndex(i).objectReferenceValue = btn;
                pIcons.GetArrayElementAtIndex(i).objectReferenceValue = icon;
                // A right-button drag carries a known spell to the hotkey bar (sub_557CF0); the tray
                // names the spell at run time.
                s.gameObject.AddComponent<HotkeyDragSource>().Kind = Arcanum.Runtime.World.HotkeyKind.Spell;
            }
            traySo.ApplyModifiedProperties();
            tray.gameObject.SetActive(false);

            // Turn-based AP bar (engine combat_ui.c): AP_Bar art 294 at (222,412) — just above the bottom
            // panel — with 20 point dots at the engine slot positions and the end-turn arrow (art 297) at
            // window-relative (320,9). TurnBar (on an always-active holder) shows the panel only during a
            // turn-based fight and fills the dots green-remaining/orange-spent.
            RectTransform tbHolder = Place("TurnBar", col, 0, 0, 800, 600, false); // full design rect —
            // the panel anchors from ITS bottom, so a zero-size holder would hoist it to the top edge
            var turnBar = tbHolder.gameObject.AddComponent<Arcanum.Runtime.UI.TurnBar>();
            RectTransform tbPanel = Place("Panel", tbHolder, 222, 412, 356, 30, true);
            var tbBg = tbPanel.gameObject.AddComponent<Image>();
            tbPanel.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(294);
            tbBg.raycastTarget = true; // the strip eats its own clicks

            var tbSo = new SerializedObject(turnBar);
            int[] dotX = { 22, 35, 48, 61, 74, 93, 106, 119, 132, 145, 164, 177, 190, 203, 216, 235, 248, 261, 274, 287 };
            SerializedProperty pDots = tbSo.FindProperty("_dots");
            pDots.arraySize = dotX.Length;
            for (int i = 0; i < dotX.Length; i++)
            {
                RectTransform d = Place($"Dot{i}", tbPanel, dotX[i], 10, 11, 12, false);
                var dot = d.gameObject.AddComponent<Image>();
                dot.raycastTarget = false;
                dot.enabled = false; // TurnBar assigns green/orange sprites at runtime
                pDots.GetArrayElementAtIndex(i).objectReferenceValue = dot;
            }
            RectTransform endTurn = Place("EndTurn", tbPanel, 320, 9, 31, 15, false);
            var endImg = endTurn.gameObject.AddComponent<Image>();
            endTurn.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(297);
            var endBtn = endTurn.gameObject.AddComponent<Button>();
            endBtn.targetGraphic = endImg;
            tbSo.FindProperty("_panel").objectReferenceValue = tbPanel.gameObject;
            tbSo.FindProperty("_endTurnBtn").objectReferenceValue = endBtn;
            tbSo.ApplyModifiedProperties();
            tbPanel.gameObject.SetActive(false);

            // Dev turn-order strip below the top bar (visible in TB fights): TurnOrderBar builds a cell per
            // combatant at runtime — order number, avatar, AP — so the builder only places the backdrop.
            RectTransform toHolder = Place("TurnOrderBar", col, 0, 0, 800, 600, false); // full design rect
            var orderBar = toHolder.gameObject.AddComponent<Arcanum.Runtime.UI.TurnOrderBar>();
            RectTransform toPanel = Place("Panel", toHolder, 160, 44, 480, 54, false); // just under the 41px top bar
            toPanel.pivot = new Vector2(0.5f, 1f); // it shrinks to its cells about the middle
            toPanel.anchoredPosition += new Vector2(240f, 0f);
            var toBg = toPanel.gameObject.AddComponent<Image>();
            toBg.color = new Color(0.03f, 0.03f, 0.03f, 1f);
            toBg.raycastTarget = false; // purely informational — never eats world clicks
            var toSo = new SerializedObject(orderBar);
            toSo.FindProperty("_panel").objectReferenceValue = toPanel.gameObject;
            toSo.ApplyModifiedProperties();
            toPanel.gameObject.SetActive(false);

            // Time-advance popup, opened by the clock/rest button (hidden until toggled).
            RestMenu restPanel = AddRestPanel(col);

            // Dialogue container fills the column; the replies are listed over the world view.
            RectTransform dlg = NewRect("Dialog", col);
            dlg.anchorMin = Vector2.zero; dlg.anchorMax = Vector2.one; dlg.offsetMin = Vector2.zero; dlg.offsetMax = Vector2.zero;

            RectTransform opts = Place("Options", dlg, 200, 341, 400, 100, true);
            opts.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.5f);
            var vlg = opts.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 3; vlg.padding = new RectOffset(6, 6, 3, 3);
            vlg.childControlWidth = true; vlg.childForceExpandWidth = true;
            vlg.childControlHeight = false; vlg.childForceExpandHeight = false;
            vlg.childAlignment = TextAnchor.UpperLeft;

            var tmplGo = new GameObject("OptionTemplate", typeof(RectTransform), typeof(Image), typeof(DialogReplyButton), typeof(LayoutElement));
            ((RectTransform)tmplGo.transform).SetParent(opts, false);
            ((RectTransform)tmplGo.transform).sizeDelta = new Vector2(0, 16);
            tmplGo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.06f);
            tmplGo.GetComponent<LayoutElement>().minHeight = 16;
            TMP_Text tmplLabel = TextAt("Label", (RectTransform)tmplGo.transform, 0, 0, 0, 0, 12, TextAlignmentOptions.TopLeft, false);
            Stretch(tmplLabel.rectTransform, 4, 0, 4, 0);
            tmplLabel.color = Color.white;
            tmplLabel.textWrappingMode = TextWrappingModes.NoWrap;
            tmplLabel.enableAutoSizing = true;
            tmplLabel.fontSizeMin = 7;
            tmplLabel.fontSizeMax = 12;
            tmplLabel.overflowMode = TextOverflowModes.Ellipsis;
            OriginalFont.Set(tmplLabel, OriginalFont.Flare12, hasShadow: true); // tc_init (tc.c)
            var reply = tmplGo.GetComponent<DialogReplyButton>();
            reply.transition = Selectable.Transition.None;
            reply.navigation = new Navigation { mode = Navigation.Mode.None };
            tmplGo.SetActive(false);

            HudVial health = AddVial("HealthBar", col, 14, 472, HudVial.HealthArt);
            HudVial fatigue = AddVial("FatigueBar", col, 754, 473, HudVial.FatigueArt);
            TMP_Text healthText = TextAt("HealthText", col, 15, 578, 29, 12, 10, TextAlignmentOptions.Center, true);
            TMP_Text fatigueText = TextAt("FatigueText", col, 755, 578, 27, 12, 10, TextAlignmentOptions.Center, true);
            TMP_Text moneyText = TextAt("MoneyText", col, 104, 512, 50, 20, 12, TextAlignmentOptions.Center, true);

            // ROTWIN_TYPE_BROADCAST. Place the label relative to the frame at (196,492).
            RectTransform speech = Place("Broadcast", col, 196, 492, 410, 107, true);
            speech.gameObject.AddComponent<Image>();
            speech.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(291);
            TMP_Text speechText = TextAt("Words", speech, 24, 11, 350, 82, 13, TextAlignmentOptions.TopLeft, false);
            speechText.richText = false;
            speechText.color = new Color32(120, 120, 175, 255);
            speech.gameObject.SetActive(false);
            AddFollowers(rt);
            TouchActionMenu actionMenu = AddTouchActions(rt);

            var hud = root.AddComponent<InterfaceHud>();
            var so = new SerializedObject(hud);
            so.FindProperty("_actionMenu").objectReferenceValue = actionMenu;
            so.FindProperty("_dialogRoot").objectReferenceValue = dlg.gameObject;
            so.FindProperty("RestPanel").objectReferenceValue = restPanel;
            so.FindProperty("MessagePanel").objectReferenceValue = messageWindow;
            so.FindProperty("SpeechPanel").objectReferenceValue = speech.gameObject;
            so.FindProperty("SpeechText").objectReferenceValue = speechText;
            so.FindProperty("SpeechFontArt").intValue = OriginalFont.Flare12; // tb_init (tb.c)
            so.FindProperty("_dialogOptions").objectReferenceValue = opts;
            so.FindProperty("_optionTemplate").objectReferenceValue = tmplGo.GetComponent<Button>();
            so.FindProperty("HealthVial").objectReferenceValue = health;
            so.FindProperty("FatigueVial").objectReferenceValue = fatigue;
            so.FindProperty("ExperienceGauge").objectReferenceValue = experienceGauge;
            so.FindProperty("_healthText").objectReferenceValue = healthText;
            so.FindProperty("_fatigueText").objectReferenceValue = fatigueText;
            so.FindProperty("_moneyText").objectReferenceValue = moneyText;
            so.FindProperty("FateText").objectReferenceValue = fateText;
            so.FindProperty("_spellTray").objectReferenceValue = trayComp;
            so.FindProperty("ItemSpells").objectReferenceValue = itemSpells;
            so.FindProperty("SkillBar").objectReferenceValue = skillBar;
            so.FindProperty("QuantityBar").objectReferenceValue = quantityBar;
            so.ApplyModifiedProperties();

            return root;
        }

        // The message window of the bottom bar (engine intgame.c: ROTWIN_TYPE_MSG text frame
        // {211,503,383,82}; intgame_message_draw 0x5529C0). The engine's rects are relative to the bottom
        // bar's window {0,441}: the picture at (217,69) → screen (217,510); the header {290,63,291,19};
        // the rows {290,87,291,18} and {290,105,291,18}; the wrapped text in {290,63,291,78} (alone),
        // {290,87,291,54} (under the header) or {290,105,291,36} (under one more row). (The engine's
        // three wide rects without the picture, 0x5C7148-0x5C7168, are never reached — see
        // HudMessageWindow.Draw.) Its two halves are invisible buttons, 382×41 at (210,504) and (210,545) (stru_5C65F8,
        // intgame.c:300-304, :3892): a click steps back / forward through the kept messages. The
        // engine's faces are Morph15 (header) and Flare12 (the rest), white; here TextMeshPro at their
        // sizes.
        private static HudMessageWindow AddMessageWindow(RectTransform col)
        {
            RectTransform holder = NewRect("MessageWindow", col);
            Stretch(holder, 0, 0, 0, 0);
            var window = holder.gameObject.AddComponent<HudMessageWindow>();
            var so = new SerializedObject(window);

            so.FindProperty("OlderButton").objectReferenceValue = MessageHalf("Older", holder, 504);
            so.FindProperty("NewerButton").objectReferenceValue = MessageHalf("Newer", holder, 545);

            RectTransform icon = Place("Icon", holder, 217, 510, 64, 64, true);
            icon.pivot = new Vector2(0f, 1f); // grows down and right from (217,510) when sized to its art
            icon.anchoredPosition = new Vector2(217, DesignH - 510);
            var iconImage = icon.gameObject.AddComponent<Image>();
            iconImage.raycastTarget = false;
            iconImage.enabled = false;
            so.FindProperty("Icon").objectReferenceValue = iconImage;

            const int HeaderSize = 15, TextSize = 12;
            so.FindProperty("Header").objectReferenceValue =
                MessageText("Header", holder, 290, 504, 291, 19, HeaderSize, TextAlignmentOptions.TopLeft, false, OriginalFont.Morph15);
            so.FindProperty("HeaderRight").objectReferenceValue =
                MessageText("HeaderRight", holder, 290, 504, 291, 19, TextSize, TextAlignmentOptions.TopRight, false);
            so.FindProperty("Second").objectReferenceValue =
                MessageText("Second", holder, 290, 528, 291, 18, TextSize, TextAlignmentOptions.TopLeft, false);
            so.FindProperty("SecondRight").objectReferenceValue =
                MessageText("SecondRight", holder, 290, 528, 291, 18, TextSize, TextAlignmentOptions.TopRight, false);
            so.FindProperty("Third").objectReferenceValue =
                MessageText("Third", holder, 290, 546, 291, 18, TextSize, TextAlignmentOptions.TopLeft, false);
            so.FindProperty("ThirdRight").objectReferenceValue =
                MessageText("ThirdRight", holder, 290, 546, 291, 18, TextSize, TextAlignmentOptions.TopRight, false);
            so.FindProperty("Fourth").objectReferenceValue =
                MessageText("Fourth", holder, 290, 564, 291, 18, TextSize, TextAlignmentOptions.TopLeft, false);
            so.FindProperty("FourthRight").objectReferenceValue =
                MessageText("FourthRight", holder, 290, 564, 291, 18, TextSize, TextAlignmentOptions.TopRight, false);
            so.FindProperty("BodyWhole").objectReferenceValue =
                MessageText("BodyWhole", holder, 290, 504, 291, 78, TextSize, TextAlignmentOptions.TopLeft, true);
            so.FindProperty("BodyUnderHeader").objectReferenceValue =
                MessageText("BodyUnderHeader", holder, 290, 528, 291, 54, TextSize, TextAlignmentOptions.TopLeft, true);
            so.FindProperty("BodyUnderSecond").objectReferenceValue =
                MessageText("BodyUnderSecond", holder, 290, 546, 291, 36, TextSize, TextAlignmentOptions.TopLeft, true);
            // A plain string and the description of the thing under the pointer: centred both ways in
            // the window's text frame (intgame_message_window_write_text_centered).
            so.FindProperty("Centered").objectReferenceValue =
                MessageText("Centered", holder, 211, 503, 383, 82, TextSize, TextAlignmentOptions.Center, true);
            so.ApplyModifiedProperties();
            return window;
        }

        private static TMP_Text MessageText(string name, Transform parent, int x, int y, int w, int h, int size,
            TextAlignmentOptions align, bool wraps, int font = OriginalFont.Flare12)
        {
            TMP_Text text = TextAt(name, parent, x, y, w, h, size, align, true);
            text.color = Color.white;
            text.textWrappingMode = wraps ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Truncate; // the engine cuts what does not fit
            if (font > 0) OriginalFont.Set(text, font);
            text.text = "";
            return text;
        }

        private static Button MessageHalf(string name, Transform parent, int y)
        {
            RectTransform half = Place(name, parent, 210, y, 382, 41, true);
            var hit = half.gameObject.AddComponent<Image>();
            hit.color = new Color(1f, 1f, 1f, 0f);
            var button = half.gameObject.AddComponent<Button>();
            button.targetGraphic = hit;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            return button;
        }

        // The follower portraits (engine follower_ui.c), on the SCREEN's left edge rather than the 800
        // column's: six 40x49 slots from (11,50) every 62 px (follower_ui_button_rects) — frame art 503,
        // the 32x32 portrait at (4,4), the health bar (art 505) at (3,39) and the fatigue bar (art 504)
        // at (3,44), both cut to the percentage left by FollowerPanel. The fold-away button (0,428,67,13)
        // and the two scroll buttons (0,415,33,13 / 33,415,34,13) sit on the bottom bar; FollowerPanel
        // drops them to the screen's edge on a wide screen. The menu beside a slot is the engine's command
        // menu (art 826) — see FollowerPanel.
        private static void AddFollowers(RectTransform root)
        {
            RectTransform layer = NewRect("Followers", root);
            Stretch(layer, 0, 0, 0, 0);
            var panel = layer.gameObject.AddComponent<FollowerPanel>();
            var so = new SerializedObject(panel);
            SerializedProperty slots = so.FindProperty("Slots");
            SerializedProperty portraits = so.FindProperty("Portraits");
            SerializedProperty healthBars = so.FindProperty("HealthBars");
            SerializedProperty fatigueBars = so.FindProperty("FatigueBars");
            SerializedProperty tints = so.FindProperty("Tints");
            slots.arraySize = portraits.arraySize = healthBars.arraySize = fatigueBars.arraySize = tints.arraySize = FollowerPanel.SlotCount;
            for (int i = 0; i < FollowerPanel.SlotCount; i++)
            {
                RectTransform slot = Place($"Slot{i}", layer, 11, 50 + 62 * i, 40, 49, false);
                var frame = slot.gameObject.AddComponent<Image>();
                slot.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(503);
                var button = slot.gameObject.AddComponent<Button>();
                button.targetGraphic = frame;
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };

                var portrait = Place("Portrait", slot, 4, 4, 32, 32, false).gameObject.AddComponent<Image>();
                portrait.raycastTarget = false;
                portrait.enabled = false;
                var tint = Place("Tint", slot, 4, 4, 32, 32, false).gameObject.AddComponent<Image>();
                tint.color = Color.red; // tig_color_make(255, 0, 0), added to the portrait
                tint.raycastTarget = false;

                slots.GetArrayElementAtIndex(i).objectReferenceValue = button;
                portraits.GetArrayElementAtIndex(i).objectReferenceValue = portrait;
                tints.GetArrayElementAtIndex(i).objectReferenceValue = tint;
                healthBars.GetArrayElementAtIndex(i).objectReferenceValue = AddFollowerBar("Health", slot, 39, 505);
                fatigueBars.GetArrayElementAtIndex(i).objectReferenceValue = AddFollowerBar("Fatigue", slot, 44, 504);
            }

            // Bottom-left; its bottom edge is the bottom bar's top (y = 441) until FollowerPanel moves it.
            RectTransform special = NewRect("SpecialButtons", layer);
            special.anchorMin = special.anchorMax = special.pivot = Vector2.zero;
            special.sizeDelta = new Vector2(67, 26);
            special.anchoredPosition = new Vector2(0, 159);
            so.FindProperty("SpecialButtons").objectReferenceValue = special;
            so.FindProperty("ToggleButton").objectReferenceValue = AddFollowerButton("Toggle", special, 0, 0, 67, 13, 501);
            so.FindProperty("ScrollUpButton").objectReferenceValue = AddFollowerButton("ScrollUp", special, 0, 13, 33, 13, 506);
            so.FindProperty("ScrollDownButton").objectReferenceValue = AddFollowerButton("ScrollDown", special, 33, 13, 34, 13, 508);

            // The command menu (follower_ui_drop_down_menu_create): art 826 (136x148) beside the slot
            // whose portrait took the secondary button — FollowerPanel moves it there —, eight rows of
            // 118x15 from (10, 3), 18 px apart. The texts are mes/follower_ui.mes 0-7, set when it opens;
            // the engine draws them in flare12 (art 229), white, grey when off, (255,210,0) under the pointer.
            RectTransform menu = Place("Menu", layer, 51, 50, 136, 148, false);
            menu.gameObject.AddComponent<Image>();
            menu.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(826);
            SerializedProperty rows = so.FindProperty("MenuRows"), labels = so.FindProperty("MenuLabels");
            rows.arraySize = labels.arraySize = FollowerPanel.CommandCount;
            for (int i = 0; i < FollowerPanel.CommandCount; i++)
            {
                RectTransform row = Place("Row" + i, menu, 10, 3 + 18 * i, 118, 15, false);
                var hit = row.gameObject.AddComponent<Image>();
                hit.color = new Color(1f, 1f, 1f, 0f);
                var button = row.gameObject.AddComponent<Button>();
                button.targetGraphic = hit;
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                TMP_Text label = TextAt("Label", row, 0, 0, 118, 15, 12, TextAlignmentOptions.MidlineLeft, false);
                label.color = Color.white;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                rows.GetArrayElementAtIndex(i).objectReferenceValue = button;
                labels.GetArrayElementAtIndex(i).objectReferenceValue = label;
            }

            so.FindProperty("Menu").objectReferenceValue = menu;
            so.ApplyModifiedProperties();
        }

        // The buttons a tap brings up over a thing in the world (ours, for touch screens — see
        // TouchActionMenu): over the whole screen and everything else of the HUD, a see-through sheet
        // that takes the tap meant to put them away, and a panel with the thing's name over a row of
        // buttons a finger can press. TouchActionMenu moves the panel over the thing.
        private static TouchActionMenu AddTouchActions(RectTransform root)
        {
            const int count = 3, itemWidth = 104, itemHeight = 44;

            RectTransform layer = NewRect("TouchActions", root);
            Stretch(layer, 0, 0, 0, 0);

            RectTransform sheet = NewRect("Blocker", layer);
            Stretch(sheet, 0, 0, 0, 0);
            var sheetImage = sheet.gameObject.AddComponent<Image>();
            sheetImage.color = Color.clear;
            var blocker = sheet.gameObject.AddComponent<Button>();
            blocker.targetGraphic = sheetImage;
            blocker.transition = Selectable.Transition.None;
            blocker.navigation = new Navigation { mode = Navigation.Mode.None };

            RectTransform panel = NewRect("Panel", layer);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0f);
            panel.gameObject.AddComponent<Image>().color = new Color(0.05f, 0.05f, 0.06f, 0.92f);
            var column = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            column.spacing = 4;
            column.padding = new RectOffset(6, 6, 4, 6);
            column.childControlWidth = column.childControlHeight = true;
            column.childForceExpandWidth = true;
            column.childForceExpandHeight = false;
            var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            TMP_Text title = TextAt("Title", panel, 0, 0, 0, 0, 15, TextAlignmentOptions.Center, false);
            title.fontStyle = FontStyles.Bold;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.overflowMode = TextOverflowModes.Ellipsis;
            title.gameObject.AddComponent<LayoutElement>().minHeight = 20;

            RectTransform row = NewRect("Buttons", panel);
            var line = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            line.spacing = 6;
            line.childControlWidth = line.childControlHeight = true;
            line.childForceExpandWidth = line.childForceExpandHeight = false;

            var menu = layer.gameObject.AddComponent<TouchActionMenu>();
            var so = new SerializedObject(menu);
            SerializedProperty items = so.FindProperty("Items");
            SerializedProperty labels = so.FindProperty("Labels");
            items.arraySize = labels.arraySize = count;
            for (int i = 0; i < count; i++)
            {
                var item = new GameObject($"Action{i}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
                var rect = (RectTransform)item.transform;
                rect.SetParent(row, false);
                var image = item.GetComponent<Image>();
                image.color = new Color(1f, 1f, 1f, 0.16f);
                var button = item.GetComponent<Button>();
                button.targetGraphic = image;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                var size = item.GetComponent<LayoutElement>();
                size.minWidth = size.preferredWidth = itemWidth;
                size.minHeight = size.preferredHeight = itemHeight;
                TMP_Text text = TextAt("Label", rect, 0, 0, 0, 0, 17, TextAlignmentOptions.Center, false);
                Stretch(text.rectTransform, 4, 0, 4, 0);
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.text = "Action";
                items.GetArrayElementAtIndex(i).objectReferenceValue = button;
                labels.GetArrayElementAtIndex(i).objectReferenceValue = text;
            }
            so.FindProperty("Blocker").objectReferenceValue = blocker;
            so.FindProperty("Panel").objectReferenceValue = panel;
            so.FindProperty("Title").objectReferenceValue = title;
            so.ApplyModifiedPropertiesWithoutUndo();
            return menu;
        }

        // A bar of a follower slot: the art's own 34x3, filled from the left.
        private static Image AddFollowerBar(string name, RectTransform slot, int y, int art)
            => AddFillBar(name, slot, 3, y, 34, 3, art, false, 1f);

        // x, y from the holder's bottom-left corner.
        private static Button AddFollowerButton(string name, RectTransform holder, int x, int y, int w, int h, int art)
        {
            RectTransform rect = NewRect(name, holder);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(w, h);
            var image = rect.gameObject.AddComponent<Image>();
            rect.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            return button;
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            return rt;
        }

        // Place at design coords (x from the centred 800 column's left, y from the top) within an 800-wide
        // parent. fromBottom anchors to the bottom edge instead, so the bottom band sticks there at any height.
        private static RectTransform Place(string name, Transform parent, int x, int y, int w, int h, bool fromBottom)
        {
            RectTransform rt = NewRect(name, parent);
            rt.sizeDelta = new Vector2(w, h);
            if (fromBottom)
            {
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 0);
                rt.anchoredPosition = new Vector2(x, DesignH - y - h);
            }
            else
            {
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
                rt.anchoredPosition = new Vector2(x, -y);
            }
            return rt;
        }

        private static void AddBar(string name, Transform parent, int x, int y, int w, int h, string artPath, bool fromBottom)
        {
            RectTransform bar = Place(name, parent, x, y, w, h, fromBottom);
            bar.gameObject.AddComponent<Image>();
            bar.gameObject.AddComponent<UiSpriteRef>().ArtPath = artPath;
        }

        // The engine's sleep / wait menu (sleep_ui.c 0x57B4F0): window art 565 (sleep_base, 227x152) at
        // (573, 42) under the clock; eight rows, each a small button (art 293, 18x13) at (8, 3 + 18i) and
        // its label at (36, 2 + 18i), 191x18, white. The labels are sleepui.mes lines, set when it opens.
        // The skills tab of the rotating window (skill_ui.c; intgame.c:420): background art 274
        // (Skill_Rot, 410x107) at (196, 492) where the spells tab has its own, four 32x32 buttons at
        // y = 514 — Prowling 279, Pick Pocket 280, Disarm Traps 282, Repair 278 (their pressed frame is not used) —
        // and the caption of the one under the pointer in (208, 567, 387, 18). Hidden until the Skills
        // button or its key brings it up.
        private static SkillTray AddSkillBar(Transform col)
        {
            int[] buttonX = { 288, 351, 414, 477 };
            int[] buttonArt = { 279, 280, 282, 278 };
            RectTransform tray = Place("SkillBar", col, 0, 0, 800, 600, false);
            var bar = tray.gameObject.AddComponent<SkillTray>();
            RectTransform background = Place("Background", tray, 196, 492, 410, 107, true);
            background.gameObject.AddComponent<Image>().raycastTarget = true; // the bar never clicks through to the world
            background.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(274);
            var so = new SerializedObject(bar);
            SerializedProperty buttons = so.FindProperty("Buttons");
            buttons.arraySize = SkillTray.ButtonCount;
            for (int i = 0; i < SkillTray.ButtonCount; i++)
            {
                RectTransform rect = Place("Skill" + i, tray, buttonX[i], 514, 32, 32, true);
                var image = rect.gameObject.AddComponent<Image>();
                string art = EditorUiArt.InterfacePath(buttonArt[i]);
                rect.gameObject.AddComponent<UiSpriteRef>().ArtPath = art;
                var button = rect.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                buttons.GetArrayElementAtIndex(i).objectReferenceValue = button;
                // A right-button drag carries the skill to the hotkey bar (sub_557B60).
                var carried = rect.gameObject.AddComponent<HotkeyDragSource>();
                carried.Kind = Arcanum.Runtime.World.HotkeyKind.Skill;
                carried.Data = i;
            }

            TMP_Text caption = TextAt("Caption", tray, 208, 567, 387, 18, 13, TextAlignmentOptions.Center, true);
            caption.color = Color.white;
            so.FindProperty("Caption").objectReferenceValue = caption;
            so.ApplyModifiedPropertiesWithoutUndo();
            tray.gameObject.SetActive(false);
            return bar;
        }

        // The "how many" tab of the rotating window (intgame.c:296, :438, :4647): background art 298 at
        // (196, 492); Take All art 299 at (364, 548), plus 805 at (479, 547), minus 804 at (479, 559), OK
        // 33 at (545, 506), Cancel 32 at (545, 557), each the size of its art (416x112 the background,
        // 23x23, 13x10, 13x10, 38x37, 38x37); the picture of what is counted at (269, 534) and the
        // six-digit count at (404, 545) (both given in the bottom window's own coordinates, 441 down
        // the screen). Hidden until a stack is split.
        private static QuantityTray AddQuantityBar(Transform col)
        {
            RectTransform tray = Place("QuantityBar", col, 0, 0, 800, 600, false);
            var bar = tray.gameObject.AddComponent<QuantityTray>();
            RectTransform background = Place("Background", tray, 196, 492, 416, 112, true);
            background.gameObject.AddComponent<Image>().raycastTarget = true;
            background.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(298);
            var so = new SerializedObject(bar);
            (string field, string name, int x, int y, int w, int h, int art)[] buttons =
            {
                ("TakeAllButton", "TakeAll", 364, 548, 23, 23, 299), ("PlusButton", "Plus", 479, 547, 13, 10, 805),
                ("MinusButton", "Minus", 479, 559, 13, 10, 804), ("OkButton", "Ok", 545, 506, 38, 37, 33),
                ("CancelButton", "Cancel", 545, 557, 38, 37, 32),
            };
            foreach ((string field, string name, int x, int y, int w, int h, int art) in buttons)
            {
                RectTransform rect = Place(name, tray, x, y, w, h, true);
                var image = rect.gameObject.AddComponent<Image>();
                rect.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
                var button = rect.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                so.FindProperty(field).objectReferenceValue = button;
            }

            RectTransform icon = Place("Icon", tray, 269, 534, 32, 32, true);
            var iconImage = icon.gameObject.AddComponent<Image>();
            iconImage.raycastTarget = false;
            iconImage.preserveAspect = true;
            so.FindProperty("Icon").objectReferenceValue = iconImage;
            TMP_Text number = TextAt("Number", tray, 404, 546, 56, 16, 13, TextAlignmentOptions.Right, true);
            number.color = Color.black; // the roller's drum is light
            so.FindProperty("Number").objectReferenceValue = number;
            so.ApplyModifiedPropertiesWithoutUndo();
            tray.gameObject.SetActive(false);
            return bar;
        }

        // The hotkey bar (engine hotkey_ui.c): ten 32×32 slots at y 445, at the x of the table at
        // 0x5CB4BC — the bottom bar's art already shows their frames, so an empty slot draws nothing.
        // The number of an item slot sits four pixels above the slot (screen y 441, hotkey_ui.c:560).
        private static void AddHotkeyBar(Transform col)
        {
            int[] slotX = { 198, 237, 276, 315, 354, 418, 456, 495, 534, 573 };
            RectTransform root = Place("HotkeyBar", col, 0, 0, 800, 600, false);
            var bar = root.gameObject.AddComponent<HotkeyBar>();
            var so = new SerializedObject(bar);
            SerializedProperty recent = so.FindProperty("Recent");
            recent.arraySize = 2;
            for (int i = 0; i < 2; i++)
            {
                RectTransform cell = Place($"Recent{i}", root, 69 + 45 * i, 548, 32, 32, true);
                var image = cell.gameObject.AddComponent<Image>();
                image.preserveAspect = true;
                var button = cell.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                recent.GetArrayElementAtIndex(i).objectReferenceValue = button;
            }
            SerializedProperty icons = so.FindProperty("Icons"), counts = so.FindProperty("Counts");
            icons.arraySize = counts.arraySize = slotX.Length;
            for (int i = 0; i < slotX.Length; i++)
            {
                RectTransform slot = Place("Hotkey" + i, root, slotX[i], 445, 32, 32, true);
                var hit = slot.gameObject.AddComponent<Image>(); // takes the click, the drop and the drag
                hit.color = new Color(1f, 1f, 1f, 0f);
                var view = slot.gameObject.AddComponent<HotkeySlotView>();
                view.Index = i;
                var viewSo = new SerializedObject(view);
                viewSo.FindProperty("Bar").objectReferenceValue = bar;
                viewSo.ApplyModifiedPropertiesWithoutUndo();

                RectTransform iconRect = NewRect("Icon", slot);
                iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(0.5f, 0.5f);
                iconRect.anchoredPosition = Vector2.zero;
                iconRect.sizeDelta = new Vector2(32, 32);
                var icon = iconRect.gameObject.AddComponent<Image>();
                icon.raycastTarget = false;
                icon.enabled = false;
                icons.GetArrayElementAtIndex(i).objectReferenceValue = icon;

                TMP_Text count = TextAt("Count" + i, root, slotX[i] + 2, 441, 30, 12, 10, TextAlignmentOptions.TopLeft, true);
                count.color = Color.white;
                count.raycastTarget = false;
                count.text = "";
                counts.GetArrayElementAtIndex(i).objectReferenceValue = count;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // The bottom bar's ten-segment XP gauge (intgame_refresh_experience_gauges, retail 0x556C20): the
        // track is already part of the bottom bar's own art, same as the hotkey slot frames above — only the
        // ten lit pips (interface arts 773-782, 36 to 40 wide and 10 high, screen y 478) and the thin "mag"
        // fill underneath them (772, a 372x3 strip at 216,488) are drawn over it. The engine redraws the strip
        // by cropping its source rect to <c>width * (cnt % 100) / 100</c> — a fillAmount bar, not an on/off glow.
        private static ExperienceGaugeBar AddExperienceGauge(Transform col)
        {
            int[] segmentX = { 211, 249, 287, 327, 365, 403, 439, 478, 516, 555 };
            int[] segmentWidth = { 38, 38, 40, 38, 38, 36, 39, 38, 39, 39 }; // each picture's own
            RectTransform root = Place("ExperienceGauge", col, 0, 0, 800, 600, false);
            var gauge = root.gameObject.AddComponent<ExperienceGaugeBar>();
            var so = new SerializedObject(gauge);
            SerializedProperty segments = so.FindProperty("Segments");
            segments.arraySize = segmentX.Length;
            for (int i = 0; i < segmentX.Length; i++)
            {
                RectTransform seg = Place("Segment" + i, root, segmentX[i], 478, segmentWidth[i], 10, true);
                seg.gameObject.AddComponent<Image>().raycastTarget = false;
                seg.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(773 + i);
                segments.GetArrayElementAtIndex(i).objectReferenceValue = seg.gameObject;
            }
            Image partial = AddFillBar("Partial", root, 216, 488, 372, 3, 772, true, 0f);
            so.FindProperty("Partial").objectReferenceValue = partial;

            so.ApplyModifiedPropertiesWithoutUndo();
            return gauge;
        }

        // A horizontal-filled bar, left-anchored: the sprite's own strip, cropped from the right as
        // fillAmount shrinks. The type is set AFTER UiSpriteRef — its editor preview applies the sprite
        // immediately and must not get a chance to reset a not-yet-Filled image back to Simple before the
        // prefab is saved (see CharacterSheetBuilder.Gauge, which shares the same quirk).
        private static Image AddFillBar(string name, Transform parent, int x, int y, int w, int h, int art,
            bool fromBottom, float initialFill)
        {
            var bar = Place(name, parent, x, y, w, h, fromBottom).gameObject.AddComponent<Image>();
            bar.raycastTarget = false;
            bar.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
            bar.type = Image.Type.Filled;
            bar.fillMethod = Image.FillMethod.Horizontal;
            bar.fillOrigin = (int)Image.OriginHorizontal.Left;
            bar.fillAmount = initialFill;
            return bar;
        }

        private static RestMenu AddRestPanel(Transform parent)
        {
            const int rows = 8, rowStep = 18;
            RectTransform panel = Place("RestPanel", parent, 573, 42, 227, 152, false);
            panel.gameObject.AddComponent<Image>();
            panel.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(565);
            var menu = panel.gameObject.AddComponent<RestMenu>();
            var so = new SerializedObject(menu);
            SerializedProperty buttons = so.FindProperty("Rows"), labels = so.FindProperty("Labels");
            buttons.arraySize = labels.arraySize = rows;
            for (int i = 0; i < rows; i++)
            {
                // The whole row answers the click, not only the 18x13 button art.
                RectTransform row = Place("Row" + i, panel, 4, 2 + rowStep * i, 219, rowStep, false);
                var hit = row.gameObject.AddComponent<Image>();
                hit.color = new Color(1f, 1f, 1f, 0f);
                var button = row.gameObject.AddComponent<Button>();
                button.targetGraphic = hit;
                RectTransform icon = Place("Button", row, 4, 1, 18, 13, false);
                icon.gameObject.AddComponent<Image>().raycastTarget = false;
                icon.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(293);
                TMP_Text label = TextAt("Label", row, 32, 0, 191, rowStep, 13, TextAlignmentOptions.MidlineLeft, false);
                label.color = Color.white;
                buttons.GetArrayElementAtIndex(i).objectReferenceValue = button;
                labels.GetArrayElementAtIndex(i).objectReferenceValue = label;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            panel.gameObject.SetActive(false);
            return menu;
        }

        private static void AddClock(string name, Transform parent, int x, int y, int w, int h)
        {
            RectTransform rt = Place(name, parent, x, y, w, h, false); // top band, 128×30 mask window
            var clk = rt.gameObject.AddComponent<DayNightClock>(); // RequireComponent adds the RectMask2D
            clk.StripArt = EditorUiArt.InterfacePath(207); // clk_timestrip — scrolled behind the mask at runtime
        }

        private static HudButton AddButton(string name, Transform parent, int x, int y, int w, int h, string artPath, HudAction action,
            bool fromBottom = false, string highlightArtPath = null)
        {
            // Top-left pivot so HudButton.SetNativeSize grows the button *down* — its top edge stays at the engine
            // y. (A bottom pivot would grow it up and lift it above where the art belongs.)
            RectTransform brt = NewRect(name, parent);
            brt.sizeDelta = new Vector2(w, h);
            brt.pivot = new Vector2(0f, 1f);
            brt.anchorMin = brt.anchorMax = new Vector2(0f, fromBottom ? 0f : 1f);
            brt.anchoredPosition = new Vector2(x, fromBottom ? DesignH - y : -y);
            var img = brt.gameObject.AddComponent<Image>();
            var btn = brt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var hb = brt.gameObject.AddComponent<HudButton>();
            hb.ArtPath = artPath;
            hb.Action = action;
            hb.HighlightArtPath = highlightArtPath;
            return hb;
        }

        private static TMP_Text TextAt(string name, Transform parent, int x, int y, int w, int h, int size, TextAlignmentOptions align, bool fromBottom)
        {
            var t = Place(name, parent, x, y, w, h, fromBottom).gameObject.AddComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null) t.font = TMP_Settings.defaultFontAsset; // requires TMP Essentials
            t.fontSize = size;
            t.alignment = align;
            t.color = new Color(0.92f, 0.88f, 0.78f);
            // Display-only text must NEVER eat clicks: TMP defaults to raycastTarget=true, and the wide
            // Rollover label (211,507,383,84) sat exactly over the spell tray's slot row, silently
            // swallowing every click on the spell icons.
            t.raycastTarget = false;
            return t;
        }

        private static HudVial AddVial(string name, Transform col, int x, int y, int art)
        {
            RectTransform frame = Place(name, col, x, y, HudVial.Width, HudVial.Height, true);
            var vial = frame.gameObject.AddComponent<HudVial>();
            // Retail copies the top left of the 34x90 clear vial into the 28x88 opening.
            RectTransform glass = Place("Glass", frame, 0, 0, 34, HudVial.GlassHeight, false);
            vial.Glass = glass.gameObject.AddComponent<Image>();
            vial.Glass.raycastTarget = false;
            vial.Glass.type = Image.Type.Filled;
            vial.Glass.fillMethod = Image.FillMethod.Vertical;
            vial.Glass.fillOrigin = (int)Image.OriginVertical.Top;
            vial.Glass.fillAmount = 0f;
            glass.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(HudVial.GlassArt);

            RectTransform fill = Place(name + "Fill", frame, 0, -HudVial.Surface, HudVial.Width, HudVial.Height + HudVial.Surface, false);
            vial.Liquid = fill.gameObject.AddComponent<Image>();
            vial.Liquid.raycastTarget = false;
            fill.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
            return vial;
        }

        private static void Stretch(RectTransform rt, float l, float t, float r, float b)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -t);
        }
    }
}
