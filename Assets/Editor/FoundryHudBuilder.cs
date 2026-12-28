using System.Collections.Generic;
using System.Linq;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>Builds a standalone Modern prefab from the shared HUD controls and Foundry slices.</summary>
    internal sealed class FoundryHudBuilder
    {
        private const string Path = UiSkinCatalogBuilder.ModernDir + "/MainInterfaceHud.prefab";
        private static readonly Vector2 BottomCenter = new Vector2(0.5f, 0f);
        private readonly Dictionary<string, Sprite> _art = AssetDatabase.LoadAllAssetsAtPath(FoundryAtlasImporter.ImagePath)
            .OfType<Sprite>().ToDictionary(sprite => sprite.name);
        private readonly List<Button> _commands = new List<Button>();
        private readonly List<Image> _news = new List<Image>();
        private FoundryHud _view;
        private RectTransform _column;

        [MenuItem("Arcanum/UI/Modern/Foundry/Build Main HUD")]
        public static void Create()
        {
            using var scratch = new BuilderScene();
            GameObject root = InterfaceHudBuilder.Build();
            new FoundryHudBuilder().Build(root);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, Path);
            Object.DestroyImmediate(root);
            UiSkinCatalogBuilder.Refresh();
            Selection.activeObject = prefab;
            Debug.Log($"Created {Path}.");
        }

        private void Build(GameObject root)
        {
            _view = root.AddComponent<FoundryHud>();
            _column = Child(root.transform, "HudColumn");
            _view.Column = _column;
            Position(_column, 960, 154, 800, 600);
            _column.pivot = BottomCenter;
            _column.localScale = Vector3.one * 1.7f;

            foreach (string part in new[] { "TopBar", "BottomBar", "FateCounterBack", "HealthBar", "FatigueBar" })
                Object.DestroyImmediate(Child(_column, part).gameObject);

            RectTransform dock = Rect("Dock", root.transform, 0, 0, 1920, 1080);
            dock.SetAsFirstSibling();
            _view.Dock = dock;
            _view.Menu = Panel("Menu", root.transform, "window-walnut", -86, 12, 336, 292);
            _view.Menu.anchorMin = _view.Menu.anchorMax = _view.Menu.pivot = Vector2.right;
            _view.Groups = new RectTransform[4];
            for (int i = 0; i < _view.Groups.Length; i++)
            {
                bool inMenu = i == 3;
                _view.Groups[i] = Panel("Group" + (i + 1), inMenu ? _view.Menu : dock, "hud-tray",
                    inMenu ? 15 : 447 + 312 * i + (i > 0 ? 96 : 0), inMenu ? 204 : 12, FoundryHud.GroupWidth, FoundryHud.GroupHeight);
            }
            BuildKeys();
            BuildHero();
            BuildMenu();
            BuildParty();
            BuildTrays();
            BuildCombat();
            _view.Commands = _commands.ToArray();
            _view.News = _news.ToArray();
            _view.Menu.gameObject.SetActive(false);
            _view.Touch = Child(root.transform, "TouchActions");
            _view.Touch.SetAsLastSibling();
            _view.Touch.anchorMin = _view.Touch.anchorMax = Vector2.zero;
            Face(Child(_view.Touch, "Panel"), "dropdown-menu", true);
            for (int i = 0; i < 3; i++)
                ButtonFace(Child(_view.Touch, "Panel/Buttons/Action" + i), "button-secondary");
        }

        private void BuildKeys()
        {
            RectTransform bar = Child(_column, "HotkeyBar");
            SetFlag(bar.GetComponent<HotkeyBar>(), "HideEmptyRecent");
            for (int i = 0; i < 10; i++)
            {
                RectTransform cell = Move(bar, "Hotkey" + i, _view.Groups[i / 5], 8 + (i % 5) * 58, 8, 58, 58);
                Face(cell, "slot-normal", true);
                Child(cell, "Icon").localScale = Vector3.one * 1.45f;
                Label(Rect("Key", cell, 4, 33, 24, 22), ((i + 1) % 10).ToString(), 16, TextAlignmentOptions.Left);
                RectTransform count = Move(bar, "Count" + i, cell, 1, 2, 52, 22);
                Label(count, "", 16, TextAlignmentOptions.Right);
            }
            for (int i = 0; i < 2; i++)
            {
                RectTransform back = Panel("RecentSlot" + i, _view.Menu, "slot-empty", 12 + i * 58, 136, 58, 58);
                RectTransform recent = Move(bar, "Recent" + i, back, 7, 7, 44, 44);
                recent.GetComponent<Image>().enabled = false;
                _commands.Add(recent.GetComponent<Button>());
            }

            _view.Page = IconButton("Page", _view.Dock, "glyph-swap", 0, 20);
            _view.Page.gameObject.SetActive(false);
            string[] actions = { "Combat", "Skills", "Spells", "Schematics", "Rest", "Character", "Inventory", "Logbook", "Map", "Fate" };
            string[] icons = { "combat", "key", "magick", "schematics", "rest", "character", "inventory", "journal", "map", "fate" };
            for (int i = 0; i < actions.Length; i++)
                Command(actions[i], icons[i], _view.Groups[2 + i / 5], 8 + (i % 5) * 58, 8);
        }

        private void Command(string name, string icon, RectTransform parent, int x, int y)
        {
            RectTransform rect = Move(_column, "Btn" + name, parent, x, y, 58, 58);
            var hud = rect.GetComponent<HudButton>();
            if (hud.CanHighlight)
            {
                hud.News = Face(Rect("News", rect, 39, 39, 18, 18), "lamp-queued");
                hud.News.enabled = false;
                _news.Add(hud.News);
            }
            hud.ArtPath = "";
            hud.HighlightArtPath = "";
            _commands.Add(ButtonFace(rect, "slot"));
            Face(Rect("Glyph", rect, 8, 8, 42, 42), "icon-" + icon).preserveAspect = true;
        }

        private void BuildHero()
        {
            RectTransform hero = Panel("Hero", _view.Dock, "hud-tray", 759, 12, 90, 132);
            _view.Hero = hero;
            _view.OpenCharacter = hero.gameObject.AddComponent<Button>();
            _view.OpenCharacter.targetGraphic = hero.GetComponent<Image>();
            _view.OpenCharacter.navigation = new Navigation { mode = Navigation.Mode.None };
            SetFlag(_view.GetComponent<InterfaceHud>(), "ShowMaximums");
            Face(Rect("Silhouette", hero, 12, 52, 66, 66), "icon-character");
            _view.Portrait = Rect("Portrait", hero, 8, 47, 74, 77).gameObject.AddComponent<Image>();
            _view.Portrait.enabled = false;
            _view.Portrait.raycastTarget = false;
            Face(Rect("Frame", hero, 6, 45, 78, 81), "portrait-normal");
            _view.Health = Gauge("Health", "meter-health", 26);
            _view.Fatigue = Gauge("Fatigue", "meter-fatigue", 7);
            _view.Healthy = _art["meter-health"];
            _view.Poisoned = _art["meter-poison"];
        }

        private Image Gauge(string name, string sprite, int y)
        {
            RectTransform well = Face(Rect(name, _view.Hero, 6, y, 78, 20), "gauge-track").rectTransform;
            Image fill = Face(Rect("Fill", well, 3, 2, 72, 16), sprite);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = 0;
            Face(Rect("Glass", well, 3, 2, 72, 16), "gauge-glass");
            Face(Rect("Frame", well, 0, 0, 78, 20), "gauge-frame");
            Label(Move(_column, name + "Text", well, 0, 0, 78, 20), "", 16);
            return fill;
        }

        private void BuildMenu()
        {
            RectTransform menu = _view.Menu;
            RectTransform toggle = Rect("ToggleMenu", _view.Dock, -12, 12, 68, 74);
            toggle.anchorMin = toggle.anchorMax = toggle.pivot = Vector2.right;
            _view.ToggleMenu = ButtonFace(toggle, "button-square");
            Face(Rect("Glyph", toggle, 16, 29, 36, 36), "glyph-menu");
            Label(Rect("Caption", toggle, 0, 8, 68, 24), "Menu", 17);
            _view.MenuLamp = Face(Rect("News", toggle, 47, 53, 18, 18), "lamp-queued");
            _view.MenuLamp.enabled = false;

            Label(Rect("PanelsLabel", menu, 14, 12, 84, 58), "Panels", 21);
            _view.Fewer = IconButton("Fewer", menu, "glyph-minus", 98, 12);
            _view.PanelCount = Label(Rect("PanelCount", menu, 156, 12, 48, 58), "3", 23);
            _view.More = IconButton("More", menu, "glyph-plus", 204, 12);
            _view.History = IconButton("History", menu, "icon-notes", 266, 12);
            _commands.Add(_view.History);

            Label(Rect("RowsLabel", menu, 14, 74, 84, 58), "Rows", 21);
            _view.RowButtons = new Button[4];
            _view.RowLabels = new TMP_Text[4];
            for (int i = 0; i < 4; i++)
            {
                RectTransform row = Rect("Rows" + i, menu, 94 + i * 58, 74, 58, 58);
                _view.RowButtons[i] = ButtonFace(row, "button-square");
                _view.RowLabels[i] = Label(Rect("Value", row, 0, 0, 58, 58), "1", 23);
            }

            Command("ItemSpells", "magick", menu, 128, 136);
            RectTransform gold = Move(_column, "GoldIcon", menu, 190, 163, 28, 28);
            Face(gold, "coin-gold");
            Label(Move(_column, "MoneyText", menu, 219, 163, 100, 28), "", 18, TextAlignmentOptions.Left);
            Face(Rect("Fate", menu, 190, 135, 27, 27), "icon-fate");
            Label(Move(_column, "FateText", menu, 219, 135, 32, 27), "", 17);
            RectTransform clock = Move(_column, "Clock", menu, 253, 138, 128, 30);
            clock.localScale = Vector3.one * 0.53f;
        }

        private void BuildParty()
        {
            RectTransform party = Move(_view.transform, "Followers", _view.Dock, 12, 12, 252, 50);
            _view.Party = party;
            party.localScale = Vector3.one * 1.5f;
            _view.Followers = party.GetComponent<FollowerPanel>();
            for (int i = 0; i < FollowerPanel.SlotCount; i++)
            {
                RectTransform slot = Child(party, "Slot" + i);
                Position(slot, i * 42, 0, 40, 49);
                Face(slot, "slot-normal", true);
                Face(Rect("Rim", slot, 1, 10, 38, 38), "portrait-normal");
            }
            RectTransform menu = Child(party, "Menu");
            Position(menu, 0, 49, 136, 148);
            Face(menu, "dropdown-menu", true);
            RectTransform special = Child(party, "SpecialButtons");
            Position(special, 0, 50, 124, 19);
            string[] names = { "Toggle", "ScrollUp", "ScrollDown" };
            string[] glyphs = { "down", "left", "right" };
            for (int i = 0; i < names.Length; i++)
            {
                RectTransform button = Child(special, names[i]);
                Position(button, i * 42, 0, 40, 19);
                ButtonFace(button, "button-secondary");
                Image arrow = Face(Rect("Arrow", button, 12, 2, 16, 15), "glyph-" + glyphs[i]);
                if (i != 0) continue;
                var followers = new SerializedObject(_view.Followers);
                followers.FindProperty("FoldArrow").objectReferenceValue = arrow.rectTransform;
                followers.ApplyModifiedPropertiesWithoutUndo();
            }
            RectTransform maintain = Move(_column, "MaintainedSpells", _view.Dock, -12, 92, 176, 32);
            _view.Maintain = maintain;
            maintain.anchorMin = maintain.anchorMax = maintain.pivot = Vector2.right;
            maintain.localScale = Vector3.one * 1.6f;
            SetFlag(maintain.GetComponent<MaintainedSpellBar>(), "HideEmptySlots");
            for (int i = 0; i < 5; i++)
                Position(Child(maintain, "Maintain" + i), (4 - i) * 36, 0, 32, 32);
        }

        private void BuildTrays()
        {
            RectTransform message = Child(_column, "MessageWindow");
            _view.Messages = message.GetComponent<HudMessageWindow>();
            Panel("Well", message, "message-well", 196, 0, 410, 107).SetAsFirstSibling();
            _view.Skills = Child(_column, "SkillBar").gameObject;
            _view.Spells = Child(_column, "SpellTray").gameObject;
            _view.Speech = Child(_column, "Broadcast").gameObject;
            foreach (string name in new[] { "SkillBar/Background", "SpellTray/TrayBg", "SpellTray/ItemBackground", "Broadcast", "RestPanel" })
                Face(Child(_column, name), "dropdown-menu", true);
            Child(_column, "Broadcast/Words").GetComponent<TMP_Text>().color = Color.white;
            RectTransform rest = Child(_column, "RestPanel");
            Position(rest, 280, 6, 240, 168);
            for (int i = 0; i < 8; i++)
            {
                RectTransform row = Child(rest, "Row" + i);
                row.anchoredPosition = new Vector2(10, -10 - 18 * i);
                Face(Child(row, "Button"), "glyph-right");
            }
            RectTransform quantity = Child(_column, "QuantityBar");
            Face(Child(quantity, "Background"), "dialog", true);
            Position(Child(quantity, "Icon"), 214, 36, 38, 38);
            Label(Child(quantity, "Number"), "", 18);
            Position(Child(quantity, "Number"), 346, 35, 83, 40);
            string[] buttons = { "TakeAll", "Minus", "Plus", "Cancel", "Ok" };
            string[] glyphs = { "last", "minus", "plus", "close", "accept" };
            int[] x = { 260, 304, 430, 506, 550 };
            for (int i = 0; i < buttons.Length; i++)
            {
                RectTransform cell = Child(quantity, buttons[i]);
                Position(cell, x[i], 34, 41, 41);
                ButtonFace(cell, "button-square");
                Face(Rect("Mark", cell, 9, 9, 23, 23), "glyph-" + glyphs[i]);
            }
            _view.Replies = Child(_column, "Dialog/Options");
            Position(_view.Replies, 0, 112, 600, 108);
            _view.Replies.anchorMin = _view.Replies.anchorMax = _view.Replies.pivot = BottomCenter;
            Face(_view.Replies, "dropdown-menu", true);
            Face(Child(_view.Replies, "OptionTemplate"), "reply-normal", true);
        }

        private void BuildCombat()
        {
            _view.Turn = Move(_column, "TurnBar", _view.Dock, 0, 150, 500, 60);
            _view.Turn.anchorMin = _view.Turn.anchorMax = _view.Turn.pivot = BottomCenter;
            RectTransform panel = Child(_view.Turn, "Panel");
            _view.TurnPanel = panel.gameObject;
            Position(panel, 0, 0, 500, 60);
            Face(panel, "hud-tray", true);
            for (int i = 0; i < 20; i++)
            {
                int x = 14 + i * 16 + (i / 5) * 6;
                Face(Rect("Unlit" + i, panel, x, 22, 16, 16), "lamp-off").rectTransform.SetAsFirstSibling();
                Position(Child(panel, "Dot" + i), x, 22, 16, 16);
            }
            RectTransform end = Child(panel, "EndTurn");
            Position(end, 365, 6, 128, 48);
            ButtonFace(end, "button-primary");
            Label(Rect("Caption", end, 0, 0, 128, 48), "End turn", 19);
            var turn = new SerializedObject(_view.Turn.GetComponent<TurnBar>());
            turn.FindProperty("Available").objectReferenceValue = _art["lamp-on"];
            turn.FindProperty("Cost").objectReferenceValue = _art["lamp-queued"];
            turn.FindProperty("Deficit").objectReferenceValue = _art["lamp-danger"];
            turn.ApplyModifiedPropertiesWithoutUndo();
            RectTransform order = Move(_column, "TurnOrderBar", _view.transform, 0, 0, 800, 600);
            order.anchorMin = order.anchorMax = order.pivot = new Vector2(0.5f, 1f);
            order.localScale = Vector3.one * 1.6f;
        }

        private static void SetFlag(Component target, string name)
        {
            var so = new SerializedObject(target);
            so.FindProperty(name).boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private Button IconButton(string name, RectTransform parent, string glyph, int x, int y)
        {
            RectTransform rect = Rect(name, parent, x, y, 58, 58);
            Button button = ButtonFace(rect, "button-square");
            Face(Rect("Glyph", rect, 13, 13, 32, 32), glyph).preserveAspect = true;
            return button;
        }

        private Button ButtonFace(RectTransform rect, string family)
        {
            Image image = Face(rect, family + "-normal", true);
            if (!rect.TryGetComponent(out Button button)) button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.transition = Selectable.Transition.SpriteSwap;
            button.spriteState = new SpriteState
            {
                highlightedSprite = _art[family + "-hover"],
                pressedSprite = _art[family + "-pressed"],
                disabledSprite = _art[family + "-disabled"]
            };
            return button;
        }

        private RectTransform Panel(string name, Transform parent, string sprite, int x, int y, int width, int height)
            => Face(Rect(name, parent, x, y, width, height), sprite, true).rectTransform;

        private Image Face(RectTransform rect, string sprite, bool hit = false)
        {
            if (rect.TryGetComponent(out UiSpriteRef reference)) Object.DestroyImmediate(reference);
            if (!rect.TryGetComponent(out Image image)) image = rect.gameObject.AddComponent<Image>();
            image.sprite = _art[sprite];
            image.type = image.sprite.border == Vector4.zero ? Image.Type.Simple : Image.Type.Sliced;
            image.color = Color.white;
            image.raycastTarget = hit;
            return image;
        }

        private static TMP_Text Label(RectTransform rect, string text, int size, TextAlignmentOptions alignment = TextAlignmentOptions.Center)
        {
            if (!rect.TryGetComponent(out TMP_Text label)) label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.color = new Color32(255, 242, 211, 255);
            label.fontStyle = FontStyles.Bold;
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;
            return label;
        }

        private static RectTransform Child(Transform parent, string path) => (RectTransform)parent.Find(path);

        private static RectTransform Move(Transform from, string name, Transform to, int x, int y, int width, int height)
        {
            RectTransform rect = Child(from, name);
            rect.SetParent(to, false);
            Position(rect, x, y, width, height);
            return rect;
        }

        private static RectTransform Rect(string name, Transform parent, int x, int y, int width, int height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            Position(rect, x, y, width, height);
            return rect;
        }

        private static void Position(RectTransform rect, int x, int y, int width, int height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
        }
    }
}
