using ApanasikDI;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>The five retail maintain slots (intgame.c / spell_ui.c). Empty slots retain their
    /// position when a spell ends; new invocations occupy the first free slot.</summary>
    public sealed class MaintainedSpellBar : MonoBehaviour
    {
        private static readonly int[] CollegeIcons = { 11, 44, 38, 92, 50, 86, 56, 98, 62, 68, 74, 104, 110, 80, 116, 122 };

        [SerializeField] private Button[] Slots = new Button[5];
        [SerializeField] private Image[] Icons = new Image[5];
        [SerializeField] private bool HideEmptySlots;
        [Inject] private LocalPlayer _localPlayer;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private GameEvents _events;

        private readonly MaintainedSpell[] _shown = new MaintainedSpell[5];
        private readonly int[] _art = { -1, -1, -1, -1, -1 };
        private readonly Vector2[] _positions = new Vector2[5];
        [Inject] private World.ArcanumSectorDemo _demo;
        private int _hoveredSlot = -1;
        private InterfaceHud _hud;

        /// <summary>spell.c's icon table for the 80 college spells, resolved through interface.mes.</summary>
        public static int SpellIcon(int spellId) => spellId >= 0 && spellId < SpellRulesResolver.MagickSpellCount
            ? CollegeIcons[spellId / 5] + 1 + spellId % 5 : -1;

        public static bool IsVisible(MaintainedSpell run, Critter caster) => caster != null && run != null && run.Caster == caster &&
            !run.Ended && !run.PendingBegin && run.InterruptDelay <= 0f && (!run.Ending || run.HudSlot >= 0) &&
            run.Spell != null && run.Spell.IsMaintained && !run.Spell.IsTech &&
            run.Spell.Id >= 0 && run.Spell.Id < SpellRulesResolver.CatalogCount;

        private static int SlotArt(MaintainedSpell run, int slot, int capacity)
        {
            if (run == null) return (slot < capacity ? 188 : 628) + slot;
            // spell_icon uses the generic magick button for non-college spells, including item summons.
            int icon = SpellIcon(run.Spell.Id);
            return icon >= 0 ? icon : 36;
        }

        private void Awake()
        {
            _hud = GetComponentInParent<InterfaceHud>();
            for (int i = 0; i < Slots.Length && i < _shown.Length; i++)
            {
                int slot = i;
                if (!Slots[i]) continue;
                _positions[i] = ((RectTransform)Slots[i].transform).anchoredPosition;
                Slots[i].onClick.AddListener(() => Dismiss(slot));
                Slots[i].gameObject.AddComponent<MaintainedSpellHover>().Bind(this, slot);
            }
        }

        private void Update()
        {
            SpellMaintenance maintenance = Casting.Maintenance;
            Critter caster = _localPlayer?.Character;
            int capacity = caster != null ? SpellRules.MaintainSlots(caster.Stats.Effective(Stat.Intelligence)) : 0;
            System.Array.Clear(_shown, 0, _shown.Length);
            if (maintenance != null)
            {
                var activeSpells = maintenance.Active;
                for (int index = 0; index < activeSpells.Count; index++)
                {
                    MaintainedSpell run = activeSpells[index];
                    if (IsVisible(run, caster) && run.HudSlot >= 0 && run.HudSlot < _shown.Length)
                        _shown[run.HudSlot] = run;
                }
                for (int index = 0; index < activeSpells.Count; index++)
                {
                    MaintainedSpell run = activeSpells[index];
                    if (!IsVisible(run, caster) || System.Array.IndexOf(_shown, run) >= 0) continue;
                    for (int i = 0; i < capacity && i < _shown.Length; i++)
                    {
                        if (_shown[i] != null || !maintenance.CanDisplay(i, run)) continue;
                        _shown[i] = run;
                        run.HudSlot = i;
                        break;
                    }
                }
            }
            for (int i = 0; i < _shown.Length && i < Slots.Length && i < Icons.Length; i++)
            {
                if (!Slots[i] || !Icons[i]) continue;
                bool active = _shown[i] != null;
                if (HideEmptySlots && Slots[i].gameObject.activeSelf != active) Slots[i].gameObject.SetActive(active);
                // spell_ui_maintain_click keeps the icon but locks it until the end callback.
                Slots[i].interactable = active && !_shown[i].Ending;
                if (!Slots[i].interactable && _hoveredSlot == i) Hover(i, false);
                int art = SlotArt(_shown[i], i, capacity);
                if (_sprites == null || _art[i] == art) continue;
                _art[i] = art;
                Image icon = Icons[i];
                icon.sprite = _sprites.GetInterfaceSprite(art);
                icon.enabled = icon.sprite;
                // SetNativeSize reads the current override. Only hover and press need one.
                Slots[i].spriteState = active && icon.sprite ? new SpriteState
                {
                    pressedSprite = _sprites.GetInterfaceSprite(art, 1),
                    highlightedSprite = _sprites.GetInterfaceSprite(art, 2),
                } : default;
                if (icon.sprite) icon.SetNativeSize();
                // Unavailable-slot art covers a one-pixel border around the regular 32x32 slot.
                icon.rectTransform.anchoredPosition = _positions[i] + (!active && i >= capacity ? new Vector2(-1, 1) : Vector2.zero);
            }
        }

        private void OnDisable()
        {
            if (_hoveredSlot >= 0) Hover(_hoveredSlot, false);
        }

        private void Dismiss(int slot)
        {
            MaintainedSpell run = _shown[slot];
            if (run == null) return;
            _events?.Ui.Raise(UiSound.ButtonClick);
            Casting.Maintenance?.End(run);
            Hover(slot, false);
        }

        internal void Hover(int slot, bool show)
        {
            if (show && !Slots[slot].interactable) return;
            if (!show && slot != _hoveredSlot) return;
            _hoveredSlot = show ? slot : -1;
            MaintainedSpell run = show ? _shown[slot] : null;
            if (_demo) _demo.HighlightMaintained(run);
            if (_hud) _hud.SetRollover(run?.Spell.Name);
        }
    }

    /// <summary>Pointer routing for the builder-created slot; dependencies are supplied by its parent.</summary>
    public sealed class MaintainedSpellHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private MaintainedSpellBar _bar;
        private int _slot;
        public void Bind(MaintainedSpellBar bar, int slot) { _bar = bar; _slot = slot; }
        public void OnPointerEnter(PointerEventData data) { if (_bar) _bar.Hover(_slot, true); }
        public void OnPointerExit(PointerEventData data) { if (_bar) _bar.Hover(_slot, false); }
    }
}
