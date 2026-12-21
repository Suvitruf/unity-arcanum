using System.IO;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Builds the inventory window on the engine's picture (inven_ui.c <c>redraw_inven</c>, retail
    /// 0x576520): one 800×400 window whose LEFT 358 px are the mode's art — 223 the paper doll (plain
    /// inventory, NPC identify / repair), 234 loot (loot, steal, See Contents), 235 barter, 825 a
    /// follower's — and whose RIGHT 442 px are art 221: the player's pack of 10×12 cells at (368,8) and
    /// the column of counters and boxes beside it. The left half holds either the doll with its nine
    /// worn slots or the other side's pack, 8 rows of it on screen (7 in barter) with a scroll bar.
    /// Coordinates are the engine's, window-local; `documentation_unity/inventory.md` (slice W) has the
    /// reference table. Registered through the skin catalog.
    /// </summary>
    public static class InventoryWindowBuilder
    {
        private const string Dir = UiSkinCatalogBuilder.ClassicDir;
        private const string Path = Dir + "/InventoryWindow.prefab";

        [MenuItem("Arcanum/UI/Create Inventory Window Prefab")]
        public static void Create()
        {
            using var scratch = new BuilderScene(); // not in the open scene: it would be left marked as modified
            var root = new GameObject("InventoryWindow", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var rt = (RectTransform)root.transform;
            // The engine's big window, screen {0,41,800,400}.
            BigWindowFrame.Apply(rt);
            root.GetComponent<Canvas>().overrideSorting = true;

            // ── LEFT half: the mode's picture, 358×400 at (0,0). The window swaps the art with the mode.
            RectTransform leftBg = Place("LeftBackground", rt, 0, 0, 358, 400);
            var leftImage = leftBg.gameObject.AddComponent<Image>();
            leftBg.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(223);

            // ── RIGHT half: art 221 at (358,0), 442×400 — the player's pack and the right column.
            RectTransform pcGridPanel = Place("PcPanel", rt, 358, 0, 442, 400);
            pcGridPanel.gameObject.AddComponent<Image>();
            pcGridPanel.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(221);

            // ── The doll (LEFT): the nine worn slots at the engine's rects
            //    (inven_ui_inventory_paperdoll_inv_slot_rects, inven_ui.c:100).
            RectTransform doll = Place("DollPanel", rt, 0, 0, 358, 400);

            // Paperdoll equip slots (order = HELMET..BOOTS = location 1000..1008). Each carries its empty-slot
            // silhouette (engine item_ui_item_silhouette_nums, cvr_*.art); the runtime hides it once filled.
            var slots = new Image[9];
            slots[0] = Slot("SlotHelmet", doll, 151, 107, 64, 64, 241);   // cvr_helmet
            slots[1] = Slot("SlotRing1", doll, 247, 107, 32, 32, 246);    // cvr_ring1
            slots[2] = Slot("SlotRing2", doll, 279, 107, 32, 32, 247);    // cvr_ring2
            slots[3] = Slot("SlotMedallion", doll, 247, 139, 64, 32, 245); // cvr_medalion
            slots[4] = Slot("SlotWeapon", doll, 23, 170, 96, 128, 249);   // cvr_weapon
            slots[5] = Slot("SlotShield", doll, 247, 171, 96, 128, 248);  // cvr_shield
            slots[6] = Slot("SlotArmor", doll, 119, 171, 128, 160, 244);  // cvr_armor
            slots[7] = Slot("SlotGauntlet", doll, 55, 107, 64, 64, 243);  // cvr_gauntlet
            slots[8] = Slot("SlotBoots", doll, 150, 331, 64, 64, 242);    // cvr_boot

            // NPC identify / repair (inven_ui modes 5/6): the NPC's quote for the hovered item, in the
            // message box of the plain-inventory layout (inven_ui_npc_action_rect {180, 29, 155, 65}).
            // ... and the NPC's picture beside it, 32×32 at (141,36) (inven_ui.c:3054).
            RectTransform servicePortraitRt = Place("NpcServicePortrait", doll, 141, 36, 32, 32);
            var servicePortrait = servicePortraitRt.gameObject.AddComponent<Image>();
            servicePortrait.raycastTarget = false;
            servicePortraitRt.gameObject.SetActive(false);
            TextMeshProUGUI serviceText = Text("NpcServiceText", doll, 180, 29, 155, 65, 11);
            serviceText.textWrappingMode = TextWrappingModes.Normal;
            serviceText.overflowMode = TextOverflowModes.Truncate;

            // ── The other side's pack (LEFT; loot, barter, steal, See Contents, a follower): 10 columns,
            //    8 rows on screen from (8,136) — 7 from (8,168) in barter, set by the window — cut at the
            //    view's edges, and a scroll bar at {330,136,17,256} (inven_ui.c:4486).
            RectTransform chest = Place("ChestPanel", rt, 0, 0, 358, 400);
            InventoryGridView otherGrid = Grid("OtherGrid", chest, 8, 136, 320, 256, 10, 8);
            otherGrid.gameObject.AddComponent<RectMask2D>();
            Scrollbar otherScroll = VerticalScrollbar("OtherScroll", chest, 330, 136, 17, 256);
            Button takeAll = ArtButton("BtnTakeAll", chest, 301, 47, 51, 50, 808);

            // The other side's doll, behind the pack / doll pair of buttons (inven_ui.c:3596-3660): art
            // 349 at (0,134) in the loot picture — the window puts 337 at (0,157) for barter — and nine
            // slots two thirds the size of the player's (inven_ui_loot_npc_paperdoll_inv_slot_rects).
            RectTransform targetDollRt = Place("TargetDoll", chest, 0, 134, 358, 266);
            var targetDoll = targetDollRt.gameObject.AddComponent<Image>();
            targetDollRt.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(349);
            var targetSlots = new Image[9];
            targetSlots[0] = Slot("SlotHelmet", targetDollRt, 157, 182 - 134, 42, 42, 241);
            targetSlots[1] = Slot("SlotRing1", targetDollRt, 220, 182 - 134, 21, 21, 246);
            targetSlots[2] = Slot("SlotRing2", targetDollRt, 241, 182 - 134, 21, 21, 247);
            targetSlots[3] = Slot("SlotMedallion", targetDollRt, 220, 203 - 134, 42, 21, 245);
            targetSlots[4] = Slot("SlotWeapon", targetDollRt, 73, 223 - 134, 63, 85, 249);
            targetSlots[5] = Slot("SlotShield", targetDollRt, 220, 224 - 134, 63, 85, 248);
            targetSlots[6] = Slot("SlotArmor", targetDollRt, 136, 224 - 134, 84, 106, 244);
            targetSlots[7] = Slot("SlotGauntlet", targetDollRt, 94, 182 - 134, 42, 42, 243);
            targetSlots[8] = Slot("SlotBoots", targetDollRt, 156, 330 - 134, 42, 42, 242);
            targetDollRt.gameObject.SetActive(false);

            // Whom the window is open on, at (183,33): a portrait at its own size, or the icon of the kind
            // of creature or container (inven_ui.c:2943-3050). The window sizes it to the picture.
            RectTransform portraitRt = Place("TargetPortrait", chest, 183, 33, 64, 64);
            var targetPortrait = portraitRt.gameObject.AddComponent<Image>();
            targetPortrait.raycastTarget = false;
            portraitRt.gameObject.SetActive(false);

            // Barter: the name, centred on x 215 at y 102, and the status rect {89,128,253,30} where the
            // merchant's line is shown (inven_ui.c:2951-3015).
            TextMeshProUGUI barterInfo = Text("BarterInfo", chest, 89, 100, 253, 22, 13);
            barterInfo.alignment = TextAlignmentOptions.Top;
            TextMeshProUGUI barterStatus = Text("BarterStatus", chest, 89, 128, 253, 30, 10);
            barterStatus.textWrappingMode = TextWrappingModes.Normal;
            barterStatus.overflowMode = TextOverflowModes.Overflow;

            // ── The player's pack: 10×12 cells at window (368,8) (sub_575CB0, retail 0x575CB0).
            InventoryGridView pcGrid = Grid("PcGrid", pcGridPanel, 368 - 358, 8, 320, 384, 10, 12);
            // The right column (window x 703-800): the arrange button, art 340 at (763,197); the use
            // box, art 342 (80×43) at (703,290). An item dropped on the box is used; InventoryWindow
            // swaps its art while one is dragged over it.
            Button arrange = ArtButton("BtnArrange", pcGridPanel, 763 - 358, 197, 28, 27, 340);
            RectTransform gambleRt = Place("GambleBox", pcGridPanel, 703 - 358, 236, 80, 43);
            var gamble = gambleRt.gameObject.AddComponent<Image>();
            gambleRt.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(345);
            gambleRt.gameObject.SetActive(false);
            RectTransform useBoxRt = Place("UseBox", pcGridPanel, 703 - 358, 290, 80, 43);
            var useBox = useBoxRt.gameObject.AddComponent<Image>();
            useBoxRt.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(342);
            // The drop box, art 224 (80×43) at (703,344): the player's item dropped on it is put down
            // where the player stands (inven_ui.c:1858).
            RectTransform dropBoxRt = Place("DropBox", pcGridPanel, 703 - 358, 344, 80, 43);
            var dropBox = dropBoxRt.gameObject.AddComponent<Image>();
            dropBoxRt.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(224);
            // The player's doll over the pack, in every mode that has another side (inven_ui.c:3104-3190):
            // art 341 (341×400) at window (358,0), the plain inventory's slot rects moved 345 to the
            // right (inven_ui_barter_pc_paperdoll_inv_slot_rects, inven_ui.c:113), the load's three
            // lines at (428,32). The window shows it with the pair of buttons at (713,37) / (751,37).
            RectTransform pcDollRt = Place("PcDoll", pcGridPanel, 0, 0, 341, 400);
            var pcDoll = pcDollRt.gameObject.AddComponent<Image>();
            pcDollRt.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(341);
            const int dollShift = 345 - 358;
            var pcDollSlots = new Image[9];
            pcDollSlots[0] = Slot("SlotHelmet", pcDollRt, 151 + dollShift, 107, 64, 64, 241);
            pcDollSlots[1] = Slot("SlotRing1", pcDollRt, 247 + dollShift, 107, 32, 32, 246);
            pcDollSlots[2] = Slot("SlotRing2", pcDollRt, 279 + dollShift, 107, 32, 32, 247);
            pcDollSlots[3] = Slot("SlotMedallion", pcDollRt, 247 + dollShift, 139, 64, 32, 245);
            pcDollSlots[4] = Slot("SlotWeapon", pcDollRt, 23 + dollShift, 170, 96, 128, 249);
            pcDollSlots[5] = Slot("SlotShield", pcDollRt, 247 + dollShift, 171, 96, 128, 248);
            pcDollSlots[6] = Slot("SlotArmor", pcDollRt, 119 + dollShift, 171, 128, 160, 244);
            pcDollSlots[7] = Slot("SlotGauntlet", pcDollRt, 55 + dollShift, 107, 64, 64, 243);
            pcDollSlots[8] = Slot("SlotBoots", pcDollRt, 150 + dollShift, 331, 64, 64, 242);
            TextMeshProUGUI pcDollSummary = Text("Summary", pcDollRt, 428 - 358, 32, 185, 46, 11);
            pcDollSummary.lineSpacing = 12f;
            pcDollSummary.textWrappingMode = TextWrappingModes.NoWrap;
            pcDollRt.gameObject.SetActive(false);

            // The five counters, 58×20 at x 729 and y 70 / 93 / 116 / 139 / 162, centred (inven_ui.c:3218):
            // the player's gold, then arrows, bullets, power cells and fuel.
            TextMeshProUGUI pcGold = Counter("PcGold", pcGridPanel, 70);
            var ammo = new TextMeshProUGUI[4];
            for (int type = 0; type < ammo.Length; type++) ammo[type] = Counter("Ammo" + type, pcGridPanel, 93 + 23 * type);

            // The plain inventory's three lines in the plaque — total weight, encumbrance, speed — at
            // {145,29/44/59,185,15} (inven_ui.c:3140-3180).
            TextMeshProUGUI footer = Text("Summary", doll, 145, 29, 185, 46, 11);
            footer.lineSpacing = 12f;
            footer.textWrappingMode = TextWrappingModes.NoWrap;

            // The smaller target doll already includes the two symbols in its background.
            var totals = new[]
            {
                Rating(doll, true, 29, 318, 80, 358),
                Rating(doll, false, 254, 319, 261, 358),
                Rating(pcDollRt, true, 374 - 358, 318, 422 - 358, 358),
                Rating(pcDollRt, false, 599 - 358, 319, 606 - 358, 358),
                Rating(targetDollRt, true, 0, 0, 105, 354 - 134, true),
                Rating(targetDollRt, false, 0, 0, 227, 354 - 134, true)
            };

            Button previous = ArtButton("PreviousFollower", chest, 155, 55, 24, 24, 757);
            Button next = ArtButton("NextFollower", chest, 253, 55, 24, 24, 758);
            var view = Place("LensView", rt, 11, 9, 89, 89).gameObject.AddComponent<RawImage>();
            view.uvRect = new Rect(0.125f, 0f, 0.75f, 1f);
            view.raycastTarget = false;
            var lens = view.gameObject.AddComponent<LocalMapView>();
            lens.Target = view;
            lens.ZoomOut = 178f / 600f;
            Button cover = ArtButton("LensClose", rt, 11, 9, 89, 89, 233);

            // Draggable item template (Image + DraggableItem), inactive; cloned per item.
            var tmplGo = new GameObject("ItemTemplate", typeof(RectTransform), typeof(Image), typeof(DraggableItem));
            ((RectTransform)tmplGo.transform).SetParent(rt, false);
            ((RectTransform)tmplGo.transform).sizeDelta = new Vector2(32, 32);
            var tmplImg = tmplGo.GetComponent<Image>();
            tmplImg.preserveAspect = true; // a multi-cell item keeps its icon aspect within its footprint
            tmplGo.SetActive(false);

            var win = root.AddComponent<InventoryWindow>();
            var so = new SerializedObject(win);
            so.FindProperty("GambleBox").objectReferenceValue = gamble;
            SerializedProperty ratings = so.FindProperty("Ratings");
            ratings.arraySize = totals.Length;
            for (int i = 0; i < totals.Length; i++) ratings.GetArrayElementAtIndex(i).objectReferenceValue = totals[i];
            so.FindProperty("PreviousFollower").objectReferenceValue = previous;
            so.FindProperty("NextFollower").objectReferenceValue = next;
            so.FindProperty("LensView").objectReferenceValue = lens;
            so.FindProperty("LensClose").objectReferenceValue = cover;
            so.FindProperty("_leftBackground").objectReferenceValue = leftImage;
            so.FindProperty("_otherScroll").objectReferenceValue = otherScroll;
            so.FindProperty("_dollPanel").objectReferenceValue = doll.gameObject;
            so.FindProperty("_pcGrid").objectReferenceValue = pcGrid;
            so.FindProperty("_otherPanel").objectReferenceValue = chest.gameObject;
            so.FindProperty("_otherGrid").objectReferenceValue = otherGrid;
            so.FindProperty("_itemTemplate").objectReferenceValue = tmplGo.GetComponent<DraggableItem>();
            so.FindProperty("_dragLayer").objectReferenceValue = rt; // window root renders dragged items on top
            so.FindProperty("_takeAllBtn").objectReferenceValue = takeAll;
            so.FindProperty("_arrangeBtn").objectReferenceValue = arrange;
            so.FindProperty("UseBox").objectReferenceValue = useBox;
            so.FindProperty("DropBox").objectReferenceValue = dropBox;
            so.FindProperty("_summaryText").objectReferenceValue = footer;
            so.FindProperty("_barterInfoText").objectReferenceValue = barterInfo;
            so.FindProperty("_barterStatusText").objectReferenceValue = barterStatus;
            so.FindProperty("_pcGoldText").objectReferenceValue = pcGold;
            so.FindProperty("_serviceText").objectReferenceValue = serviceText;
            SerializedProperty ammoProp = so.FindProperty("_ammoTexts");
            ammoProp.arraySize = ammo.Length;
            for (int i = 0; i < ammo.Length; i++) ammoProp.GetArrayElementAtIndex(i).objectReferenceValue = ammo[i];
            so.FindProperty("_targetPortrait").objectReferenceValue = targetPortrait;
            so.FindProperty("_servicePortrait").objectReferenceValue = servicePortrait;
            so.FindProperty("_pcDoll").objectReferenceValue = pcDoll;
            so.FindProperty("_pcDollSummary").objectReferenceValue = pcDollSummary;
            SerializedProperty pcDollProp = so.FindProperty("_pcDollSlots");
            pcDollProp.arraySize = pcDollSlots.Length;
            for (int i = 0; i < pcDollSlots.Length; i++) pcDollProp.GetArrayElementAtIndex(i).objectReferenceValue = pcDollSlots[i];
            so.FindProperty("_targetDoll").objectReferenceValue = targetDoll;
            SerializedProperty targetProp = so.FindProperty("_targetSlots");
            targetProp.arraySize = targetSlots.Length;
            for (int i = 0; i < targetSlots.Length; i++) targetProp.GetArrayElementAtIndex(i).objectReferenceValue = targetSlots[i];
            SerializedProperty slotsProp = so.FindProperty("_equipSlots");
            slotsProp.arraySize = slots.Length;
            for (int i = 0; i < slots.Length; i++) slotsProp.GetArrayElementAtIndex(i).objectReferenceValue = slots[i];
            so.ApplyModifiedProperties();
            chest.gameObject.SetActive(false); // shown only in loot/barter

            Directory.CreateDirectory(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            AssetDatabase.Refresh();
            Selection.activeObject = prefab;
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"Created {Path} — the engine's picture: the mode's art on the left, the pack on the right.");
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

        private static InventoryGridView Grid(string name, Transform parent, int x, int y, int w, int h, int cols, int rows)
        {
            var g = Place(name, parent, x, y, w, h).gameObject.AddComponent<InventoryGridView>();
            g.Setup(cols, rows);
            return g;
        }

        // A plain scroll bar; the engine's own art for it (317 / 318 the buttons, 238 / 787 / 240 the
        // slide) is not used yet.
        private static Scrollbar VerticalScrollbar(string name, Transform parent, int x, int y, int w, int h)
        {
            RectTransform bar = Place(name, parent, x, y, w, h);
            bar.gameObject.AddComponent<Image>().color = new Color(0.1f, 0.08f, 0.05f, 0.9f);
            var slide = new GameObject("SlidingArea", typeof(RectTransform)).GetComponent<RectTransform>();
            slide.SetParent(bar, false);
            slide.anchorMin = Vector2.zero;
            slide.anchorMax = Vector2.one;
            slide.offsetMin = slide.offsetMax = Vector2.zero;
            var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            handle.SetParent(slide, false);
            handle.anchorMin = Vector2.zero;
            handle.anchorMax = Vector2.one;
            handle.offsetMin = handle.offsetMax = Vector2.zero;
            handle.GetComponent<Image>().color = new Color(0.76f, 0.62f, 0.33f);
            var scrollbar = bar.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle;
            scrollbar.targetGraphic = handle.GetComponent<Image>();
            scrollbar.direction = Scrollbar.Direction.TopToBottom;
            return scrollbar;
        }

        private static Button ArtButton(string name, Transform parent, int x, int y, int w, int h, int artNum)
        {
            RectTransform rt = Place(name, parent, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            img.preserveAspect = true;
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            rt.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(artNum);
            return btn;
        }

        private static TextMeshProUGUI Text(string name, Transform parent, int x, int y, int w, int h, int fontSize)
        {
            var text = Place(name, parent, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            text.fontSize = fontSize;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.TopLeft;
            text.raycastTarget = false;
            return text;
        }

        private static TMP_Text Rating(Transform parent, bool attack, int x, int y, int valueX, int valueY, bool target = false)
        {
            string label = attack ? "TotalAttack" : "TotalDefence";
            if (!target)
            {
                RectTransform icon = Place(label + "Icon", parent, x, y, attack ? 54 : 83, 71);
                var sprite = icon.gameObject.AddComponent<Image>();
                icon.gameObject.AddComponent<Button>().targetGraphic = sprite;
                icon.gameObject.AddComponent<UiHover>();
                icon.gameObject.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(attack ? 676 : 677);
            }
            TMP_Text number = Text(label, parent, valueX, valueY, target ? 22 : 23, target ? 16 : 35, target ? 12 : 16);
            number.alignment = attack ? TextAlignmentOptions.TopRight : TextAlignmentOptions.TopLeft;
            number.enableAutoSizing = true;
            number.fontSizeMax = number.fontSize;
            number.fontSizeMin = 9;
            number.textWrappingMode = TextWrappingModes.NoWrap;
            number.raycastTarget = true;
            number.gameObject.AddComponent<UiHover>();
            var button = number.gameObject.AddComponent<Button>();
            button.targetGraphic = number;
            return number;
        }

        private static TextMeshProUGUI Counter(string name, Transform panel, int y)
        {
            TextMeshProUGUI text = Text(name, panel, 729 - 358, y, 58, 20, 13);
            text.alignment = TextAlignmentOptions.Center;
            return text;
        }

        private static Image Slot(string name, Transform parent, int x, int y, int w, int h, int silhouetteNum)
        {
            GameObject go = Place(name, parent, x, y, w, h).gameObject;
            var img = go.AddComponent<Image>();
            img.preserveAspect = true;
            img.raycastTarget = false;
            // The empty-slot silhouette (cvr_*.art); bound at runtime like the panel backgrounds. Left enabled —
            // InventoryWindow hides it when a worn item fills the slot.
            go.AddComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(silhouetteNum);
            return img;
        }
    }
}
