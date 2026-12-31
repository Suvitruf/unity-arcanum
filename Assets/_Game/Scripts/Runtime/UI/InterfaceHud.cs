using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Dialog;
using Arcanum.Formats.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The persistent main interface HUD — Arcanum's top + bottom bars (from <c>art/interface/intrface</c>,
    /// transparent in the middle for the game view). A conversation is NOT a popup: what the NPC says
    /// floats over its head and the replies are listed over the world view (the engine's <c>tc.c</c>
    /// panel); the central "rotwin" message area carries the typed messages, their history and the
    /// rollover (<see cref="HudMessageWindow"/>, <see cref="HudMessageLog"/>).
    /// While a conversation is open the interface takes nothing but the replies.
    /// </summary>
    public sealed class InterfaceHud : MonoBehaviour
    {
        [SerializeField] private GameObject _dialogRoot;        // shown only during a conversation
        [SerializeField] private GameObject SpeechPanel;
        [SerializeField] private TMP_Text SpeechText;
        private readonly TextEditBuffer _speech = new TextEditBuffer(125);
        private bool _speechOpen;
        private int _speechOpenedFrame;
        private float _nextWeaponCheck;
        [SerializeField] private HudButton ItemSpells;
        [SerializeField] private SpellTray _spellTray; // the spells tab over the rotwin (engine intgame spells tray)
        [SerializeField] private SkillTray SkillBar;   // the skills tab over the rotwin (engine skill_ui.c)
        [Tooltip("The \"how many\" tab of the rotating window: asked when a stack of gold or ammunition is split.")]
        [SerializeField] private QuantityTray QuantityBar;
        [SerializeField] private RestMenu RestPanel;            // the sleep / wait menu under the clock
        [SerializeField] private RectTransform _dialogOptions;  // the response list container
        [SerializeField] private Button _optionTemplate;        // inactive; cloned per response

        [SerializeField] private HudVial HealthVial;
        [SerializeField] private HudVial FatigueVial;
        [SerializeField] private ExperienceGaugeBar ExperienceGauge;
        [SerializeField] private bool ShowMaximums;
        [SerializeField] private TMP_Text _healthText;
        [SerializeField] private TMP_Text _fatigueText;
        [SerializeField] private TMP_Text _moneyText;
        [Tooltip("The fate points left, two digits (engine INTGAME_COUNTER_FATE at {190,17,24,12}).")]
        [SerializeField] private TMP_Text FateText;
        private int _shownFatePoints = -1;
        private int? _shownHealth, _shownFatigue, _shownMoney;
        private int _maxHealth, _maxFatigue;
        [Tooltip("The message window of the bottom bar: typed messages, plain strings and the rollover.")]
        [SerializeField] private HudMessageWindow MessagePanel;
        [SerializeField] private TouchActionMenu _actionMenu;   // the buttons a tap brings up over a thing (touch screens)
        [Tooltip("The interface art of the font for what is said over the heads; 0 for the project's own font.")]
        [SerializeField] private int SpeechFontArt;

        [Inject] private UiSpriteProvider _sprites;
        [Inject] private WindowsManager _windows; // for opening pop-up windows (inventory, …)
        [Inject] private Character.LocalPlayer _localPlayer; // for the player's IQ in dialog gates
        [Inject] private Character.GameState _gameState;     // global flags for dialog test/effect
        [Inject] private World.ArcanumSectorDemo _demo;      // for dialog 'jo' recruit → party + follow AI
        [Inject] private World.GameTexts _texts;
        [Inject] private World.FollowerOrders _orders;
        [Inject] private GameEvents _events;                 // the sounds of the message kinds
        [Inject] private Controls.GameInput _input;
        [Inject] private Controls.InputMap _keys;
        [Inject] private World.Crafting _crafting;

        private DialogConversation _convo;
        private Character.NpcCharacter _dialogNpc; // the NPC being talked to (to mark `Met` on close)
        private FloatingText _npcBubble;           // the speaker's line, floating over their head (engine tb_add)

        private System.Action<int> _dialogEnded;   // SAP_DIALOG script hand-off, invoked with EndScriptLine
        private readonly List<GameObject> _spawned = new List<GameObject>();

        // A real conversation is open (drives IsUiOpen / movement blocking). A transient PRINT_LINE
        // message reuses the same rotwin panel but has no _convo, so it must NOT count as "dialog open".
        public bool IsDialogOpen => _convo != null;

        /// <summary>The font for what is said over the heads, or null for the project's own.</summary>
        internal UiFont SpeechFont => SpeechFontArt > 0 ? _sprites?.GetTextFont(SpeechFontArt) : null;

        /// <summary>The buttons a tap brought up over a thing are showing, and the game stands still.</summary>
        public bool IsActionMenuOpen => _actionMenu && _actionMenu.IsOpen;

        /// <summary>The menu of a tapped thing (<see cref="TouchActionMenu"/>), for probes.</summary>
        public TouchActionMenu ActionMenu => _actionMenu;

        /// <summary>Offers what can be done with a thing as buttons over a point of the screen. False
        /// when this interface has no such menu.</summary>
        public bool OfferActions(Vector2 screenPoint, string title, IReadOnlyList<TouchAction> actions)
            => _actionMenu && !IsDialogOpen && _actionMenu.Open(screenPoint, title, actions);

        private readonly HudMessageLog _messages = new HudMessageLog();
        private HudButton _logbookButton; // the primary logbook button (the one with a highlighted art)
        private bool _isLogbookLit;
        private HudButton _mapButton;     // one slot for the engine's two map buttons: town map, world map
        private HudButton _characterButton, _inventoryButton;
        private World.WorldObject _packOwner; // whose inventory the signature below was taken from
        private int _packSignature;
        private World.WorldObject _worldRollover, _panelRollover; // what the pointer is on: in the world, in the interface

        private void Start()
        {
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites); // fill the intrface background
            if (_dialogRoot != null) _dialogRoot.SetActive(false);
            if (RestPanel) RestPanel.Hide();
            if (MessagePanel)
            {
                MessagePanel.Bind(_sprites);
                MessagePanel.OlderClicked += ShowOlderMessage;
                MessagePanel.NewerClicked += ShowNewerMessage;
            }

            foreach (HudButton button in GetComponentsInChildren<HudButton>(true))
            {
                if (button.Action == HudAction.Logbook && button.CanHighlight) _logbookButton = button;
                if (button.Action == HudAction.Map) _mapButton = button;
                if (button.Action == HudAction.Character && button.CanHighlight) _characterButton = button;
                if (button.Action == HudAction.Inventory && button.CanHighlight) _inventoryButton = button;
            }
        }

        // intgame.c: the slot at {78, 2} shows UI_PRIMARY_BUTTON_TOWNMAP (art 193, lit 558 — which nothing
        // ever lights) or UI_PRIMARY_BUTTON_WORLDMAP (art 194, lit 195).
        private const int TownMapButtonArt = 193, TownMapButtonLitArt = 558;
        private const int WorldMapButtonArt = 194, WorldMapButtonLitArt = 195;

        // The map button (wmap_ui_notify_sector_changed, wmap_ui.c:4006-4018; intgame.c:7917-7990): the
        // town face while the party's sector belongs to a town map, the world face otherwise. Learning a
        // new area lights the WORLD face (area.c:433) — not while a map is up, and learned in a town it
        // shows once the party is out of it; opening a map puts the light out (wmap_ui.c:1260).
        private void RefreshMapButton()
        {
            if (!_mapButton || !_demo) return;
            Character.CharacterStory story = _localPlayer != null && _localPlayer.Character != null
                ? _localPlayer.Character.Story : null;
            bool mapUp = _windows != null && (_windows.IsWindowOpen<WorldMapWindow>() || _windows.IsWindowOpen<LocalMapWindow>());
            if (mapUp && story != null) story.MapButtonLit = false;
            bool town = _demo.CurrentTownMap != Formats.World.TownMapTable.None;
            _mapButton.SetFace(town ? TownMapButtonArt : WorldMapButtonArt, town ? TownMapButtonLitArt : WorldMapButtonLitArt);
            _mapButton.SetHighlighted(!town && story != null && story.MapButtonLit);
        }

        // The logbook button wears its highlighted art while the logbook holds something new (intgame.c
        // intgame_toggle_primary_button). The engine never lights it while the logbook is open, and opening
        // the logbook puts it out (logbook_ui.c:646).
        private void RefreshLogbookHighlight()
        {
            Character.CharacterStory story = _localPlayer != null && _localPlayer.Character != null
                ? _localPlayer.Character.Story : null;
            bool unread = story != null && story.LogbookUnread;
            if (unread && _windows != null && _windows.IsWindowOpen<LogbookWindow>())
            {
                story.LogbookUnread = false;
                unread = false;
            }

            if (unread == _isLogbookLit) return;
            _isLogbookLit = unread;
            if (_logbookButton) _logbookButton.SetHighlighted(unread);
        }

        // The character button is lit by a level gained (level.c:527) and put out by the sheet
        // (charedit_ui.c:1178); the inventory button is lit by an item entering or leaving the player's
        // inventory (item.c:3764, 4383) and put out by the inventory (inven_ui.c:1079). As with the
        // logbook, neither lights while its window is open (intgame_toggle_primary_button).
        private void RefreshCharacterAndInventoryHighlights()
        {
            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (pc == null) return;
            Character.CharacterStory story = pc.Story;
            if (story.CharacterButtonLit && _windows != null && _windows.IsWindowOpen<CharacterSheetWindow>())
                story.CharacterButtonLit = false;
            if (_characterButton) _characterButton.SetHighlighted(story.CharacterButtonLit);

            // The inventory is a plain list that many systems change, so what is watched is its
            // membership: how many items, and which. A stack that only changes its count is the same
            // item, as in the engine.
            World.WorldObject body = pc.Body;
            int signature = 0;
            if (body && body.Inventory != null)
            {
                signature = body.Inventory.Count;
                for (int i = 0; i < body.Inventory.Count; i++)
                {
                    World.WorldObject item = body.Inventory[i];
                    if (!ReferenceEquals(item, null)) signature = unchecked(signature + item.GetInstanceID() * 486187739);
                }
            }

            bool changed = ReferenceEquals(body, _packOwner) && signature != _packSignature;
            _packOwner = body; // another body (a load, a new game) only sets the starting point
            _packSignature = signature;
            bool inventoryUp = _windows != null && _windows.IsWindowOpen<InventoryWindow>();
            if (inventoryUp) story.InventoryButtonLit = false;
            else if (changed) story.InventoryButtonLit = true;
            if (_inventoryButton) _inventoryButton.SetHighlighted(story.InventoryButtonLit);
        }

        private static readonly (Controls.GameAction key, World.FollowerOrder order)[] GroupOrderKeys =
        {
            (Controls.GameAction.OrderWalk, World.FollowerOrder.Walk),
            (Controls.GameAction.OrderAttack, World.FollowerOrder.Attack),
            (Controls.GameAction.OrderStayClose, World.FollowerOrder.StayClose),
            (Controls.GameAction.OrderSpreadOut, World.FollowerOrder.SpreadOut),
            (Controls.GameAction.OrderBackOff, World.FollowerOrder.BackOff),
            (Controls.GameAction.OrderFollow, World.FollowerOrder.Follow),
        };

        // The engine's group orders (intgame.c:2810, F1–F6 by default): the tile under the cursor is where
        // Walk sends the followers, the object under it — in the world or a follower's portrait — is
        // whom Attack sets them on. Gameplay layer: mute under a window, a dialog, a cutscene.
        private void PollGroupOrders()
        {
            if (!_demo) return;
            foreach ((Controls.GameAction key, World.FollowerOrder order) in GroupOrderKeys)
                if (_keys.Down(key))
                    _orders.GiveToAll(order, _demo.TileUnderPointer(), _panelRollover ? _panelRollover : _worldRollover);
        }

        // The replies' keys: 1–9 on the main row and on the keypad pick the reply of that number. Not in
        // retail, where a reply is picked with the mouse alone (tc.c, 0x4C9A63: any message that is not a
        // mouse message is refused) — documentation_unity/gameplay-options.md. Five replies at most are ever listed.
        private static readonly KeyCode[] ReplyKeys =
        {
            KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.Alpha5,
            KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.Alpha8, KeyCode.Alpha9,
        };

        private static readonly KeyCode[] ReplyPadKeys =
        {
            KeyCode.Keypad1, KeyCode.Keypad2, KeyCode.Keypad3, KeyCode.Keypad4, KeyCode.Keypad5,
            KeyCode.Keypad6, KeyCode.Keypad7, KeyCode.Keypad8, KeyCode.Keypad9,
        };

        /// <summary>The frame in which a digit picked a reply. The key is taken as it comes up, like the
        /// hotkey bar's digits, and the pick may close the conversation in that very frame — the hotkey
        /// bar must not take the same key for one of its slots.</summary>
        public static int ReplyKeyFrame { get; private set; } = -1;

        private void PollReplyKeys()
        {
            if (_convo == null || _picking) return;
            // Only while the conversation itself is on top: not under the menu Esc opens over it.
            if (_keys.IsCapturing || _keys.TopContext != Controls.InputContext.Dialog) return;
            for (int i = 0; i < ReplyKeys.Length; i++)
            {
                if (!_input.KeyUp(ReplyKeys[i]) && !_input.KeyUp(ReplyPadKeys[i])) continue;
                ReplyKeyFrame = Time.frameCount;
                PickDialogOption(i); // a number with no reply behind it does nothing
                return;
            }
        }

        private void OpenSpeech()
        {
            if (!SpeechPanel || _speechOpen || (QuantityBar && QuantityBar.OwnsInput)) return;
            if (SkillBar && SkillBar.IsOpen) SkillBar.Show(false);
            if (_spellTray && _spellTray.gameObject.activeSelf) _spellTray.Toggle();
            _speech.Focus("");
            SpeechText.text = " *";
            SpeechPanel.SetActive(true);
            _speechOpen = true;
            _speechOpenedFrame = Time.frameCount;
            _keys.PushContext(Controls.InputContext.Broadcast);
        }

        private void CloseSpeech()
        {
            if (!_speechOpen) return;
            _speechOpen = false;
            _keys.PopContext(Controls.InputContext.Broadcast);
            if (SpeechPanel) SpeechPanel.SetActive(false);
        }

        private void OnDisable() => CloseSpeech();

        // InputMap outlives the scene: whoever dies or loads in a conversation would keep its layer over all keys.
        private void OnDestroy()
        {
            if (_dialogContextPushed) _keys.PopContext(Controls.InputContext.Dialog);
            _dialogContextPushed = false;
        }

        // Keep the text context through Update so the closing key cannot also pass a turn or open the menu.
        private void LateUpdate()
        {
            if (!_speechOpen || _speechOpenedFrame == Time.frameCount) return;
            if (!_demo || _demo.IsChangingMap || _demo.AtTitle || IsOthersTurn || IsDialogOpen)
            {
                CloseSpeech();
                return;
            }
            if (_keys.TopContext != Controls.InputContext.Broadcast) return;
            if (_input.KeyDown(KeyCode.Escape))
            {
                CloseSpeech();
                return;
            }

            bool changed = false;
            foreach (char ch in _input.Text) changed |= _speech.Type(ch);
            Edit(KeyCode.Backspace, TextEditKey.Backspace);
            Edit(KeyCode.Delete, TextEditKey.Delete);
            Edit(KeyCode.Home, TextEditKey.Home);
            Edit(KeyCode.LeftArrow, TextEditKey.Left);
            Edit(KeyCode.RightArrow, TextEditKey.Right);
            Edit(KeyCode.UpArrow, TextEditKey.PageLeft);
            Edit(KeyCode.DownArrow, TextEditKey.PageRight);
            Edit(KeyCode.Insert, TextEditKey.Insert);
            if (changed) SpeechText.text = _speech.Text + " *";
            if (_input.KeyDown(KeyCode.Return) || _input.KeyDown(KeyCode.KeypadEnter))
            {
                _orders.Broadcast(_speech.Text, _demo.TileUnderPointer(), _panelRollover ? _panelRollover : _worldRollover);
                CloseSpeech();
            }

            void Edit(KeyCode key, TextEditKey operation)
            {
                if (!_input.KeyDownOrRepeat(key)) return;
                _speech.Press(operation);
                changed = true;
            }
        }

        private void Update()
        {
            if (_demo && (_demo.AtTitle || _demo.IsCreatingCharacter)) return;
            RefreshLogbookHighlight();
            RefreshMapButton();
            RefreshCharacterAndInventoryHighlights();
            RefreshMessageTab();
            if (ItemSpells && _demo && Time.unscaledTime >= _nextWeaponCheck)
            {
                _nextWeaponCheck = Time.unscaledTime + 0.2f;
                bool hasWeapon = _demo.SpellWeapon;
                if (ItemSpells.gameObject.activeSelf != hasWeapon) ItemSpells.gameObject.SetActive(hasWeapon);
            }
            if (IsDialogOpen && _dialogNpc != null && (!_dialogNpc.Body || _dialogNpc.Body.Off)) HideDialog();
            PollReplyKeys();
            // Window hotkeys (alongside the HUD buttons) — Gameplay layer, so they do not fire over a
            // menu, a dialog or a cutscene (documentation_unity/controls.md). The keys of the big windows act under a big
            // window as well, as in the engine, where the interface's handler gets every key the window
            // on top does not take (intgame.c:2518-2550): the window's own key shuts it, another's opens
            // that one in its place.
            bool underBigWindow = _keys.TopContext == Controls.InputContext.WindowModal && BigWindows.IsOnTop(_windows);
            bool Pressed(Controls.GameAction action)
                => _keys.Down(action) || (underBigWindow && _keys.Down(action, Controls.InputContext.WindowModal));
            RefreshRestMenu(); // the world closes it on waking
            // While somebody else has the turn the interface takes no key at all (retail
            // 0x54B647-0x54B69F; the engine's Space there belongs to the combat keys).
            if (!IsOthersTurn)
            {
                if (_demo && !_demo.IsUiOpen && _keys.BroadcastPressed(_demo.Combat.TurnBasedActive)) OpenSpeech();
                PollGroupOrders();
                if (Pressed(Controls.GameAction.Rest)) Rest(); // the engine's S
                RefreshRestMenu();
                if (Pressed(Controls.GameAction.OpenMap)) OpenMap();
                if (Pressed(Controls.GameAction.OpenLogbook)) OpenLogbook();
                if (Pressed(Controls.GameAction.OpenCrafting)) OpenCrafting(); // intgame.c:2543
                if (Pressed(Controls.GameAction.OpenCharSheet)) OpenCharacter();
                if (_keys.Down(Controls.GameAction.OpenSpellbook)) ToggleSpells(); // intgame.c:2502 (the engine's key is M)
                if (_keys.Down(Controls.GameAction.OpenSkills)) ToggleSkills();    // intgame.c:2497, the engine's K
                if (_keys.Down(Controls.GameAction.OpenFate)) OpenFate();          // retail 0x54C67B
                if (Pressed(Controls.GameAction.OpenInventory)) OpenInventory();   // retail 0x54C68C
            }

            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (pc == null) return;

            Character.CritterStats s = pc.Stats;
            if (HealthVial)
            {
                HealthVial.SetLevel(s.Hp, s.MaxHp);
                HealthVial.SetPoisoned(s.PoisonLevel > 0, _sprites);
            }
            if (FatigueVial) FatigueVial.SetLevel(s.Fatigue, s.MaxFatigue);
            if (ExperienceGauge && _demo) ExperienceGauge.SetProgress(_demo.ExperienceProgressPermille(pc));
            ShowVital(_healthText, s.Hp, s.MaxHp, ref _shownHealth, ref _maxHealth);
            ShowVital(_fatigueText, s.Fatigue, s.MaxFatigue, ref _shownFatigue, ref _maxFatigue);
            ShowValue(_moneyText, pc.Gold, ref _shownMoney);
            if (FateText && pc.Story.FatePoints != _shownFatePoints)
            {
                _shownFatePoints = pc.Story.FatePoints;
                FateText.text = _shownFatePoints.ToString("00");
            }
        }

        private void ShowVital(TMP_Text label, int value, int maximum, ref int? shown, ref int shownMax)
        {
            if (!ShowMaximums)
            {
                ShowValue(label, value, ref shown);
                return;
            }
            if (!label || (shown == value && shownMax == maximum)) return;
            shown = value;
            shownMax = maximum;
            label.SetText("{0}/{1}", value, maximum);
        }

        private static void ShowValue(TMP_Text label, int value, ref int? shown)
        {
            if (value == shown || !label) return;
            shown = value;
            label.text = value.ToString();
        }

        /// <summary>What the message window shows now while it is the rollover's.</summary>
        public string RolloverText => _isRolloverShown && MessagePanel ? MessagePanel.ShownText : "";

        /// <summary>The last thing the message window was given — a message (drawn or held back), a plain
        /// string or a description.</summary>
        public string LastMessage { get; private set; } = "";

        /// <summary>What the message window shows now, rows joined by line breaks — for tooling.</summary>
        public string MessageWindowText => MessagePanel ? MessagePanel.ShownText : "";

        /// <summary>The kept messages (engine <c>intgame_message_history</c>) — for tooling and tests.</summary>
        public HudMessageLog Messages => _messages;

        private bool _isRolloverShown;

        // The message window is the rotating window's own tab: the spells, the skills and the "how
        // many" tab stand in front of it (intgame_iso_window_type != ROTWIN_TYPE_MSG).
        private bool IsMessageTabUp => !_speechOpen && !(_spellTray && _spellTray.gameObject.activeSelf) && !(SkillBar && SkillBar.IsOpen)
            && !(QuantityBar && QuantityBar.IsOpen);

        /// <summary>Gives the message window a message (engine <c>intgame_message_window_display_msg</c>
        /// → <c>sub_552770</c>, 0x552770). A hint — feedback, a skill, a spell, a college, a discipline,
        /// a degree, a stat — is drawn only when no kept message came in the last three seconds and the
        /// message tab is up, and is not remembered. Every other kind is kept: it goes into the
        /// ten-entry history, brings the message tab forward, is drawn and sounds; an exclamation or a
        /// question equal to the newest entry is not stored twice. Nothing is wiped by time. Returns
        /// whether the message was drawn.</summary>
        public bool ShowMessage(HudMessage message)
        {
            if (message == null || !MessagePanel) return false;
            LastMessage = message.Text ?? "";
            float now = Time.realtimeSinceStartup;
            if (HudMessageLog.IsHint(message.Kind))
            {
                if (!_messages.AllowsHint(now) || !IsMessageTabUp) return false;
                _isRolloverShown = false;
                MessagePanel.Draw(message);
                return true;
            }

            HudMessage shown = _messages.Keep(message, now);
            DrawKept(shown, true);
            return true;
        }

        /// <summary>A plain message of a kind: its first line, when a line break ends it, is the header.</summary>
        public bool ShowMessage(UiMessageKind kind, string text)
            => !string.IsNullOrEmpty(text) && ShowMessage(HudMessage.Plain(kind, text));

        /// <summary>A plain string, centred, not remembered (engine
        /// <c>intgame_message_window_display_str</c>): a note of the map, the name of a place.</summary>
        public bool ShowText(string text)
        {
            if (string.IsNullOrEmpty(text) || !MessagePanel) return false;
            LastMessage = text;
            _isRolloverShown = false;
            MessagePanel.DrawCentered(text);
            return true;
        }

        /// <summary>Wipes the message window (engine <c>intgame_message_window_clear</c>: the pointer
        /// left what it was describing). Nothing happens while another tab stands in front of it.</summary>
        public void ClearMessage()
        {
            if (!MessagePanel || !IsMessageTabUp) return;
            _isRolloverShown = false;
            MessagePanel.Clear();
        }

        // intgame_message_refresh (0x552960): the message tab comes forward, the entry is drawn, and a
        // new arrival sounds by its kind (intgame.c:5571-5636) — a step through the history does not.
        internal void ShowInventoryRating(HudMessage message, bool pressed)
        {
            if (pressed || IsMessageTabUp) DrawKept(message, false);
            else ShowMessage(UiMessageKind.Feedback, message.Header);
        }

        private void DrawKept(HudMessage message, bool isNew)
        {
            if (message == null || !MessagePanel) return;
            if (_spellTray && _spellTray.gameObject.activeSelf) _spellTray.Toggle();
            if (SkillBar && SkillBar.IsOpen) SkillBar.Show(false);
            _wasMessageTabUp = true; // the tab came forward FOR this message: it is not wiped
            _isRolloverShown = false;
            MessagePanel.Draw(message);
            if (!isNew || _events == null) return;
            switch (message.Kind)
            {
                case UiMessageKind.Level: _events.Ui.Raise(UiSound.LevelUp); break;
                case UiMessageKind.Poison: _events.Ui.Raise(UiSound.Poisoned); break;
                case UiMessageKind.Curse: _events.Ui.Raise(UiSound.Cursed); break;
                case UiMessageKind.Bless: _events.Ui.Raise(UiSound.Bless); break;
                case UiMessageKind.Exclamation: _events.Ui.Raise(UiSound.Exclamation); break;
            }
        }

        /// <summary>The half of the message window under the pointer (1 upper, 2 lower, 0 neither).</summary>
        public int MessageHalfUnderPointer => MessagePanel && MessagePanel.isActiveAndEnabled ? MessagePanel.HalfUnderPointer : 0;

        /// <summary>The click on the upper half of the message window. The two halves
        /// (intgame.c:300-304, :2049-2066) step back and forward through the kept messages; either
        /// brings the entry the window is on back after a rollover wiped it.</summary>
        public void ShowOlderMessage()
        {
            if (TakesInput || IsDialogOpen) ShowKept(_messages.ScrollUp());
        }

        /// <summary>The click on the lower half of the message window.</summary>
        public void ShowNewerMessage()
        {
            if (TakesInput || IsDialogOpen) ShowKept(_messages.ScrollDown());
        }

        // intgame_message_refresh(false): with nothing kept yet the window is only redrawn blank,
        // which wipes a description or a hint that was up.
        private void ShowKept(HudMessage message)
        {
            if (message != null) DrawKept(message, false);
            else if (MessagePanel && IsMessageTabUp)
            {
                _isRolloverShown = false;
                MessagePanel.Clear();
            }
        }

        private bool _wasMessageTabUp = true;

        // Every time the message tab comes back in front it is drawn blank (iso_interface_window_swap,
        // intgame.c:5190): what was on it before a tray covered it is gone.
        private void RefreshMessageTab()
        {
            bool isUp = IsMessageTabUp;
            if (isUp && !_wasMessageTabUp && MessagePanel)
            {
                _isRolloverShown = false;
                MessagePanel.Clear();
            }

            _wasMessageTabUp = isUp;
        }

        /// <summary>A new or a loaded game: the message window and its history start empty.</summary>
        public void ResetMessages()
        {
            CloseSpeech();
            _messages.Clear();
            _isRolloverShown = false;
            if (MessagePanel) MessagePanel.Clear();
        }

        // intgame.mes 1000-1009: the names of the interface's buttons (intgame.c:2246-2294).
        private static int ButtonRolloverLine(HudAction action) => action switch
        {
            HudAction.Spells => 1000,
            HudAction.Skills => 1001,
            HudAction.ToggleCombat => 1002,
            HudAction.Schematics => 1003,
            HudAction.Logbook => 1004,
            HudAction.Character => 1005,
            HudAction.Inventory => 1006,
            HudAction.Map => 1007,
            HudAction.Fate => 1008,
            HudAction.Rest => 1009,
            _ => -1,
        };

        /// <summary>The pointer is on a button of the interface: its name, as a hint (the engine sends
        /// it when the pointer comes to rest, intgame.c:1882-1890).</summary>
        public void ShowButtonRollover(HudAction action)
        {
            int line = ButtonRolloverLine(action);
            // Neither in a conversation nor on another's turn: the interface's filter returns before
            // it comes to the pointer (intgame.c:1848-1876).
            if (line < 0 || !_demo || !TakesInput) return;
            ShowMessage(UiMessageKind.Feedback, _texts.Interface(line));
        }

        /// <summary>The pointer left the button: the window is wiped (intgame.c:2617-2630) — in a
        /// conversation too, the leaving being handled before the dialog's filter (:1802-1805).</summary>
        public void ClearButtonRollover() => ClearMessage();

        /// <summary>It is somebody else's turn in turn-based combat: the interface takes no key and no
        /// button (engine <c>intgame_process_event</c>, retail 0x54B647-0x54B69F).</summary>
        public bool IsOthersTurn => _demo && _demo.IsOthersTurn;

        /// <summary>The interface's own keys and buttons act: not in a conversation, not on another's turn.</summary>
        public bool TakesInput => (!_demo || (!_demo.AtTitle && !_demo.IsCreatingCharacter)) && !IsDialogOpen && !IsOthersTurn;

        public void ShowDialog(DialogScript script, World.WorldObject npc, int startLine = 1,
            GeneratedDialogText generated = null, System.Action<int> onEnded = null)
        {
            Character.PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;

            CloseSpeech();
            // Build the conversation's game-state context: the local PC, an NPC critter, and global flags, so
            // the .dlg test/effect codes read and mutate real state.
            IDialogContext ctx = null;
            if (pc != null && npc != null)
            {
                // Use the NPC's persistent character so reaction + local dialog flags survive across conversations.
                _dialogNpc = npc.EnsureCritter() as Character.NpcCharacter;
                if (_dialogNpc != null)
                    ctx = new Character.DialogContextAdapter(pc, _dialogNpc, _gameState, _demo, generated); // demo = IDialogHost
            }

            _convo = new DialogConversation(script, startLine, ctx: ctx);
            _dialogEnded = onEnded; // hands control back to the NPC's SAP_DIALOG script on end
            // dialog_ui_start_dialog (dialog_ui.c:164): an NPC that only has a last word — it is hostile,
            // or its greeting refuses the talk — says it over its head and no conversation opens.
            if (_convo.Ended)
            {
                HideDialog();
                return;
            }

            if (_dialogRoot != null) _dialogRoot.SetActive(true);
            // While a conversation is on the interface takes nothing but the replies: with the dialog
            // open the engine's filter consumes every key and click except the key-up of Esc and O
            // (retail 0x54B5D0, 0x5680A0) — no window keys, no HUD buttons, no hotkey digits, no orders.
            if (!_dialogContextPushed)
            {
                _keys.PushContext(Controls.InputContext.Dialog);
                _dialogContextPushed = true;
            }

            RefreshDialog();
        }

        private bool _dialogContextPushed;

        /// <summary>Show the hovered object's type-specific info in the rotwin block (engine
        /// intgame_examine_object). Null object clears it.</summary>
        public void SetRolloverObject(World.WorldObject obj)
        {
            _worldRollover = obj;
            if (!_panelRollover) ShowRolloverObject(obj);
        }

        /// <summary>The same block for an object the pointer is on in the interface itself (a follower's
        /// portrait). It wins over the world's object, which is shown again once this one is cleared —
        /// the world hover reports "nothing" the moment the pointer comes onto the interface, and would
        /// otherwise wipe the description it has just been given. An object whose examine script wants no
        /// description leaves the window as it is, with the line the script has printed there.</summary>
        public void SetPanelRolloverObject(World.WorldObject obj, bool isDescribed = true)
        {
            _panelRollover = obj;
            if (obj && !isDescribed) return;
            ShowRolloverObject(obj ? obj : _worldRollover);
        }

        internal void ShowDialogSpeaker(World.WorldObject speaker)
        {
            if (!_demo || !speaker || !MessagePanel) return;
            RefreshMessageTab();
            LastMessage = _demo.BuildRollover(speaker);
            _isRolloverShown = true;
            MessagePanel.DrawCentered(LastMessage, _demo.AlignmentArt(speaker));
        }

        /// <summary>The description of an object; an item has its own block of rows (<see cref="World.ItemExamine"/>).</summary>
        internal void ShowRolloverObject(World.WorldObject obj)
        {
            if (obj && _demo && World.Interaction.IsItemType(obj.Type)) SetRollover(_demo.DescribeItem(obj));
            else SetRollover(obj ? _demo?.BuildRollover(obj) : null, obj && _demo ? _demo.AlignmentArt(obj) : 0);
        }

        /// <summary>The block of an item in the window's place, under the rules of any other description; null wipes it.</summary>
        public void SetRollover(HudMessage item)
        {
            if (!MessagePanel || IsDialogOpen || !IsMessageTabUp) return;
            _isRolloverShown = item != null;
            MessagePanel.Draw(item);
            if (item != null) LastMessage = MessagePanel.ShownText;
        }

        /// <summary>The description of what the pointer is on, in the message window's place; null
        /// wipes the window. It draws over whatever is there — a kept message comes back with a click
        /// on the window — and nothing is shown while a conversation has the pointer, or while another
        /// tab stands in front.</summary>
        public void SetRollover(string text, int art = 0)
        {
            if (!MessagePanel || IsDialogOpen || !IsMessageTabUp) return;
            if (string.IsNullOrEmpty(text))
            {
                _isRolloverShown = false;
                MessagePanel.Clear();
                return;
            }

            _isRolloverShown = true;
            LastMessage = text;
            MessagePanel.DrawCentered(text, art);
        }

        private void ShowNpcBubble(string text)
        {
            ClearNpcBubble();
            World.WorldObject body = _dialogNpc?.Body;
            if (!body || !_demo) return;
            _demo.TurnToPlayer(body);
            _npcBubble = _demo.SayOverHead(body, text, Color.white, permanent: true);
        }

        // dialog_ui_npc_say: what the NPC says now is heard as well as read, if it was recorded.
        private void SpeakReply(DialogConversation convo, World.WorldObject speaker)
        {
            if (speaker && !convo.Speech.IsNone) _events?.Speech.RaiseSpoken(convo.Speech, convo.PcIsMale);
        }

        private void ClearNpcBubble()
        {
            if (_npcBubble) _npcBubble.Dismiss();
            _npcBubble = null;
        }


        public void HideDialog()
        {
            // A reply is being carried out: whatever its effects set off in the world (a dying script, an
            // item's transfer script that starts a fight) may ask for the talk to be closed, but the
            // pick is finished first and closes it itself, with its own end — as the engine's
            // dialog_ui_process_option still acts on the end reason after such a close (0x567E30).
            if (_picking)
            {
                _closedWhilePicking = true;
                return;
            }

            World.WorldObject npcBody = _dialogNpc != null ? _dialogNpc.Body : null;
            // The NPC's last word (end reason 4) outlives the conversation, and so does the line that was
            // up when the talk was cut short from outside (dialog_ui_end_dialog: tb_expire_in(npc,
            // TB_EXPIRE_DEFAULT)). After an ordinary pick nothing is left: the pick removed the line.
            string lingering = _convo != null && ((!_convo.Ended && _npcBubble && _npcBubble.isActiveAndEnabled) || _convo.FinalSay) ? _convo.NpcText : null;
            bool isSpeakerDescribed = false;
            if (_dialogContextPushed)
            {
                _keys.PopContext(Controls.InputContext.Dialog);
                _dialogContextPushed = false;
                isSpeakerDescribed = _isRolloverShown;
            }

            // dialog_ui_npc_say turns the one who has the last word to the player (dialog_ui.c:433).
            if (_demo && npcBody && _convo != null && _convo.FinalSay) _demo.TurnToPlayer(npcBody);
            ClearNpcBubble();
            if (_demo && npcBody && !npcBody.Off && (npcBody.ObjectFlags & 1u) == 0 && !string.IsNullOrWhiteSpace(lingering)) _demo.FloatSpokenLine(npcBody, lingering);
            // A talk cut short from outside leaves its line up and does not begin the voice again.
            if (_convo != null && _convo.FinalSay) SpeakReply(_convo, npcBody);
            if (_dialogNpc != null) { _dialogNpc.Met = true; _dialogNpc = null; } // `me` gate: met-before next time
            int endScriptLine = _convo?.EndScriptLine ?? -1;
            DialogPostAction postAction = _convo?.PostAction ?? DialogPostAction.None;
            string closingReply = _convo?.ClosingReply?.Text;
            System.Action<int> ended = _dialogEnded;
            _convo = null;
            _dialogEnded = null;
            ClearOptions();
            if (_dialogRoot != null) _dialogRoot.SetActive(false);
            // The description of the speaker gives way to that of the thing under the pointer.
            if (isSpeakerDescribed) ShowRolloverObject(_panelRollover ? _panelRollover : _worldRollover);
            // Engine dialog_ui_execute_script: an ended conversation resumes the NPC's SAP_DIALOG script
            // (response 0 → after the opening SAT_DIALOG; negative → that line). Invoked AFTER teardown so a
            // script that re-opens dialog gets a clean state.
            ended?.Invoke(endScriptLine);
            if (postAction != DialogPostAction.None) RunPostAction(postAction, closingReply, npcBody);
        }

        // A ce/su/ii/ri service order or the `l:` world map (engine dialog_ui_process_option, field_17E8
        // 5–9): the conversation is over and the matching screen opens. The engine prepares the NPC's
        // "as you wish" line for these but never says it — the screen simply replaces the dialog.
        private void RunPostAction(DialogPostAction action, string reply, World.WorldObject npcBody)
        {
            switch (action)
            {
                case DialogPostAction.Schematics: // engine schematic_ui_toggle(npc, pc), dialog_ui.c:334-339
                {
                    // Whoever is spoken to: the engine asks for no leader here.
                    World.WorldObject pcBody = _localPlayer != null && _localPlayer.Character != null
                        ? _localPlayer.Character.Body : null;
                    if (npcBody && pcBody) _crafting.ToggleBook(npcBody, pcBody);
                    break;
                }
                case DialogPostAction.WorldMap: // the `l:` option — engine wmap_ui_open()
                    WorldMapWindow.OpenMap(_windows, _demo);
                    break;
                case DialogPostAction.CharacterSheet: // engine charedit_open(npc, CHAREDIT_MODE_PASSIVE)
                {
                    Character.Critter subject = npcBody ? npcBody.EnsureCritter() : null;
                    if (_demo) _demo.OpenGameplaySheet(subject, inspect: true);
                    break;
                }
                case DialogPostAction.Barter: // the `b:` option — engine inven_ui_open(pc, npc, BARTER)
                {
                    InventoryWindow trade = npcBody ? _windows?.OpenWindow<InventoryWindow>() : null;
                    if (trade) trade.OpenBarter(npcBody);
                    break;
                }
                case DialogPostAction.IdentifyItems: // engine inven_ui_open(pc, npc, NPC_IDENTIFY)
                case DialogPostAction.RepairItems:   // engine inven_ui_open(pc, npc, NPC_REPAIR)
                {
                    InventoryWindow inventory = npcBody ? _windows?.OpenWindow<InventoryWindow>() : null;
                    if (inventory) inventory.OpenNpcService(npcBody, action == DialogPostAction.RepairItems);
                    break;
                }
            }
        }

        /// <summary>Routes a HUD button click to its handler. Stubs for now — these will open the windows.</summary>
        public void OnButton(HudAction action)
        {
            // In a conversation the buttons of the interface do nothing: the dialog's filter has taken
            // the click (retail 0x54B5D0); and nothing while it is somebody else's turn (0x54B647).
            if (!TakesInput) return;
            CloseSpeech();
            switch (action)
            {
                case HudAction.Character: OpenCharacter(); break;
                case HudAction.Logbook: OpenLogbook(); break;
                case HudAction.Map: OpenMap(); break;
                case HudAction.Inventory: OpenInventory(); break;
                case HudAction.Fate: OpenFate(); break;
                case HudAction.Rest: Rest(); break;
                case HudAction.Steal: PressSkill(1); break;   // the skill bar's Pick Pocket
                case HudAction.Stealth: PressSkill(0); break; // the skill bar's Prowling
                case HudAction.ToggleCombat: _demo?.ToggleCombatMode(); break;
                case HudAction.Spells: ToggleSpells(); break;
                case HudAction.ItemSpells: ShowItemSpells(_demo ? _demo.SpellWeapon : null); break;
                case HudAction.Skills: ToggleSkills(); break;
                case HudAction.Schematics: OpenCrafting(); break;
            }
        }

        // The rotating window shows one tab at a time (iso_interface_window_set): the spells or the skills.
        public void ShowItemSpells(World.WorldObject item)
        {
            if (!_spellTray || !item) return;
            if (SkillBar && SkillBar.IsOpen) SkillBar.Show(false);
            _spellTray.ToggleItem(item);
        }

        private void ToggleSpells()
        {
            if (!_spellTray) return;
            if (SkillBar && SkillBar.IsOpen) SkillBar.Show(false);
            _spellTray.ToggleBook();
        }

        private void ToggleSkills()
        {
            if (!SkillBar) return;
            if (_spellTray && _spellTray.gameObject.activeSelf) _spellTray.Toggle();
            SkillBar.Toggle();
        }

        private void PressSkill(int index)
        {
            if (SkillBar) SkillBar.Press(index);
        }

        /// <summary>The "how many" tab, or null in a prefab built before it existed.</summary>
        public QuantityTray Quantity => QuantityBar;

        /// <summary>Asks how many of a stack (engine <c>INTGAME_MODE_QUANTITY</c>): the other tabs of the
        /// rotating window give way. False when the tab is not there — the caller then moves the lot.</summary>
        public bool AskQuantity(int max, Sprite icon, System.Action<int> confirmed, System.Action cancelled = null)
        {
            if (!QuantityBar) return false;
            CloseSpeech();
            if (SkillBar && SkillBar.IsOpen) SkillBar.Show(false);
            if (_spellTray && _spellTray.gameObject.activeSelf) _spellTray.Toggle();
            QuantityBar.Ask(max, icon, confirmed, cancelled);
            return true;
        }

        /// <summary>For probes: the skill bar is up.</summary>
        public bool IsSkillBarOpen => SkillBar && SkillBar.IsOpen;

        /// <summary>For probes: the Skills button.</summary>
        public void PressSkillsButton() => ToggleSkills();

        // intgame_mode_set(INTGAME_MODE_MAIN), which every big window opens through: the window that
        // is up closes, and a spell, skill or item being aimed and an order being given are dropped
        // (intgame.c:4905-5032). The inventory opened FOR an aim — a spell cast at a carried item, the
        // Repair skill — is opened by the world before the aim is taken up, not through here.
        private void ReturnToMainMode()
        {
            if (_demo) _demo.ReturnToMainMode();
            else BigWindows.CloseAll(_windows);
        }

        private void OpenCharacter()
        {
            if (_demo) _demo.OpenGameplaySheet(_demo.LocalCritter, inspect: false);
        }

        // Engine schematic_ui_toggle (intgame.c:2010 button / :2544 key): closes an open book; the
        // demo applies the shared dead-actor refusal.
        private void OpenCrafting()
        {
            World.WorldObject body = _localPlayer != null && _localPlayer.Character != null ? _localPlayer.Character.Body : null;
            if (body) _crafting.ToggleBook(body, body);
        }

        private void OpenLogbook()
        {
            if (_windows == null) { Debug.Log("HUD: Logbook (no WindowsManager in scene)"); return; }
            // logbook_ui_open (0x53F020): the button closes an open logbook, and a dead PC cannot open it.
            if (_windows.TryGetOpenWindow(out LogbookWindow open))
            {
                open.Close();
                return;
            }

            Character.Critter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (pc != null && (pc.Stats.Hp <= 0 || (pc.Body && pc.Body.IsDead))) return;
            ReturnToMainMode();
            _windows.OpenWindow<LogbookWindow>();
        }
        private void OpenMap()
        {
            if (_windows == null) { Debug.Log("HUD: Map (no WindowsManager in scene)"); return; }
            // Engine wmap_ui_open: the button toggles the map; it opens on the town map when the player's
            // sector belongs to one (townmap_get), else on the world map.
            WorldMapWindow.OpenMap(_windows, _demo);
        }
        private void OpenInventory()
        {
            if (_windows == null) { Debug.Log("HUD: Inventory (no WindowsManager in scene)"); return; }
            // inven_ui_open on an open window only closes it (sub_572340, inven_ui.c:508) — whatever
            // it was open on, and through the ordinary close, so a chest shuts.
            if (_windows.TryGetOpenWindow(out InventoryWindow open))
            {
                _windows.CloseWindow(open);
                return;
            }

            ReturnToMainMode(); // inven_ui_open → sub_572510 → intgame_mode_set(MAIN), inven_ui.c:603-607
            InventoryWindow w = _windows.OpenWindow<InventoryWindow>();
            if (w != null) w.OpenInventory();
        }

        /// <summary>A critter's character sheet for reading only (engine <c>charedit_open(obj,
        /// CHAREDIT_MODE_PASSIVE)</c>) — a follower's, from its portrait menu.</summary>
        public void OpenSheetOf(Character.Critter subject)
        {
            if (_demo) _demo.OpenGameplaySheet(subject, inspect: true);
        }

        /// <summary>Open a party companion's own inventory (party-portrait context menu → Inventory).</summary>
        public void OpenMemberInventory(World.WorldObject member)
        {
            if (_windows == null || member == null) return;
            InventoryWindow w = _windows.OpenWindow<InventoryWindow>();
            if (w != null) w.OpenMemberInventory(member);
        }
        /// <summary>The fate button, for the developer tools.</summary>
        public void PressFateButton() => OpenFate();

        // fate_ui_toggle (fate_ui.c): the button and the key open the window, and close it when it is open.
        private void OpenFate()
        {
            if (_windows == null || !_demo || !_demo.MayOpenFate()) return;
            if (_windows.TryGetOpenWindow(out FateWindow open)) _windows.CloseWindow(open);
            else _windows.OpenWindow<FateWindow>();
        }

        // The rest button / key: the engine's sleep menu (sleep_ui.c). The world owns the rules — whether
        // the party may sleep or only wait here, what an hour does, when it wakes; the HUD shows the menu
        // while the world says it is open.
        private void Rest()
        {
            if (!_demo) return;
            // sleep_ui_toggle goes through intgame_mode_set(MAIN) too — after its refusals, so the
            // world does it as the menu opens (ToggleRestMenu).
            string refusal = _demo.ToggleRestMenu();
            ShowMessage(UiMessageKind.Exclamation, refusal); // sleep_ui.c:262-330
            RefreshRestMenu();
        }

        private void RefreshRestMenu()
        {
            if (!RestPanel || !_demo) return;
            if (_demo.RestMenuOpen == RestPanel.IsOpen) return;
            if (_demo.RestMenuOpen) RestPanel.Show(_demo.RestMenuLabels(), _demo.BeginRest);
            else RestPanel.Hide();
        }

        private float _baseReplyWidth;
        private float _baseReplyX;

        private void RefreshDialog()
        {
            if (_convo == null) return;
            // Engine: the speaker's line is a text bubble over their head (tb_add / TB_TYPE_WHITE), not panel text —
            // the panel carries only the PC's reply options.
            ShowNpcBubble(_convo.NpcText);
            SpeakReply(_convo, _dialogNpc?.Body);
            ClearOptions();
            if (!_optionTemplate || !_dialogOptions) return;

            // tc.c widens the panel around its centre for long replies. Keep the skin's original
            // geometry for short nodes and leave the vertical position under the builder's control.
            if (_baseReplyWidth == 0)
            {
                _baseReplyWidth = _dialogOptions.rect.width;
                _baseReplyX = _dialogOptions.anchoredPosition.x;
            }
            float width = _baseReplyWidth;
            List<DialogLine> options = _convo.Options();
            for (int i = 0; i < options.Count; i++)
            {
                DialogLine opt = options[i];
                Button b = Instantiate(_optionTemplate, _dialogOptions);
                b.gameObject.SetActive(true);
                TMP_Text label = b.GetComponentInChildren<TMP_Text>();
                if (label)
                {
                    label.richText = false;
                    label.text = $"{i + 1}. {_convo.OptionText(opt)}";
                    // Six pixels of list padding and four of label inset on each side.
                    width = Mathf.Max(width, Mathf.Ceil(label.GetPreferredValues(label.text, Mathf.Infinity, Mathf.Infinity).x) + 20);
                }
                b.onClick.AddListener(() => PickOption(opt));
                _spawned.Add(b.gameObject);
            }

            width = Mathf.Min(width, ((RectTransform)_dialogOptions.parent).rect.width);
            _dialogOptions.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            Vector2 position = _dialogOptions.anchoredPosition;
            position.x = _baseReplyX + (_baseReplyWidth - width) * (0.5f - _dialogOptions.pivot.x);
            _dialogOptions.anchoredPosition = position;
        }

        private void PickOption(DialogLine opt)
        {
            if (_convo == null) return;
            if (_demo && _dialogNpc != null) _demo.TurnPlayerTo(_dialogNpc.Body); // dialog_ui_pc_say
            _events?.Speech.RaiseSilenced(); // retail 0x567E30: the reply interrupts what is being said
            DialogConversation convo = _convo;
            bool more;
            _picking = true;
            _closedWhilePicking = false;
            try { more = convo.Pick(opt); }
            finally { _picking = false; }
            if (_convo != convo) return;
            if (more && !_closedWhilePicking)
            {
                RefreshDialog();
                return;
            }

            // The talk was closed by what the reply set off, and the line it leads to is said all the same.
            if (more) SpeakReply(convo, _dialogNpc?.Body);
            HideDialog();
        }

        private bool _picking, _closedWhilePicking;

        /// <summary>The open conversation, or null.</summary>
        public DialogConversation Conversation => _convo;

        /// <summary>Picks the n-th listed reply (0-based) exactly as a click on it would. False when no
        /// conversation is open or the index is out of range.</summary>
        public bool PickDialogOption(int index)
        {
            if (_convo == null) return false;
            List<DialogLine> options = _convo.Options();
            if (index < 0 || index >= options.Count) return false;
            PickOption(options[index]);
            return true;
        }

        private void ClearOptions()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i])
                {
                    _spawned[i].SetActive(false);
                    Destroy(_spawned[i]);
                }
            _spawned.Clear();
        }
    }
}
