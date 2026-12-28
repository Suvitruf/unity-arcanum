using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The follower portraits down the left edge of the screen (engine <c>follower_ui.c</c>): six slots,
    /// each the frame art with the follower's 32×32 portrait, a health bar and a fatigue bar cut to the
    /// percentage left; the portrait turns red under a fifth of the health, the health bar swaps to the
    /// poison art while poisoned. Below them a button folds the column away, and two more scroll it when
    /// there are more followers than slots. Built by <c>InterfaceHudBuilder</c> at the engine's
    /// coordinates; on a screen wider than the engine's the three buttons drop to the bottom edge, as
    /// arcanum-ce's <c>follower_ui_resize</c> has them.
    /// <para>The buttons are the engine's (<c>follower_ui_message_filter</c>): the primary one on a
    /// portrait is a click on the follower itself — the target of a spell being aimed, or a word with
    /// it —, the secondary one opens the command menu beside the portrait (art 826, the eight rows of
    /// <c>mes/follower_ui.mes</c>). Walk and Attack then wait for a click in the world; the other orders
    /// are spoken at once. <see cref="FollowerOrders"/> gives them.</para>
    /// </summary>
    public sealed class FollowerPanel : MonoBehaviour
    {
        public const int SlotCount = 6; // FOLLOWER_UI_SLOTS
        public const int CommandCount = FollowerOrders.CommandCount;

        private const int LowHealthPercent = 20;     // FOLLOWER_UI_LOW_HP_THRESHOLD
        private const int PoisonThreshold = 20;      // FOLLOWER_UI_POISON_LEVEL_THRESHOLD
        private const float WideScreenExtra = 134f;  // FOLLOWER_UI_WIDESCREEN_EXTRA_WIDTH_THRESHOLD
        private const float BottomBarHeight = 159f;  // the special buttons sit on the bottom bar, or on the screen's edge
        private const int HealthArt = 505, PoisonArt = 616, ArrowDownArt = 501, ArrowUpArt = 502;
        private const int ScrollUpOnArt = 506, ScrollUpOffArt = 507, ScrollDownOnArt = 508, ScrollDownOffArt = 509;

        // intgame_examine_portrait: the icon of a follower that has no portrait of its own.
        private const int UndeadArt = 384, MonsterArt = 383, AnimalArt = 385, MechanicalArt = 434;
        private const int OcfMonster = 0x8000;
        private static readonly int[] RaceArt = { 375, 378, 376, 377, 379, 380, 381, 382, 376, 382, 381 }; // intgame_race_icons

        private static readonly Color DeadColor = new Color(0.45f, 0.45f, 0.45f);

        // follower_ui_init: the three fonts of the command menu.
        private static readonly Color RowColor = Color.white;
        private static readonly Color RowDisabledColor = new Color32(128, 128, 128, 255);
        private static readonly Color RowHighlightColor = new Color32(255, 210, 0, 255);

        [SerializeField] private Button[] Slots = new Button[SlotCount];
        [SerializeField] private Image[] Portraits = new Image[SlotCount];
        [SerializeField] private Image[] HealthBars = new Image[SlotCount];
        [SerializeField] private Image[] FatigueBars = new Image[SlotCount];
        [SerializeField] private Image[] Tints = new Image[SlotCount];
        [SerializeField] private RectTransform SpecialButtons;
        [Tooltip("Optional fold arrow for a horizontal party strip. The classic column uses installed button art.")]
        [SerializeField] private RectTransform FoldArrow;
        [SerializeField] private Button ToggleButton;
        [SerializeField] private Button ScrollUpButton;
        [SerializeField] private Button ScrollDownButton;
        [SerializeField] private RectTransform Menu;
        [SerializeField] private Button[] MenuRows = new Button[CommandCount];
        [SerializeField] private TMP_Text[] MenuLabels = new TMP_Text[CommandCount];

        [Inject] private ArcanumSectorDemo _demo;
        [Inject] private FollowerOrders _orders;
        [Inject] private Targeting _targeting;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private WindowsManager _windows;
        [Inject] private GameInput _input;
        [Inject] private PortraitGallery _gallery;

        private readonly List<Critter> _followers = new List<Critter>();
        private readonly Critter[] _slotCritter = new Critter[SlotCount];
        private readonly bool[] _slotPoisoned = new bool[SlotCount];
        private readonly bool[] _slotArtBound = new bool[SlotCount];
        private InterfaceHud _hud;
        private Material _tintMaterial;
        private Critter _menuFor;
        private int _menuFrame;      // the frame the menu was opened in
        private int _menuRow = -1;   // the row the pointer is on
        private bool _menuArtBound;
        private bool _isClickSpent;  // the press that closed the menu: its release does nothing more
        private int _hoverSlot = -1; // the slot the pointer is on
        private bool _shown = true; // follower_ui_visible
        private int _top;           // follower_ui_top_index
        private Saves.WorldSaveData _panelSave;
        private int _toggleArt, _scrollUpArt, _scrollDownArt;

        internal int VisibleCount => _shown ? Mathf.Min(SlotCount, _followers.Count) : 0;

        /// <summary>The panel as shown, for probes: whether the column is up, the followers, the first
        /// one shown, one "name hp% fatigue%" entry per visible slot with its flags, and the follower
        /// whose menu is open.</summary>
        public string Describe()
        {
            var text = new System.Text.StringBuilder();
            text.Append($"shown={_shown} followers={_followers.Count} top={_top} slots=");
            for (int i = 0; i < SlotCount; i++)
            {
                if (!Slots[i] || !Slots[i].gameObject.activeSelf || _slotCritter[i] == null) continue;
                Critter critter = _slotCritter[i];
                text.Append($"[{critter.Body.DisplayName} hp={HealthPercent(critter)} fatigue={FatiguePercent(critter)}")
                    .Append(Tints[i].enabled ? " low" : "").Append(_slotPoisoned[i] ? " poisoned" : "").Append(']');
            }
            text.Append($" menu={(_menuFor != null && _menuFor.Body ? _menuFor.Body.DisplayName : "closed")}");
            if (_menuFor != null)
            {
                text.Append(" rows=");
                for (int i = 0; i < MenuLabels.Length; i++)
                    text.Append(i > 0 ? " | " : "").Append(MenuLabels[i].text).Append(MenuLabels[i].color == RowDisabledColor ? " (off)" : "");
            }
            if (_targeting.Mode == AimMode.Order) text.Append(" ordering");
            return text.ToString();
        }

        /// <summary>For probes: the secondary button on the portrait in <paramref name="slot"/>.</summary>
        public void OpenMenuOf(int slot)
        {
            if (slot >= 0 && slot < SlotCount) OpenMenu(slot);
        }

        /// <summary>For probes: the middle of a slot, in screen pixels.</summary>
        public Vector2 SlotCentre(int slot)
        {
            if (slot < 0 || slot >= SlotCount || !Slots[slot]) return Vector2.zero;
            var rect = (RectTransform)Slots[slot].transform;
            return RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        }

        /// <summary>For probes: a row of the open menu is chosen.</summary>
        public void ChooseRow(int row)
        {
            if (row >= 0 && row < CommandCount) Choose((FollowerCommand)row);
        }

        private void Awake()
        {
            _hud = GetComponentInParent<InterfaceHud>();
            for (int i = 0; i < SlotCount; i++)
            {
                int slot = i;
                if (!Slots[i]) continue;
                Slots[i].onClick.AddListener(() => ClickPortrait(slot));
                Slots[i].gameObject.AddComponent<FollowerSlotHover>().Bind(this, slot);
                Slots[i].gameObject.SetActive(false);
            }
            ToggleButton.onClick.AddListener(Toggle);
            ScrollUpButton.onClick.AddListener(() => Scroll(-1));
            ScrollDownButton.onClick.AddListener(() => Scroll(1));
            for (int i = 0; i < MenuRows.Length; i++)
            {
                var command = (FollowerCommand)i;
                if (MenuRows[i]) MenuRows[i].onClick.AddListener(() => Choose(command));
            }
            Menu.gameObject.SetActive(false);
            ToggleButton.gameObject.SetActive(false);
            ScrollUpButton.gameObject.SetActive(false);
            ScrollDownButton.gameObject.SetActive(false);

            // tig_window_tint in its additive mode: the red is added to the portrait, not laid over it.
            Shader additive = Shader.Find("Arcanum/SpriteAdditive");
            if (additive) _tintMaterial = new Material(additive);
            foreach (Image tint in Tints)
            {
                if (!tint) continue;
                if (_tintMaterial) tint.material = _tintMaterial;
                tint.enabled = false;
            }
        }

        private void OnDisable()
        {
            if (_hoverSlot >= 0) Hover(_hoverSlot, false);
        }

        private void OnDestroy()
        {
            if (_tintMaterial) Destroy(_tintMaterial);
        }

        private void Update()
        {
            if (_demo && (_demo.IsChangingMap || _demo.SaveProfile?.LoadingWorld == true)) return;
            Saves.WorldSaveData save = _demo ? _demo.SaveProfile?.Data?.World : null;
            if (save != _panelSave)
            {
                _panelSave = save;
                _shown = save?.FollowersFolded != true;
                _top = save?.FirstFollower ?? 0;
            }
            CollectFollowers();
            if (_hoverSlot >= 0 && IsInDialog()) Hover(_hoverSlot, false);
            // A window covers the screen in the engine; ours leave the sides of a wide one open.
            bool covered = _windows && _windows.HasOpenWindows();
            bool column = _shown && !covered;
            for (int i = 0; i < SlotCount; i++)
            {
                Critter critter = column && _top + i < _followers.Count ? _followers[_top + i] : null;
                ShowSlot(i, critter);
            }
            ShowSpecialButtons(covered);

            if (_menuFor == null)
            {
                // The secondary button let go on a portrait opens its menu (follower_ui.c:818) — not in a
                // conversation, and not with the press that has just closed another menu.
                if (_input.Up(PointerButton.Secondary) && !_isClickSpent && _hoverSlot >= 0 && column && !IsInDialog())
                    OpenMenu(_hoverSlot);
                return;
            }

            bool pressed = _input.Down(PointerButton.Primary) || _input.Down(PointerButton.Secondary);
            // Not in the frame the menu opened: a tap's press and release can arrive together.
            bool outside = pressed && Time.frameCount != _menuFrame
                && !RectTransformUtility.RectangleContainsScreenPoint(Menu, _input.PointerPosition, null);
            if (outside) _isClickSpent = true; // any click off the rows only closes the menu
            if (outside || covered || !column || !_followers.Contains(_menuFor) || IsInDialog())
            {
                CloseMenu();
                return;
            }

            // The row under the pointer is lit (TIG_BUTTON_STATE_MOUSE_INSIDE).
            int row = -1;
            for (int i = 0; i < MenuRows.Length && row < 0; i++)
            {
                if (RectTransformUtility.RectangleContainsScreenPoint((RectTransform)MenuRows[i].transform, _input.PointerPosition, null))
                    row = i;
            }

            if (row != _menuRow) RefreshMenu(row);
        }

        private void LateUpdate()
        {
            // After the interface has heard this frame's release.
            if (!_isClickSpent) return;
            if (!_input.Held(PointerButton.Primary) && !_input.Held(PointerButton.Secondary)) _isClickSpent = false;
        }

        // object_list_followers: everyone in the party but the player, in joining order.
        private void CollectFollowers()
        {
            _followers.Clear();
            Party party = _demo ? _demo.Party : null;
            if (party != null)
            {
                IReadOnlyList<Critter> members = party.Members;
                for (int i = 0; i < members.Count; i++)
                {
                    Critter member = members[i];
                    if (member != null && member.Body && member.Body != _demo.Player) _followers.Add(member);
                }
            }
            // follower_ui_refresh: never scrolled past the last follower.
            SetTop(_top);
        }

        private void SetTop(int index)
        {
            _top = Mathf.Clamp(index, 0, Mathf.Max(0, _followers.Count - SlotCount));
            if (_panelSave != null) _panelSave.FirstFollower = _top;
        }

        // follower_ui_update, one slot.
        private void ShowSlot(int slot, Critter critter)
        {
            GameObject holder = Slots[slot].gameObject;
            // A slot that goes away, or changes hands, under a resting pointer gets no "pointer left".
            if (slot == _hoverSlot && critter != _slotCritter[slot]) ShowInMessageWindow(critter);
            if (critter == null)
            {
                _slotCritter[slot] = null;
                if (slot == _hoverSlot) _hoverSlot = -1;
                if (holder.activeSelf) holder.SetActive(false);
                return;
            }
            if (!holder.activeSelf) holder.SetActive(true);
            if (!_slotArtBound[slot] && _sprites != null)
            {
                UiSpriteBinder.BindAll(holder, _sprites);
                _slotArtBound[slot] = true;
                _slotPoisoned[slot] = false;
                HealthBars[slot].SetNativeSize();
                FatigueBars[slot].SetNativeSize();
            }

            if (_slotCritter[slot] != critter)
            {
                _slotCritter[slot] = critter;
                Sprite portrait = PortraitOf(critter);
                Portraits[slot].sprite = portrait;
                Portraits[slot].enabled = portrait;
            }
            Portraits[slot].color = critter.Body.IsDead ? DeadColor : Color.white;

            int health = HealthPercent(critter);
            bool poisoned = critter.Stats.PoisonLevel > PoisonThreshold;
            if (poisoned != _slotPoisoned[slot] && _sprites != null)
            {
                _slotPoisoned[slot] = poisoned;
                Sprite bar = _sprites.GetInterfaceSprite(poisoned ? PoisonArt : HealthArt);
                if (bar) HealthBars[slot].sprite = bar;
            }
            Fill(HealthBars[slot], health);
            Fill(FatigueBars[slot], FatiguePercent(critter));
            bool low = health < LowHealthPercent;
            if (Tints[slot].enabled != low) Tints[slot].enabled = low;
        }

        // follower_ui_draw: the left part of the art, as many whole pixels as the percentage gives.
        private static void Fill(Image bar, int percent)
        {
            float width = bar.sprite ? bar.sprite.rect.width : 0f;
            float amount = width > 0f ? Mathf.Floor(percent * width / 100f) / width : percent / 100f;
            if (!Mathf.Approximately(bar.fillAmount, amount)) bar.fillAmount = amount;
        }

        private static int HealthPercent(Critter critter)
        {
            CritterStats stats = critter.Stats;
            return stats.MaxHp > 0 ? Mathf.Clamp(100 * stats.Hp / stats.MaxHp, 0, 100) : 0;
        }

        private static int FatiguePercent(Critter critter)
        {
            CritterStats stats = critter.Stats;
            return stats.MaxFatigue > 0 ? Mathf.Clamp(100 * stats.Fatigue / stats.MaxFatigue, 0, 100) : 0;
        }

        // intgame_examine_portrait: the follower's own portrait, else the icon of its kind or its race.
        private Sprite PortraitOf(Critter critter)
        {
            Sprite portrait = _gallery.Find(_gallery.NumberOf(critter));
            if (portrait || _sprites == null) return portrait;
            int flags = critter.Body.CritterFlags;
            int art;
            if ((flags & WorldObject.OcfUndead) != 0) art = UndeadArt;
            else if ((flags & OcfMonster) != 0) art = MonsterArt;
            else if ((flags & WorldObject.OcfAnimal) != 0) art = AnimalArt;
            else if ((flags & WorldObject.OcfMechanical) != 0) art = MechanicalArt;
            else art = RaceArt[Mathf.Clamp((int)critter.Race, 0, RaceArt.Length - 1)];
            return _sprites.GetInterfaceSprite(art);
        }

        // update_toggle_button_visibility + update_scroll_buttons_visibility + follower_ui_resize.
        private void ShowSpecialButtons(bool covered)
        {
            bool any = _followers.Count > 0 && !covered;
            if (ToggleButton.gameObject.activeSelf != any) ToggleButton.gameObject.SetActive(any);
            bool scrolls = any && _shown && _followers.Count > SlotCount;
            if (ScrollUpButton.gameObject.activeSelf != scrolls) ScrollUpButton.gameObject.SetActive(scrolls);
            if (ScrollDownButton.gameObject.activeSelf != scrolls) ScrollDownButton.gameObject.SetActive(scrolls);
            if (!any) return;
            if (FoldArrow)
            {
                if (_toggleArt != (_shown ? 1 : 2))
                {
                    _toggleArt = _shown ? 1 : 2;
                    FoldArrow.localRotation = Quaternion.Euler(0, 0, _shown ? 0f : 180f);
                }
                ScrollUpButton.interactable = _top > 0;
                ScrollDownButton.interactable = _top < _followers.Count - SlotCount;
                return;
            }
            if (_sprites == null) return;

            bool wide = ((RectTransform)transform).rect.width - 800f > WideScreenExtra;
            float lift = wide ? 0f : BottomBarHeight;
            if (!Mathf.Approximately(SpecialButtons.anchoredPosition.y, lift)) SpecialButtons.anchoredPosition = new Vector2(0f, lift);

            SetArt(ToggleButton, ref _toggleArt, _shown ? ArrowDownArt : ArrowUpArt);
            if (!scrolls) return;
            SetArt(ScrollUpButton, ref _scrollUpArt, _top != 0 ? ScrollUpOnArt : ScrollUpOffArt);
            SetArt(ScrollDownButton, ref _scrollDownArt, _top != _followers.Count - SlotCount ? ScrollDownOnArt : ScrollDownOffArt);
        }

        private void SetArt(Button button, ref int shown, int art)
        {
            if (shown == art) return;
            Sprite sprite = _sprites.GetInterfaceSprite(art);
            if (!sprite) return;
            shown = art;
            var image = (Image)button.targetGraphic;
            image.sprite = sprite;
            image.enabled = true;
            // The two "on" scroll arts carry a second, pressed frame; the others have one.
            bool hasPressed = art == ScrollUpOnArt || art == ScrollDownOnArt;
            button.transition = hasPressed ? Selectable.Transition.SpriteSwap : Selectable.Transition.None;
            if (hasPressed) button.spriteState = new SpriteState { pressedSprite = _sprites.GetInterfaceSprite(art, 1) };
        }

        private void Toggle() // follower_ui_toggle
        {
            if (IsInDialog()) return; // the whole panel is inert in a conversation (follower_ui.c:652)
            _shown = !_shown;
            if (_panelSave != null) _panelSave.FollowersFolded = !_shown;
            CloseMenu();
        }

        private void Scroll(int by)
        {
            if (IsInDialog()) return;
            SetTop(_top + by);
            CloseMenu();
        }

        // ── the portrait's buttons and its command menu (follower_ui_message_filter) ────────────────────

        // The primary button: a click on the follower itself (sub_54EA80).
        private void ClickPortrait(int slot)
        {
            Critter critter = _slotCritter[slot];
            if (_isClickSpent || _menuFor != null || critter == null || !critter.Body || IsInDialog() || !_demo) return;
            _demo.ClickOnFollowerPortrait(critter.Body);
        }

        // follower_ui_drop_down_menu_create: beside the slot, its top at the slot's top.
        private void OpenMenu(int slot)
        {
            Critter critter = _slotCritter[slot];
            if (critter == null || !critter.Body || IsInDialog() || !_demo) return;
            _menuFor = critter;
            _menuFrame = Time.frameCount;
            if (!_menuArtBound && _sprites != null)
            {
                UiSpriteBinder.BindAll(Menu.gameObject, _sprites);
                _menuArtBound = true;
            }

            var slotRect = (RectTransform)Slots[slot].transform;
            Menu.anchoredPosition = slotRect.anchoredPosition + (FoldArrow
                ? new Vector2(0f, slotRect.sizeDelta.y) : new Vector2(slotRect.sizeDelta.x, 0f));
            Menu.gameObject.SetActive(true);
            RefreshMenu(-1);
        }

        // follower_ui_drop_down_menu_refresh: the texts, grey where the command is not to be had, and the
        // one under the pointer lit.
        private void RefreshMenu(int highlighted)
        {
            _menuRow = highlighted;
            WorldObject body = _menuFor != null ? _menuFor.Body : null;
            for (int i = 0; i < MenuLabels.Length; i++)
            {
                var command = (FollowerCommand)i;
                MenuLabels[i].text = _orders.Label(command);
                MenuLabels[i].color = !_demo.CanCommandFollower(body, command) ? RowDisabledColor
                    : i == highlighted ? RowHighlightColor : RowColor;
            }
        }

        private void CloseMenu()
        {
            _menuFor = null;
            _menuRow = -1;
            if (Menu.gameObject.activeSelf) Menu.gameObject.SetActive(false);
        }

        // A row let go (follower_ui.c:680): the menu goes away, then the command is carried out.
        private void Choose(FollowerCommand command)
        {
            Critter critter = _menuFor;
            CloseMenu();
            if (critter == null || !critter.Body || !_demo) return;
            WorldObject body = critter.Body;
            switch (command)
            {
                case FollowerCommand.Walk:
                case FollowerCommand.Attack:
                {
                    // Alt, held as the row is chosen, lets Attack take any object.
                    bool alt = _input.KeyHeld(KeyCode.LeftAlt) || _input.KeyHeld(KeyCode.RightAlt);
                    _orders.Aim(body, command, alt);
                    break;
                }
                case FollowerCommand.Inventory:
                    if (_hud && _demo.CanOpenInventoryOf(body)) _hud.OpenMemberInventory(body);
                    break;
                case FollowerCommand.CharacterSheet: // charedit_open(follower, CHAREDIT_MODE_PASSIVE)
                    if (_hud) _hud.OpenSheetOf(critter);
                    break;
                default: // Stay Close, Spread Out, Back Off, Wait: spoken at once
                    _orders.GiveToOne(body, command, null, null);
                    break;
            }
        }

        private bool IsInDialog() => _hud && _hud.IsDialogOpen;

        // follower_ui_message_filter, mouse inside / outside: the follower is described in the message window.
        internal void Hover(int slot, bool inside)
        {
            if (inside && (IsInDialog() || slot == _hoverSlot || _menuFor != null)) return;
            if (!inside && slot != _hoverSlot) return; // left one slot for another: the new one has spoken
            _hoverSlot = inside ? slot : -1;
            ShowInMessageWindow(inside ? _slotCritter[slot] : null);
        }

        private void ShowInMessageWindow(Critter critter)
        {
            WorldObject body = critter?.Body;
            bool describe = _demo && _demo.ExaminePortraitFollower(body);
            if (_hud) _hud.SetPanelRolloverObject(describe ? body : null);
        }
    }

    /// <summary>Tells the panel when the pointer comes onto a builder-made slot and leaves it.</summary>
    public sealed class FollowerSlotHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private FollowerPanel _panel;
        private int _slot;

        public void Bind(FollowerPanel panel, int slot)
        {
            _panel = panel;
            _slot = slot;
        }

        public void OnPointerEnter(PointerEventData data)
        {
            if (_panel) _panel.Hover(_slot, true);
        }

        public void OnPointerExit(PointerEventData data)
        {
            if (_panel) _panel.Hover(_slot, false);
        }
    }
}
