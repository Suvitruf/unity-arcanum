using System.IO;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the Character Sheet window over the engine's charedit background (interface art #22,
    /// 800×400). Every coordinate below is from charedit_ui.c: the header block (stru_5C8150), the 8
    /// primary-stat values (stru_5C7E70) with their "+" spend buttons (stru_5C7F88, art 24), HP/fatigue,
    /// the derived-stat block (stru_5C81E0), resistances, alignment (stru_5C8940), and the skills
    /// sub-panel at (503,63) — background art 29 (235×325), group tabs art 302–305, gauge fill art 623, "+" art
    /// 624. The engine background paints the primary-stat names; header/derived labels are drawn as text
    /// (the engine draws them from charedit.mes at runtime too). Re-run after layout changes:
    /// Arcanum/UI/Create Character Sheet Prefab.
    /// </summary>
    public static class CharacterSheetBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/CharacterSheetWindow.prefab";

        [MenuItem("Arcanum/UI/Create Character Sheet Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            var root = new GameObject("CharacterSheetWindow", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var rt = (RectTransform)root.transform;
            BigWindowFrame.Apply(rt); // the engine's big window, screen {0,41,800,400}
            root.GetComponent<Canvas>().overrideSorting = true;

            // Background (charedit art 22) — paints the frame + the primary-stat names.
            RectTransform bg = Place("Background", rt, 0, 0, 800, 400);
            bg.gameObject.AddComponent<Image>();
            bg.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(22);

            // charedit_ui.c stru_5C89A8. Bind the three header hints to their actual text rows.
            var hints = new Image[32];
            void Hint(int line, int x, int y, int width, int height)
            {
                var hit = Place($"Hint{line}", rt, x, y, width, height).gameObject.AddComponent<Image>();
                hit.color = Color.clear;
                hints[line - 100] = hit;
            }
            Hint(100, 141, 21, 66, 66);
            Hint(101, 212, 15, 243, 75);
            Hint(102, 15, 138, 85, 85);
            Hint(103, 212, 53, 123, 18);
            Hint(104, 212, 34, 123, 18);
            Hint(105, 212, 72, 123, 18);
            Hint(106, 410, 134, 74, 37);
            Hint(107, 410, 204, 74, 37);
            Hint(108, 751, 88, 38, 274);
            Hint(117, 51, 282, 253, 18);
            Hint(126, 315, 282, 136, 18);
            for (int i = 0; i < 8; i++)
            {
                Hint(109 + i, 124 + 142 * (i / 4), 110 + 40 * (i % 4), 126, 31);
                Hint(118 + i, 49 + 129 * (i / 4), 308 + 18 * (i % 4), 125, 14);
            }
            for (int i = 0; i < 5; i++) Hint(127 + i, 322, 301 + 16 * i, 105, 14);

            var view = Place("LensView", rt, 12, 10, 89, 89).gameObject.AddComponent<RawImage>();
            view.uvRect = new Rect(0.125f, 0f, 0.75f, 1f);
            view.raycastTarget = false;
            var lens = view.gameObject.AddComponent<LocalMapView>();
            lens.Target = view;
            lens.ZoomOut = 178f / 600f;
            view.gameObject.SetActive(false);
            Button cover = ArtButton("LensClose", rt, 12, 10, 198);
            ((RectTransform)cover.transform).sizeDelta = new Vector2(89, 89);
            cover.gameObject.SetActive(false);
            Button previous = ArtButton("PreviousFollower", rt, 126, 44, 827);
            Button next = ArtButton("NextFollower", rt, 461, 44, 828);

            // Portrait (engine portrait_draw_native at 141,21, 66×66).
            var portrait = Place("Portrait", rt, 141, 21, 66, 66).gameObject.AddComponent<Image>();
            portrait.raycastTarget = false;
            portrait.enabled = false;

            // Header block (stru_5C8150): name + level/XP/points on the left column, race/gender right.
            // NOTE: the engine's text-label tables (stru_5C8150/5C7E70/5C81E0/5C8940) are in SCREEN
            // coordinates including the 41px intgame top bar — window position = table y − 41. (Proof:
            // the window-created hover regions for the derived rows sit at exactly label-y − 41.)
            TMP_Text name = Label("Name", rt, 212, 15, 243, 18, 14);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = TextOverflowModes.Ellipsis;
            TMP_Text age = Label("Age", rt, 337, 72, 120, 16, 12);
            TMP_Text level = Label("Level", rt, 212, 34, 120, 16, 12);
            TMP_Text unspent = Label("Points", rt, 212, 53, 120, 16, 12);
            TMP_Text xp = Label("Xp", rt, 212, 72, 120, 16, 12);
            TMP_Text race = Label("Race", rt, 337, 34, 120, 16, 12);
            TMP_Text gender = Label("Gender", rt, 337, 53, 120, 16, 12);

            // 8 primary-stat values (stru_5C7E70 −41: centered in the gold ovals at 211/350) and their "+" spend
            // buttons (stru_5C7F88, art 24: x 224/367, y 117..237). Wired by STAT_* index.
            var statValues = new TMP_Text[8];
            var statPlus = new Button[8];
            var statMinus = new Button[8];
            var poolPlus = new Button[2];
            var poolMinus = new Button[2];
            int[,] statLayout = // {statIndex, valueCX, valueY, plusX, plusY} — engine column/row order
            {
                { 0, 211, 115, 224, 117 }, // Strength     (left col row 1)
                { 2, 211, 155, 224, 157 }, // Constitution (left col row 2)
                { 1, 211, 195, 224, 197 }, // Dexterity    (left col row 3)
                { 3, 211, 235, 224, 237 }, // Beauty       (left col row 4)
                { 4, 350, 115, 367, 117 }, // Intelligence (right col row 1)
                { 6, 350, 155, 367, 157 }, // Willpower    (right col row 2)
                { 5, 350, 195, 367, 197 }, // Perception   (right col row 3)
                { 7, 350, 235, 367, 237 }, // Charisma     (right col row 4)
            };
            for (int i = 0; i < 8; i++)
            {
                int stat = statLayout[i, 0];
                statValues[stat] = Value($"Stat{stat}Val", rt, statLayout[i, 1], statLayout[i, 2]);
                statMinus[stat] = ArtButton($"Stat{stat}Minus", rt, statLayout[i, 3] - 54, statLayout[i, 4], 23);
                statPlus[stat] = ArtButton($"Stat{stat}Plus", rt, statLayout[i, 3], statLayout[i, 4], 24);
            }

            for (int i = 0; i < 2; i++)
            {
                string pool = i == 0 ? "Hp" : "Fatigue";
                poolPlus[i] = ArtButton(pool + "Plus", rt, 465, 144 + 70 * i, 24);
                poolMinus[i] = ArtButton(pool + "Minus", rt, 409, 144 + 70 * i, 23);
            }
            TMP_Text hp = Value("HpVal", rt, 447, 143);      // on the heart medallion (184 − 41)
            TMP_Text fatigue = Value("FatigueVal", rt, 447, 213); // on the cross medallion (254 − 41)

            // Derived-stat block (stru_5C81E0): two label columns at x 49/178, then the resistances at 322.
            var derivedTitle = Label("DerivedTitle", rt, 51, 282, 253, 18, 13);
            var resistanceTitle = Label("ResistanceTitle", rt, 315, 282, 136, 18, 13);
            derivedTitle.alignment = resistanceTitle.alignment = TextAlignmentOptions.Center;
            var derived = new TMP_Text[8];
            derived[0] = Label("CarryWeight", rt, 49, 308, 125, 15, 11);
            derived[1] = Label("DamageBonus", rt, 49, 326, 125, 15, 11);
            derived[2] = Label("ArmorClass", rt, 49, 344, 125, 15, 11);
            derived[3] = Label("Speed", rt, 49, 362, 125, 15, 11);
            derived[4] = Label("HealRate", rt, 178, 308, 125, 15, 11);
            derived[5] = Label("PoisonRecovery", rt, 178, 326, 125, 15, 11);
            derived[6] = Label("Reaction", rt, 178, 344, 125, 15, 11);
            derived[7] = Label("MaxFollowers", rt, 178, 362, 125, 15, 11);
            var resists = new TMP_Text[5];
            for (int i = 0; i < 5; i++)
                resists[i] = Label($"Resist{i}", rt, 322, 301 + i * 16, 110, 14, 11);


            var needle = Place("AlignmentNeedle", rt, 56, 181, 1, 1).gameObject.AddComponent<Image>();
            var slider = Place("AptitudeSlider", rt, 775, 221, 1, 1).gameObject.AddComponent<Image>();
            needle.raycastTarget = slider.raycastTarget = false;
            TMP_Text magic = Value("Magick", rt, 767, 66);
            TMP_Text technology = Value("Technology", rt, 767, 365);

            // Alignment number (stru_5C8940: centered at 57, y 239; the dial art is part of the background).
            TMP_Text alignment = Value("Alignment", rt, 57, 198); // the dial's readout slot (239 − 41)

            // ── Skills sub-panel at (503,63) — engine screen (503,104) minus the top bar: background
            //    art 29 (235×325), group tabs art 302–305 (engine
            //    charedit_skill_group_buttons, window-relative), 4 rows of name/gauge/value/plus.
            RectTransform skills = Place("SkillsPanel", rt, 503, 63, 235, 325);
            skills.gameObject.AddComponent<Image>();
            skills.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(29);

            var groupBtns = new Button[4];
            int[] groupX = { 21, 75, 129, 185 };
            for (int i = 0; i < 4; i++)
                groupBtns[i] = ArtButton($"Group{i}", skills, groupX[i], 17, 302 + i);

            // Rows: names at abs x520/y167+66i (→ rel 17, 63+66i); gauges at rel x59, y87+66i (art 623);
            // "+" buttons at rel x192, y84+66i (art 624); the rank number sits right of the gauge.
            var skillNames = new TMP_Text[4];
            var skillValues = new TMP_Text[4];
            var skillGauges = new Image[4];
            var skillPlus = new Button[4];
            var skillMinus = new Button[4];
            for (int i = 0; i < 4; i++)
            {
                skillNames[i] = Label($"Skill{i}Name", skills, 17, 63 + i * 66, 170, 16, 12);
                skillGauges[i] = Gauge($"Skill{i}Gauge", skills, 59, 88 + i * 66, 124, 16);
                skillValues[i] = Value($"Skill{i}Val", skills, 121, 87 + i * 66); // centered on the tube
                skillMinus[i] = ArtButton($"Skill{i}Minus", skills, 18, 84 + i * 66, 625);
                skillPlus[i] = ArtButton($"Skill{i}Plus", skills, 192, 84 + i * 66, 624);
            }

            // ── Page tabs (top circles at window coords 527/663, y11 — charedit_ui.c:1019): Skills art 34,
            //    Tech art 35, Spells art 36 and the scheme lens on art 568.
            Button pageSkills = ArtButton("PageSkills", rt, 527, 11, 34);
            Button pageTech = ArtButton("PageTech", rt, 595, 11, 35);
            Button pageSpells = ArtButton("PageSpells", rt, 663, 11, 36);

            // ── Spells sub-panel at (503,63): background art 31 (char_spells) — 16 college sockets in two
            //    staggered rows (screen coords − (503,104) → row1 y15, row2 y40), 5 spell rows down the page
            //    (icon slots x14, 47.5px pitch), "+" buy button art 647 on the next learnable spell.
            RectTransform spells = Place("SpellsPanel", rt, 503, 63, 235, 325);
            spells.gameObject.AddComponent<Image>();
            spells.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(31);

            // College small icons (spell.c:44 spell_college_small_icons), in MagickCollege order.
            int[] collegeArt = { 11, 44, 38, 92, 50, 86, 56, 98, 62, 68, 74, 104, 110, 80, 116, 122 };
            int[] collegeRow1X = { 13, 38, 63, 88, 113, 138, 162, 187 };
            int[] collegeRow2X = { 25, 50, 75, 100, 125, 150, 174, 199 };
            var collegeBtns = new Button[16];
            var collegeArts = new UiSpriteRef[16];
            for (int i = 0; i < 16; i++)
            {
                int x = i < 8 ? collegeRow1X[i] : collegeRow2X[i - 8];
                int y = i < 8 ? 15 : 40;
                collegeBtns[i] = ArtButton($"College{i}", spells, x, y, collegeArt[i]);
                collegeArts[i] = collegeBtns[i].GetComponent<UiSpriteRef>();
            }

            var spellNames = new TMP_Text[5];
            var spellMinLevels = new TMP_Text[5];
            var spellLearn = new Button[5];
            var spellUndo = new Button[5];
            var spellIcons = new Image[5];
            int[] rowY = { 76, 124, 171, 219, 266 }; // titles (screen 180..370 − 104)
            for (int i = 0; i < 5; i++)
            {
                spellNames[i] = Label($"Spell{i}Name", spells, 59, rowY[i], 160, 16, 12);
                spellMinLevels[i] = Label($"Spell{i}Min", spells, 59, rowY[i] + 21, 170, 14, 10);
                // A known spell's icon in the slot — no UiSpriteRef: the window binds the sprite
                // dynamically per selected college (icon art = college small icon + 1 + level index).
                spellIcons[i] = Place($"Spell{i}Icon", spells, 18, rowY[i] + 6, 24, 24).gameObject.AddComponent<Image>();
                spellIcons[i].raycastTarget = false;
                spellIcons[i].enabled = false;
                spellLearn[i] = ArtButton($"Spell{i}Learn", spells, 18, rowY[i] + 6, 647);
                spellUndo[i] = ArtButton($"Spell{i}Undo", spells, 18, rowY[i] + 6, 648);
            }
            spells.gameObject.SetActive(false); // the skills page is the default

            // ── Tech sub-panel at (503,63): background art 30 (Disciplines_Window) — 8 discipline sockets
            //    zigzagged across the top (charedit_tech_buttons, window-relative), the header bar, and 7
            //    degree rows (Novice..Doctorate) at 33px pitch with the schematic blurbs from tech.mes.
            RectTransform tech = Place("TechPanel", rt, 503, 63, 235, 325);
            tech.gameObject.AddComponent<Image>();
            tech.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(30);

            int[,] discXY = { { 8, 7 }, { 34, 29 }, { 61, 7 }, { 88, 28 }, { 116, 7 }, { 142, 29 }, { 171, 7 }, { 198, 29 } };
            var discBtns = new Button[8];
            var discArts = new UiSpriteRef[8];
            for (int i = 0; i < 8; i++)
            {
                discBtns[i] = ArtButton($"Discipline{i}", tech, discXY[i, 0], discXY[i, 1], 306 + i);
                discArts[i] = discBtns[i].GetComponent<UiSpriteRef>();
            }

            var glyph = Place("DisciplineGlyph", tech, 17, 70, 17, 17).gameObject.AddComponent<Image>();
            glyph.raycastTarget = false;
            TMP_Text expertise = Label("Expertise", tech, 202, 70, 25, 16, 10);
            expertise.color = new Color(0.55f, 0.8f, 1f);
            expertise.alignment = TextAlignmentOptions.Center;
            TMP_Text techHeader = Label("TechHeader", tech, 35, 68, 165, 20, 11);
            techHeader.textWrappingMode = TextWrappingModes.NoWrap;
            techHeader.enableAutoSizing = true;
            techHeader.fontSizeMin = 8;
            techHeader.fontSizeMax = 11;
            techHeader.alignment = TMPro.TextAlignmentOptions.Center;

            var degreeTexts = new TMP_Text[7];
            var degreeIcons = new Image[7];
            var degreeLearn = new Button[7];
            var degreeUndo = new Button[7];
            for (int i = 0; i < 7; i++)
            {
                int y = 96 + 33 * i;
                degreeIcons[i] = Place($"Degree{i}Icon", tech, 8, y, 22, 22).gameObject.AddComponent<Image>();
                degreeIcons[i].raycastTarget = false;
                degreeIcons[i].enabled = false;
                degreeLearn[i] = ArtButton($"Degree{i}Learn", tech, 8, y, 647);
                degreeUndo[i] = ArtButton($"Degree{i}Undo", tech, 8, y, 648);
                degreeTexts[i] = Label($"Degree{i}Text", tech, 36, y - 2, 194, 32, 9);
                degreeTexts[i].overflowMode = TMPro.TextOverflowModes.Ellipsis;
                degreeTexts[i].textWrappingMode = TMPro.TextWrappingModes.NoWrap;
                degreeTexts[i].enableAutoSizing = true;
                degreeTexts[i].fontSizeMin = 7;
                degreeTexts[i].fontSizeMax = 11;
            }
            tech.gameObject.SetActive(false);

            Button pageScheme = ArtButton("PageScheme", rt, 754, 21, 568);
            RectTransform schemes = Place("SchemePanel", rt, 503, 63, 235, 325);
            schemes.gameObject.AddComponent<Image>();
            schemes.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(567);
            TMP_Text schemeHeader = Label("SchemeHeader", schemes, 9, 21, 216, 18, 12);
            schemeHeader.alignment = TextAlignmentOptions.Center;
            schemeHeader.color = new Color(0.55f, 0.8f, 1f);
            var schemeRows = new Button[15];
            var schemeLabels = new TMP_Text[15];
            for (int i = 0; i < schemeRows.Length; i++)
            {
                var cell = Place($"Scheme{i}", schemes, 23, 66 + i * 16, 160, 16);
                Image hit = cell.gameObject.AddComponent<Image>();
                hit.color = Color.clear;
                schemeRows[i] = cell.gameObject.AddComponent<Button>();
                schemeRows[i].targetGraphic = hit;
                schemeLabels[i] = Label("Name", cell, 0, 0, 160, 16, 12);
                schemeLabels[i].textWrappingMode = TextWrappingModes.NoWrap;
                schemeLabels[i].overflowMode = TextOverflowModes.Ellipsis;
            }
            Button schemeUp = ArtButton("SchemeUp", schemes, 209, 60, 317);
            Button schemeDown = ArtButton("SchemeDown", schemes, 209, 298, 318);
            var track = Place("SchemeScroll", schemes, 209, 77, 17, 221);
            track.gameObject.AddComponent<Image>().color = Color.clear;
            var thumb = Place("Thumb", track, 0, 0, 0, 0);
            thumb.pivot = new Vector2(0.5f, 0.5f);
            var thumbImage = thumb.gameObject.AddComponent<Image>();
            thumbImage.type = Image.Type.Tiled;
            thumb.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(787);
            var scroll = track.gameObject.AddComponent<Scrollbar>();
            scroll.direction = Scrollbar.Direction.TopToBottom;
            scroll.handleRect = thumb;
            scroll.targetGraphic = thumbImage;
            schemes.gameObject.SetActive(false);

            var win = root.AddComponent<CharacterSheetWindow>();
            var so = new SerializedObject(win);
            so.FindProperty("PageScheme").objectReferenceValue = pageScheme;
            so.FindProperty("SchemePanel").objectReferenceValue = schemes.gameObject;
            so.FindProperty("SchemeHeader").objectReferenceValue = schemeHeader;
            so.FindProperty("SchemeUp").objectReferenceValue = schemeUp;
            so.FindProperty("SchemeDown").objectReferenceValue = schemeDown;
            so.FindProperty("SchemeScroll").objectReferenceValue = scroll;
            FillArray(so, "SchemeRows", schemeRows);
            FillArray(so, "SchemeLabels", schemeLabels);
            so.FindProperty("_nameText").objectReferenceValue = name;
            so.FindProperty("_levelValue").objectReferenceValue = level;
            so.FindProperty("_xpValue").objectReferenceValue = xp;
            so.FindProperty("_unspentValue").objectReferenceValue = unspent;
            so.FindProperty("_raceText").objectReferenceValue = race;
            so.FindProperty("_genderText").objectReferenceValue = gender;
            so.FindProperty("_hpValue").objectReferenceValue = hp;
            so.FindProperty("_fatigueValue").objectReferenceValue = fatigue;
            so.FindProperty("LensView").objectReferenceValue = view.gameObject;
            so.FindProperty("LensClose").objectReferenceValue = cover;
            so.FindProperty("PreviousFollower").objectReferenceValue = previous;
            so.FindProperty("NextFollower").objectReferenceValue = next;
            FillArray(so, "Hints", hints);
            so.FindProperty("DerivedTitle").objectReferenceValue = derivedTitle;
            so.FindProperty("ResistanceTitle").objectReferenceValue = resistanceTitle;
            so.FindProperty("DisciplineGlyph").objectReferenceValue = glyph;
            so.FindProperty("Expertise").objectReferenceValue = expertise;
            so.FindProperty("Age").objectReferenceValue = age;
            so.FindProperty("AlignmentNeedle").objectReferenceValue = needle;
            so.FindProperty("AptitudeSlider").objectReferenceValue = slider;
            so.FindProperty("MagicValue").objectReferenceValue = magic;
            so.FindProperty("TechnologyValue").objectReferenceValue = technology;
            so.FindProperty("_alignmentValue").objectReferenceValue = alignment;
            so.FindProperty("_portrait").objectReferenceValue = portrait;
            FillArray(so, "_statValues", statValues);
            FillArray(so, "_statPlus", statPlus);
            FillArray(so, "StatMinus", statMinus);
            FillArray(so, "PoolPlus", poolPlus);
            FillArray(so, "PoolMinus", poolMinus);
            FillArray(so, "SkillMinus", skillMinus);
            FillArray(so, "DegreeUndo", degreeUndo);
            FillArray(so, "_derivedValues", derived);
            FillArray(so, "_resistValues", resists);
            so.FindProperty("_skillsPanel").objectReferenceValue = skills.gameObject;
            so.FindProperty("_spellsPanel").objectReferenceValue = spells.gameObject;
            so.FindProperty("_pageSkillsBtn").objectReferenceValue = pageSkills;
            so.FindProperty("_pageSpellsBtn").objectReferenceValue = pageSpells;
            so.FindProperty("_techPanel").objectReferenceValue = tech.gameObject;
            so.FindProperty("_pageTechBtn").objectReferenceValue = pageTech;
            so.FindProperty("_techHeader").objectReferenceValue = techHeader;
            FillArray(so, "_disciplineBtns", discBtns);
            FillArray(so, "_disciplineArts", discArts);
            FillArray(so, "_degreeTexts", degreeTexts);
            FillArray(so, "_degreeIcons", degreeIcons);
            FillArray(so, "_degreeLearn", degreeLearn);
            FillArray(so, "_collegeBtns", collegeBtns);
            FillArray(so, "_collegeArts", collegeArts);
            FillArray(so, "_spellNames", spellNames);
            FillArray(so, "_spellMinLevels", spellMinLevels);
            FillArray(so, "_spellLearn", spellLearn);
            FillArray(so, "SpellUndo", spellUndo);
            FillArray(so, "_spellIcons", spellIcons);
            FillArray(so, "_skillGroupBtns", groupBtns);
            FillArray(so, "_skillNames", skillNames);
            FillArray(so, "_skillValues", skillValues);
            FillArray(so, "_skillGauges", skillGauges);
            FillArray(so, "_skillPlus", skillPlus);
            so.ApplyModifiedProperties();

            Directory.CreateDirectory(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created {Path} — opened by the HUD Character button.");
        }

        private static void FillArray(SerializedObject so, string field, Object[] values)
        {
            SerializedProperty prop = so.FindProperty(field);
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static RectTransform Place(string name, Transform parent, int x, int y, int w, int h)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        private static TMP_Text Label(string name, Transform parent, int x, int y, int w, int h, int fontSize)
        {
            var t = Place(name, parent, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            t.fontSize = fontSize;
            t.color = Color.white;
            t.alignment = TextAlignmentOptions.MidlineLeft;
            t.raycastTarget = false;
            return t;
        }

        // A value number centered on (cx, y) — the engine centers these between button columns.
        private const int ValueW = 48, ValueH = 22;
        private static TMP_Text Value(string name, Transform parent, int cx, int y)
        {
            var t = Place(name, parent, cx - ValueW / 2, y, ValueW, ValueH).gameObject.AddComponent<TextMeshProUGUI>();
            t.fontSize = 14;
            t.color = Color.white;
            t.alignment = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            return t;
        }

        private static Button ArtButton(string name, Transform parent, int x, int y, int artNum)
        {
            RectTransform rt = Place(name, parent, x, y, 22, 22);
            var img = rt.gameObject.AddComponent<Image>();
            img.preserveAspect = true;
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            rt.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(artNum);
            return btn;
        }

        // A horizontal fill bar (engine art 623 fill over the art-29 gauge slot), driven by fillAmount.
        // The type is set AFTER UiSpriteRef — its editor preview applies the sprite immediately and must
        // not get a chance to reset a not-yet-Filled image back to Simple before the prefab is saved.
        private static Image Gauge(string name, Transform parent, int x, int y, int w, int h)
        {
            var img = Place(name, parent, x, y, w, h).gameObject.AddComponent<Image>();
            img.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(623);
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Horizontal;
            img.fillAmount = 0f; // empty until the window sets the real rank
            img.raycastTarget = false;
            return img;
        }
    }
}
