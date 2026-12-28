using ApanasikDI;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The rotating HUD book and item tabs share five slots. Show only learned college
    /// icons in a row (<c>intgame_college_buttons</c>, y=497) with the selected college's five spell slots
    /// below (<c>intgame_spell_buttons</c>, y=528). An item tab uses the selected object
    /// for the spell list, cost and hotkey binding. Revalidate each selection on activation.
    /// </summary>
    public sealed class SpellTray : MonoBehaviour
    {
        [SerializeField] private GameObject BookBackground;
        [SerializeField] private GameObject ItemBackground;
        [SerializeField] private TMP_Text BookHint;
        [SerializeField] private TMP_Text ItemHint;
        [SerializeField] private TMP_Text ChargeCount;
        [SerializeField] private Button[] _collegeBtns = new Button[16];
        [SerializeField] private UiSpriteRef[] _collegeArts = new UiSpriteRef[16]; // frame 1 = selected
        [SerializeField] private Button[] _slots = new Button[5];
        [SerializeField] private Image[] _slotIcons = new Image[5];

        [Inject] private World.ArcanumSectorDemo _demo;
        [Inject] private World.GameTables _tables;
        [Inject] private HudMessages _messages;
        [Inject] private World.Hotkeys _hotkeys;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private GameEvents _events;
        [Inject] private Controls.GameInput _input;

        private int _college;
        private bool _bound;
        private WorldObject _item;
        private bool _itemMode;
        private readonly HotkeyDragSource[] _carried = new HotkeyDragSource[5];
        private readonly Vector2[] _bookPositions = new Vector2[5];
        private static readonly int[] ItemX = { 353, 402, 451, 501, 550 };
        private int _charges;
        private bool _identified;

        private void Awake()
        {
            for (int i = 0; i < _collegeBtns.Length; i++)
            {
                int college = i;
                if (!_collegeBtns[i]) continue;
                _collegeBtns[i].onClick.AddListener(() => SelectCollege(college));
                _collegeBtns[i].gameObject.AddComponent<UiHover>().Changed += show =>
                {
                    if (BookHint) BookHint.text = show ? _messages.CollegeName(college) : "";
                };
            }
            for (int i = 0; i < _slots.Length; i++)
            {
                int slot = i;
                if (!_slots[i]) continue;
                _slots[i].onClick.AddListener(() => CastSlot(slot));
                _slots[i].gameObject.AddComponent<UiHover>().Changed += show =>
                {
                    TMP_Text text = _itemMode ? ItemHint : BookHint;
                    if (text) text.text = show ? SlotSpell(slot)?.Name ?? "" : "";
                };
                _carried[i] = _slots[i].GetComponent<HotkeyDragSource>();
                _bookPositions[i] = ((RectTransform)_slots[i].transform).anchoredPosition;
            }
        }

        public void Toggle() => Open(!gameObject.activeSelf, null);
        public void ToggleBook() => Open(!gameObject.activeSelf || _itemMode, null);
        public void ToggleItem(WorldObject item) => Open(!gameObject.activeSelf || item != _item, item);

        private void Open(bool show, WorldObject item)
        {
            _item = show ? item : null;
            _itemMode = _item;
            gameObject.SetActive(show);
            _events?.Ui.Raise(UiSound.ButtonClick);
            if (show) Refresh();
        }

        private void Update()
        {
            if (!_itemMode || !_demo) return;
            if (!_item || !_demo.Player || _item.ParentOid != _demo.Player.Oid || (_item.ObjectFlags & 1u) != 0)
                Open(false, null);
            else if (_charges != _item.SpellMana || _identified != NpcItemServices.IsIdentified(_item)) Refresh();
        }

        private void SelectCollege(int college)
        {
            if (!_demo || _itemMode || Advancement.SpellCollegeLevel(_demo.LocalCritter, (MagickCollege)college) == 0) return;
            _college = college;
            if (Casting.Maintenance != null) Casting.Maintenance.SelectedCollege = college;
            _events?.Ui.Raise(UiSound.ButtonClick);
            Refresh();
        }

        private Spell SlotSpell(int slot)
        {
            if (!_demo || _tables.LearnableSpells == null) return null;
            if (_itemMode) return _demo.ItemSpellAt(_item, slot);
            foreach (Spell spell in _tables.LearnableSpells)
                if (spell != null && (int)spell.College == _college && spell.Level == slot + 1)
                    return _hotkeys.Knows(spell) ? spell : null;
            return null;
        }

        private void Refresh()
        {
            _college = Casting.Maintenance?.SelectedCollege ?? _college;
            if (!_bound && _sprites != null)
            {
                UiSpriteBinder.BindAll(gameObject, _sprites);
                _bound = true;
            }
            if (BookBackground) BookBackground.SetActive(!_itemMode);
            if (ItemBackground) ItemBackground.SetActive(_itemMode);
            if (BookHint) BookHint.text = "";
            if (ItemHint) ItemHint.text = "";
            if (ChargeCount) ChargeCount.text = "";
            if (_itemMode && _demo && _item)
            {
                _charges = _item.SpellMana;
                _identified = NpcItemServices.IsIdentified(_item);
                if (ChargeCount) ChargeCount.text = _identified && _charges >= 0 ? _charges.ToString() : "";
            }

            for (int i = 0; i < _collegeBtns.Length; i++)
            {
                bool known = !_itemMode && _demo && Advancement.SpellCollegeLevel(_demo.LocalCritter, (MagickCollege)i) > 0;
                if (_collegeBtns[i]) _collegeBtns[i].gameObject.SetActive(known);
                if (!known || !_collegeArts[i]) continue;
                _collegeArts[i].Frame = i == _college ? 1 : 0;
                if (_sprites != null) _collegeArts[i].Apply(_sprites);
            }
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i]) continue;
                Spell spell = SlotSpell(i);
                _slots[i].gameObject.SetActive(spell != null);
                _slots[i].interactable = spell != null;
                ((RectTransform)_slots[i].transform).anchoredPosition = _itemMode
                    ? new Vector2(ItemX[i] - 4, 600 - 542 - 36) : _bookPositions[i];
                if (_carried[i])
                {
                    _carried[i].Kind = _itemMode ? HotkeyKind.ItemSpell : HotkeyKind.Spell;
                    _carried[i].Item = _item;
                    _carried[i].Data = spell?.Id ?? -1;
                }
                if (!_slotIcons[i]) continue;
                Sprite icon = spell != null && _sprites != null ? _sprites.GetInterfaceSprite(MaintainedSpellBar.SpellIcon(spell.Id)) : null;
                _slotIcons[i].sprite = icon;
                _slotIcons[i].enabled = icon;
            }
        }

        private void CastSlot(int slot)
        {
            Spell spell = SlotSpell(slot);
            if (spell == null) { Refresh(); return; }
            _events?.Ui.Raise(UiSound.ButtonClick);
            if (_itemMode)
            {
                _demo.ActivateItemSpell(_item, spell.Id, _input.KeyHeld(KeyCode.LeftShift) || _input.KeyHeld(KeyCode.RightShift));
            }
            else
            {
                _hotkeys.Remember(HotkeyKind.Spell, spell.Id);
                _demo.CastSpell(spell);
            }
        }
    }
}
