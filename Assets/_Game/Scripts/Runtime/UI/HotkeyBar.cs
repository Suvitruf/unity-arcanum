using ApanasikDI;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Magick;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The hotkey bar of the main interface (engine <c>hotkey_ui.c</c>): ten slots over the bottom bar's
    /// own painted frames — x {198, 237, 276, 315, 354, 418, 456, 495, 534, 573}, y 445, 32×32 (table
    /// 0x5CB4BC). A slot shows an icon and, for an item, how many of it the player holds; nothing else —
    /// the original draws no key numbers, no tint and no pressed state.
    /// <para>The keys 1…9 and 0 press the slots; Shift turns an item's use on the player itself. The
    /// world owns what a slot holds and does (<c>ArcanumSectorDemo.Hotkeys.cs</c>). Built by
    /// <c>InterfaceHudBuilder</c>.</para>
    /// </summary>
    public sealed class HotkeyBar : MonoBehaviour
    {
        // skill_ui.c:37: the skill bar's button arts.
        private static readonly int[] SkillArt = { 279, 280, 282, 278 };

        /// <summary>The interface art of a skill-bar button (0..3), or -1.</summary>
        public static int SkillIcon(int button) => button >= 0 && button < SkillArt.Length ? SkillArt[button] : -1;

        // spell.c:44 spell_college_small_icons, in college order; a spell's icon is its college's + 1 + level − 1.
        private static readonly int[] CollegeIconArt = { 11, 44, 38, 92, 50, 86, 56, 98, 62, 68, 74, 104, 110, 80, 116, 122 };

        // intgame.c:544: the class icon of a weapon by the kind its art names; of armour by what it covers.
        private static readonly int[] WeaponIcon = { 391, 391, 391, 391, 391, 391, 392, 391, 395, 391, 392, 391, 391, 391, 391 };
        private static readonly int[] ArmourKindIcon = { 402, 402, 405, 405, 405, 408, 405, 405, 402 };
        private static readonly int[] ArmourCoverIcon = { 0, 405, 405, 405, 405, 411, 414 };
        private static readonly int[] WrittenIcon = { 428, 429, 431, 430, 428, 462, 428 };

        private static readonly KeyCode[] Keys =
        {
            KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.Alpha5,
            KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.Alpha8, KeyCode.Alpha9, KeyCode.Alpha0,
        };

        [SerializeField] private Button[] Recent = new Button[2];
        [SerializeField] private bool HideEmptyRecent;
        [SerializeField] private Image[] Icons = new Image[Hotkeys.SlotCount];
        [SerializeField] private TMP_Text[] Counts = new TMP_Text[Hotkeys.SlotCount];

        [Inject] private ArcanumSectorDemo _demo;
        [Inject] private GameTables _tables;
        [Inject] private HudMessages _messages;
        [Inject] private Hotkeys _hotkeys;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private GameEvents _events;
        [Inject] private GameInput _input;
        [Inject] private InputMap _keys;
        [Inject] private WindowsManager _windows;

        private readonly bool[] _reservedDigits = new bool[Keys.Length];
        private bool _reservedRecent;
        private int _shownVersion = -1;
        private float _nextSync;
        private readonly int[] _shownCounts = new int[Hotkeys.SlotCount];

        private void Awake()
        {
            for (int i = 0; i < Recent.Length; i++)
            {
                int index = i;
                if (Recent[i]) Recent[i].onClick.AddListener(() =>
                {
                    _hotkeys?.PressRecent(index, _input.KeyHeld(KeyCode.LeftShift) || _input.KeyHeld(KeyCode.RightShift));
                });
            }
        }

        private void Update()
        {
            if (!_demo) return;
            PollKeys();
            if (Time.unscaledTime >= _nextSync)
            {
                _nextSync = Time.unscaledTime + 0.2f;
                _hotkeys.Sync();
            }

            if (_hotkeys.Version != _shownVersion) Redraw();
            else RefreshCounts();
        }

        // intgame_process_event (0x54DE50): the digits press the slots whatever window is open — but not
        // while something is being typed or said, and in a turn-based fight on the player's turn only.
        private void PollKeys()
        {
            if (_keys.IsCapturing) return;
            // The HUD sits behind the pregame flow (name, race, stats): a window there is WindowModal
            // too, so without this the bar's own keys would reach it (ArcanumSectorDemo.OpenGameplaySheet
            // and CharacterSheetWindow guard the same way).
            if (_windows && _windows.InCharacterCreation) return;
            // A digit that has just picked a reply of a conversation (and so, perhaps, ended it) is not
            // also a slot's key.
            if (Time.frameCount == InterfaceHud.ReplyKeyFrame) return;
            InputContext context = _keys.TopContext;
            if (context != InputContext.Gameplay && context != InputContext.WindowModal) return;
            bool shift = _input.KeyHeld(KeyCode.LeftShift) || _input.KeyHeld(KeyCode.RightShift);
            if (Released(KeyCode.A, ref _reservedRecent)) _hotkeys.PressRecent(0, shift);
            for (int i = 0; i < Keys.Length; i++)
            {
                if (!Released(Keys[i], ref _reservedDigits[i])) continue;
                if (_demo.Combat.TurnBasedActive && !_demo.Combat.IsTurn(_demo.LocalCritter)) return;
                _hotkeys.Press(i, shift);
                return;
            }

            // Debug actions fire on press. Keep their key reserved even if Shift comes up first.
            bool Released(KeyCode key, ref bool reserved)
            {
                if (_input.KeyDown(key)) reserved = shift && _keys.ReservesShiftChord(key);
                if (!_input.KeyUp(key)) return false;
                bool blocked = reserved || (shift && _keys.ReservesShiftChord(key));
                reserved = false;
                return !blocked;
            }
        }

        internal void Hover(int slot, bool show)
        {
            if (!_demo) return;
            HotkeyKind kind = _hotkeys.KindAt(slot);
            if (kind == HotkeyKind.Item)
            {
                if (show) _demo.ExamineUnderPointer(_hotkeys.ItemAt(slot));
                else _demo.ClearExamined();
            }
            else if (kind == HotkeyKind.Spell || kind == HotkeyKind.ItemSpell)
                _messages.HoverSpell(_tables.FindSpell(_hotkeys.DataAt(slot)), show);
        }

        /// <summary>Whether this pointer's drag carries things to the bar.</summary>
        public bool Carries(PointerEventData e) => HotkeyDragSource.Carries(e, _input);

        /// <summary>A slot is clicked.</summary>
        public void Press(int slot)
        {
            if (!_demo) return;
            _hotkeys.Press(slot, _input.KeyHeld(KeyCode.LeftShift) || _input.KeyHeld(KeyCode.RightShift));
        }

        /// <summary>Something is let go over a slot: an item dragged out of the inventory, a skill or a
        /// spell carried from its tab, or another slot.</summary>
        public void Drop(int slot, PointerEventData e)
        {
            if (!_demo || !e.pointerDrag) return;
            if (e.pointerDrag.TryGetComponent(out DraggableItem dragged) && dragged.Item)
            {
                if (_hotkeys.PutItem(dragged.Item, slot)) _events?.Items.RaiseMoved(dragged.Item, _demo.Player, ItemMove.Drop);
                return;
            }

            if (e.pointerDrag.TryGetComponent(out HotkeySlotView other))
            {
                if (HotkeyDragSource.Carries(e, _input)) _hotkeys.Move(other.Index, slot);
                return;
            }

            if (!e.pointerDrag.TryGetComponent(out HotkeyDragSource source)) return;
            HotkeyCargo cargo = source.Cargo;
            if (cargo.Kind == HotkeyKind.Skill) _hotkeys.PutSkill(cargo.Data, slot);
            else if (cargo.Kind == HotkeyKind.ItemSpell) _hotkeys.PutItemSpell(cargo.Item, cargo.Data, slot);
            else if (cargo.Kind == HotkeyKind.Spell) _hotkeys.PutSpell(cargo.Data, slot);
        }

        /// <summary>A slot begins to be carried. False for an empty one.</summary>
        public bool BeginCarry(int slot) => _hotkeys != null && _hotkeys.KindAt(slot) != HotkeyKind.None;

        /// <summary>A carried slot is let go. Over a slot, that slot's drop has dealt with it; anywhere
        /// else the slot is emptied.</summary>
        public void EndCarry(int slot, PointerEventData e)
        {
            GameObject over = e.pointerCurrentRaycast.gameObject;
            if (over && over.GetComponentInParent<HotkeySlotView>()) return;
            _hotkeys?.Clear(slot);
        }

        private void Redraw()
        {
            _shownVersion = _hotkeys.Version;
            for (int i = 0; i < Recent.Length; i++)
                if (Recent[i] && _sprites != null)
                {
                    int data = _hotkeys.RecentData(i);
                    int art = _hotkeys.RecentKind(i) == HotkeyKind.Skill
                        ? (data >= 0 && data < SkillArt.Length ? SkillArt[data] : -1) : MaintainedSpellBar.SpellIcon(data);
                    Recent[i].image.sprite = art >= 0 ? _sprites.GetInterfaceSprite(art) : null;
                    if (HideEmptyRecent) Recent[i].image.enabled = Recent[i].image.sprite;
                }
            for (int i = 0; i < Icons.Length; i++)
            {
                Sprite icon = IconOf(i);
                if (Icons[i])
                {
                    Icons[i].sprite = icon;
                    Icons[i].enabled = icon;
                    if (icon) Fit(Icons[i].rectTransform, icon);
                }

                _shownCounts[i] = -1;
            }

            RefreshCounts();
        }

        // The number over an item's slot (hotkey_ui.c:560): shown for one as well; none for skills and spells.
        private void RefreshCounts()
        {
            for (int i = 0; i < Counts.Length; i++)
            {
                if (!Counts[i]) continue;
                int count = _hotkeys.KindAt(i) == HotkeyKind.Item ? _hotkeys.CountAt(i) : 0;
                if (count == _shownCounts[i]) continue;
                _shownCounts[i] = count;
                Counts[i].text = count > 0 && count < 10000 ? count.ToString() : "";
            }
        }

        private Sprite IconOf(int slot)
        {
            if (_sprites == null) return null;
            switch (_hotkeys.KindAt(slot))
            {
                case HotkeyKind.Skill:
                {
                    int skill = _hotkeys.DataAt(slot);
                    return skill >= 0 && skill < SkillArt.Length ? _sprites.GetInterfaceSprite(SkillArt[skill]) : null;
                }
                case HotkeyKind.ItemSpell:
                case HotkeyKind.Spell:
                {
                    Spell spell = _tables.FindSpell(_hotkeys.DataAt(slot));
                    int college = spell != null ? (int)spell.College : -1;
                    return college >= 0 && college < CollegeIconArt.Length
                        ? _sprites.GetInterfaceSprite(CollegeIconArt[college] + spell.Level) : null;
                }
                case HotkeyKind.Item:
                {
                    WorldObject item = _hotkeys.ItemAt(slot);
                    if (!item) return null;
                    // An item whose own picture fits the slot shows it; any other its class icon.
                    if (item.Icon && item.Icon.rect.width <= 32f && item.Icon.rect.height <= 32f) return item.Icon;
                    return _sprites.GetInterfaceSprite(ClassIcon(item));
                }
                default:
                    return null;
            }
        }

        // hotkey_ui.c:540: art larger than the slot is drawn into it; smaller art at its own size, centred.
        private static void Fit(RectTransform icon, Sprite sprite)
        {
            icon.sizeDelta = new Vector2(Mathf.Min(32f, sprite.rect.width), Mathf.Min(32f, sprite.rect.height));
        }

        /// <summary><c>intgame_item_icon_get</c> (intgame.c:6847, retail 0x554C20): the interface art of an
        /// item's class — by kind of weapon, by what armour covers, by the item's type — with the next
        /// art for a magickal item and the one after for a technological one.</summary>
        public static int ClassIcon(WorldObject item)
        {
            int complexity = item.ItemComplexity;
            int bent = complexity > 0 ? 1 : complexity < 0 ? 2 : 0;
            int Kind(uint? art) => art.HasValue && ArtId.Type(art.Value) == ArtId.TypeItem ? (int)((art.Value >> 6) & 0xF) : 0;
            int Cover(uint? art) => art.HasValue && ArtId.Type(art.Value) == ArtId.TypeItem ? (int)((art.Value >> 14) & 0x7) : 0;
            bool hexed = (item.ItemFlags & 0x40) != 0 && (item.ItemComplexity <= 0 || (item.ItemFlags & 0x1) != 0);
            switch (item.Type)
            {
                case ObjectType.Weapon:
                {
                    int kind = Kind(item.UseArtId);
                    if (hexed) return kind == 8 ? 792 : kind == 2 || kind == 3 || kind == 4 || kind == 5 || kind == 7 || kind == 13 ? 791 : 440;
                    return WeaponIcon[Mathf.Min(kind, WeaponIcon.Length - 1)] + bent;
                }
                case ObjectType.Armor:
                {
                    int cover = Cover(item.InventoryArtId);
                    int kind = Kind(item.UseArtId);
                    if (hexed) return cover == 0 ? (kind == 1 || kind == 8 ? 794 : kind == 5 ? 797 : 793) : cover == 5 ? 796 : cover == 6 ? 795 : 793;
                    int icon = cover == 0 ? ArmourKindIcon[Mathf.Min(kind, ArmourKindIcon.Length - 1)]
                        : ArmourCoverIcon[Mathf.Min(cover, ArmourCoverIcon.Length - 1)];
                    return icon + bent;
                }
                case ObjectType.Gold: return hexed ? 440 : 417;
                case ObjectType.Food:
                    if (hexed) return 440;
                    // A technological potion by its discipline: herbology 420, chemistry 421, therapeutics 419.
                    return complexity > 0 ? 418 : complexity < 0 ? TechFoodIcon(item) : 423;
                case ObjectType.Scroll: return hexed ? 440 : 425;
                case ObjectType.Key: return hexed ? 440 : 426;
                case ObjectType.KeyRing: return hexed ? 440 : 427;
                case ObjectType.Written:
                    return hexed ? 440 : WrittenIcon[Mathf.Clamp(item.WrittenSubtype, 0, WrittenIcon.Length - 1)];
                default: return hexed ? 440 : 432 + bent;
            }
        }

        private static int TechFoodIcon(WorldObject item)
        {
            const int Herbology = 0, Chemistry = 1, Therapeutics = 7; // TECH_* (tech.h)
            switch (item.ItemDiscipline)
            {
                case Herbology: return 420;
                case Chemistry: return 421;
                case Therapeutics: return 419;
                default: return 423;
            }
        }
    }
}
