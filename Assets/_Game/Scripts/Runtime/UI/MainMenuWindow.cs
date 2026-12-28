using ApanasikDI;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Saves;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Title, Single Player, character picker and in-game menus share the five button positions
    /// in mainmenu_ui.c. Labels and backing art change with the active menu.
    /// Options swaps to a settings page (audio volumes in PlayerPrefs, the gameplay toggles of the save
    /// profile), its Controls button to the key list (<see cref="ControlsPage"/>) and its Display button to the window size (<see cref="DisplayPage"/>). Opened by ESC through
    /// the <see cref="WindowsManager"/> when no other window is up. See <c>MainMenuBuilder</c>.
    /// </summary>
    public sealed class MainMenuWindow : BaseWindow
    {
        public const string EffectsVolumeKey = "audio.effects"; // PlayerPrefs (client settings, not the save)
        public const string MusicVolumeKey = "audio.music";

        [SerializeField] private Button[] _buttons = new Button[5];  // Save/Load/Options/Quit/Continue
        [SerializeField] private TMP_Text[] _labels = new TMP_Text[5];
        [SerializeField] private GameObject _mainPage;
        [SerializeField] private GameObject _optionsPage;
        [SerializeField] private Slider _effectsSlider;
        [Tooltip("Gameplay divergence toggles — per-profile (save), default OFF = retail behaviour.")]
        [SerializeField] private Toggle _scriptedKillsToggle;
        [SerializeField] private Toggle _mapNotesToggle;
        [SerializeField] private Toggle _mapZoomToggle;
        [SerializeField] private Toggle QuestNoticesToggle;
        [SerializeField] private Toggle GroundItemLabelsToggle;
        [SerializeField] private Toggle ExtraCombatHudToggle;
        [SerializeField] private Toggle WideMapLensToggle;
        [SerializeField] private Toggle CombatTauntsToggle;
        [SerializeField] private Toggle FollowerSkillsToggle;
        [SerializeField] private Toggle AutoAttackToggle;
        [SerializeField] private Toggle AlwaysRunToggle;
        [SerializeField] private Slider _musicSlider;
        [Tooltip("Interface choice — client-side (PlayerPrefs), default OFF = the original interface.")]
        [SerializeField] private Toggle _modernUiToggle;
        [SerializeField] private Button _optionsBackBtn;
        [Tooltip("The key list, reached from the Options page.")]
        [SerializeField] private ControlsPage _controlsPage;
        [SerializeField] private Button _controlsBtn;
        [SerializeField] private Button _controlsBackBtn;
        [Tooltip("The window size and fullscreen choice, reached from the Options page.")]
        [SerializeField] private DisplayPage _displayPage;
        [SerializeField] private Button _displayBtn;
        [SerializeField] private Button _displayBackBtn;
        [SerializeField] private TMP_Text _statusText;              // "Game saved." feedback line

        [Inject(true)] private DatVirtualFileSystem _vfs;
        [Inject(true)] private UiSpriteProvider _sprites;
        [Inject(true)] private ArcanumSectorDemo _demo;
        [Inject(true)] private SaveSystem _saves;
        [Inject(true)] private Audio.AudioService _sfx;
        [Inject(true)] private Audio.MusicService _music;
        [Inject(true)] private GameEvents _events;

        private MesFile _labelsMes;
        internal System.Action<int> CharacterPicker { get; set; }

        protected override void OnHide()
        {
            CharacterPicker = null;
            base.OnHide();
        }

        protected override void OnInit()
        {
            BindSlots();
            Wire(0, () => Browse(Page.Save));
            Wire(1, () => Browse(Page.Load));
            Wire(2, () => ShowPage(Page.Options));
            Wire(3, () => ShowPage(Page.Quit));
            Wire(4, Close);
            if (_optionsBackBtn != null) _optionsBackBtn.onClick.AddListener(() => ShowPage(Page.Main));
            if (_controlsBtn != null) _controlsBtn.onClick.AddListener(() => ShowPage(Page.Controls));
            if (_controlsBackBtn != null) _controlsBackBtn.onClick.AddListener(() => ShowPage(Page.Options));
            if (_displayBtn != null)
            {
                _displayBtn.gameObject.SetActive(DisplaySettings.Supported);
                _displayBtn.onClick.AddListener(() => ShowPage(Page.Display));
            }
            if (_displayBackBtn != null) _displayBackBtn.onClick.AddListener(() => ShowPage(Page.Options));

            if (_effectsSlider != null)
            {
                _effectsSlider.value = PlayerPrefs.GetFloat(EffectsVolumeKey, 0.8f);
                _effectsSlider.onValueChanged.AddListener(v =>
                {
                    if (_sfx != null) _sfx.EffectsVolume = v;
                    PlayerPrefs.SetFloat(EffectsVolumeKey, v);
                });
            }
            if (_musicSlider != null)
            {
                _musicSlider.value = PlayerPrefs.GetFloat(MusicVolumeKey, 0.8f);
                _musicSlider.onValueChanged.AddListener(v =>
                {
                    if (_music != null) _music.MusicVolume = v;
                    PlayerPrefs.SetFloat(MusicVolumeKey, v);
                });
            }
            // The interface is built once per scene load (UiSkinHost), so the choice applies on the next one.
            if (_modernUiToggle != null)
            {
                _modernUiToggle.SetIsOnWithoutNotify(UiSkinSettings.Current == UiSkin.Modern);
                _modernUiToggle.onValueChanged.AddListener(v => UiSkinSettings.Current = v ? UiSkin.Modern : UiSkin.Classic);
            }
            // Gameplay divergence toggles live in the SAVE PROFILE (CharacterSaveData.Gameplay), not
            // PlayerPrefs — the "how to play" choice travels with the character (implementation_change.md).
            _scriptedKillsToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.CreditScriptedKills = v;
                _saves.RequestSave();
            });
            _mapNotesToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.PlayerMapNotes = v;
                _saves.RequestSave();
            });
            AutoAttackToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.AutoAttack = v;
                _saves.RequestSave();
            });
            AlwaysRunToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.AlwaysRun = v;
                _saves.RequestSave();
            });
            _mapZoomToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.WorldMapZoom = v;
                _saves.RequestSave();
            });
            QuestNoticesToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.QuestNotices = v;
                _saves.RequestSave();
            });
            GroundItemLabelsToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.GroundItemLabels = v;
                _saves.RequestSave();
            });
            WideMapLensToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.WideMapLens = v;
                _saves.RequestSave();
            });
            ExtraCombatHudToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.ExtraCombatHud = v;
                _saves.RequestSave();
            });
            CombatTauntsToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.CombatTaunts = v;
                _saves.RequestSave();
            });
            FollowerSkillsToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.FollowerSkills = v;
                _saves.RequestSave();
            });
        }

        protected override void OnShow()
        {
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites);
            if (_labelsMes == null && _vfs != null && _vfs.Exists("mes/mainmenu.mes"))
                _labelsMes = MesReader.Read(_vfs.ReadAllBytes("mes/mainmenu.mes"));
            // Reflect the profile's gameplay toggles (without re-triggering the save listeners).
            if (_saves?.Data != null)
            {
                _scriptedKillsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.CreditScriptedKills);
                _mapNotesToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.PlayerMapNotes);
                _mapZoomToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.WorldMapZoom);
                QuestNoticesToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.QuestNotices);
                GroundItemLabelsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.GroundItemLabels);
                WideMapLensToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.WideMapLens);
                ExtraCombatHudToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.ExtraCombatHud);
                CombatTauntsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.CombatTaunts);
                FollowerSkillsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.FollowerSkills);
                AutoAttackToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.AutoAttack);
                AlwaysRunToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.AlwaysRun);
            }
            ShowPage(AtTitle && _saves.ResumeSinglePlayer ? Page.SinglePlayer : Page.Main);
        }

        private bool AtTitle => _saves?.AtTitle == true;

        private void ConfigureButtons()
        {
            bool picker = CharacterPicker != null;
            bool single = _page == Page.SinglePlayer;
            bool quit = _page == Page.Quit;
            bool locked = !AtTitle && !picker && _demo && (_demo.IsInConversation || _demo.IsCreatingCharacter || _demo.IsOthersTurn);
            int first = picker ? 420 : single ? 50 : AtTitle ? 460 : 30;
            int count = quit ? 2 : picker ? 3 : single ? 5 : AtTitle ? 4 : 5;
            bool hasSave = single && _saves.LastSlot().HasValue;
            if (_sprites != null) Background.sprite = _sprites.GetInterfaceSprite(single ? 331 : 329);
            for (int i = 0; i < _buttons.Length; i++)
            {
                _buttons[i].gameObject.SetActive(i < count);
                if (i >= count) continue;
                _buttons[i].interactable = quit || !locked || i >= 2;
                if (single && i == 2) _buttons[i].interactable = hasSave;
                if (single && i == 3) _buttons[i].interactable = false; // View Intro needs the movie player.
                if (quit) _labels[i].text = i == 0 ? MenuLabel(AtTitle ? 463 : 33, "Quit") : MenuLabel(54, "Cancel");
                else _labels[i].text = MenuLabel(first + i, _labels[i].text);
            }
            SetStatus(quit ? MenuLabel(5100, "Are you sure you want to quit?") : "");
        }

        private void TitleAction(int index)
        {
            if (_page == Page.SinglePlayer)
            {
                switch (index)
                {
                    case 0: _saves.StartFromTitle(); break;
                    case 1: Browse(Page.Load); break;
                    case 2:
                        int? last = _saves.LastSlot();
                        if (!last.HasValue || !_saves.StartFromTitle(last.Value)) SetStatus("Could not load the save.");
                        break;
                    case 4: ShowPage(Page.Main); break;
                }
                return;
            }
            switch (index)
            {
                case 0: ShowPage(Page.SinglePlayer); break;
                case 1: ShowPage(Page.Options); break;
                case 2: _demo.PlayCredits(); break;
                case 3: ShowPage(Page.Quit); break;
            }
        }

        /// <summary>Shows the Controls page and returns it (probes).</summary>
        public ControlsPage OpenControls()
        {
            ShowPage(Page.Controls);
            return _controlsPage;
        }

        private void Wire(int index, System.Action action)
        {
            if (index >= _buttons.Length || !_buttons[index]) return;
            _buttons[index].onClick.AddListener(() =>
            {
                if (SlideShowPlayer.IsShowing) return;
                _events?.Ui.Raise(UiSound.ButtonClick);
                if (CharacterPicker != null) CharacterPicker(index);
                else if (_page == Page.Quit)
                {
                    if (index == 0) QuitGame();
                    else ShowPage(Page.Main);
                }
                else if (AtTitle) TitleAction(index);
                else action();
            });
        }

        [SerializeField] private GameObject SlotsPage;
        [SerializeField] private Image Background;
        [SerializeField] private Button[] SlotButtons;
        [SerializeField] private TMP_Text[] SlotNames;
        [SerializeField] private TMP_Text SlotHeading;
        [SerializeField] private TMP_Text SlotDetails;
        [SerializeField] private TMP_Text SlotMessage;
        [SerializeField] private TMP_InputField SaveName;
        [SerializeField] private Button SlotBack;
        [SerializeField] private Button SlotAccept;
        [SerializeField] private Button SlotDelete;
        [SerializeField] private Button SlotUp;
        [SerializeField] private Button SlotDown;

        private enum Confirmation { None, Overwrite, Delete }

        private System.Collections.Generic.List<SaveSystem.Slot> _slots;
        private Page _page;
        private int _top;
        private int _selected;
        private Confirmation _confirmation;
        private bool IsSaving => _page == Page.Save;
        private bool Browsing => IsSaving || _page == Page.Load;
        private int EntryCount => _slots.Count + (IsSaving ? 1 : 0);
        private int SlotIndex => _selected - (IsSaving ? 1 : 0);

        private void BindSlots()
        {
            for (int i = 0; i < SlotButtons.Length; i++)
            {
                int row = i;
                SlotButtons[i].onClick.AddListener(() => SelectSlot(_top + row));
            }
            SlotUp.onClick.AddListener(() => ScrollSlots(-1));
            SlotDown.onClick.AddListener(() => ScrollSlots(1));
            SlotBack.onClick.AddListener(BackFromSlots);
            SlotAccept.onClick.AddListener(AcceptSlot);
            SlotDelete.onClick.AddListener(() => Confirm(Confirmation.Delete));
        }

        private void Browse(Page page)
        {
            if (_saves == null) return;
            _slots = _saves.Slots();
            ShowPage(page);
            _top = 0;
            SlotHeading.text = MenuLabel(IsSaving ? 30 : 31, IsSaving ? "Save Game" : "Load Game");
            SelectSlot(EntryCount == 0 ? -1 : 0);
        }

        protected override void OnUpdate()
        {
            if (_page == Page.Quit)
            {
                if (Controls.GameInput.Instance.KeyDown(KeyCode.Y)) QuitGame();
                else if (Controls.GameInput.Instance.KeyDown(KeyCode.N)) ShowPage(Page.Main);
                return;
            }
            if (!Browsing) return;
            float scroll = Controls.GameInput.Instance.Scroll;
            if (scroll != 0f) ScrollSlots(scroll > 0 ? -1 : 1);
        }

        private void ScrollSlots(int delta)
        {
            _top = Mathf.Clamp(_top + delta, 0, Mathf.Max(0, EntryCount - SlotButtons.Length));
            RefreshRows();
        }

        private void RefreshRows()
        {
            for (int row = 0; row < SlotButtons.Length; ++row)
            {
                int index = _top + row;
                bool visible = index < EntryCount;
                SlotButtons[row].gameObject.SetActive(visible);
                if (!visible) continue;
                int file = index - (IsSaving ? 1 : 0);
                SlotNames[row].text = file < 0 ? "New Save" : _slots[file].Name;
                SlotNames[row].color = index == _selected ? new Color(1f, 0.84f, 0.4f) : Color.white;
            }
            SlotUp.interactable = _top > 0;
            SlotDown.interactable = _top + SlotButtons.Length < EntryCount;
        }

        private void SelectSlot(int index)
        {
            _selected = index;
            _confirmation = Confirmation.None;
            RefreshRows();
            SlotMessage.text = "";
            SlotDelete.interactable = SlotIndex >= 0;
            SlotAccept.interactable = index >= 0;
            SaveName.gameObject.SetActive(IsSaving && index == 0);
            if (index < 0)
            {
                SlotDetails.text = "No saved games.";
                return;
            }
            if (SlotIndex < 0)
            {
                SaveName.SetTextWithoutNotify(_saves.Data.Player.PlayerName ?? "");
                SlotDetails.text = "Name your saved game";
                SaveName.ActivateInputField();
                return;
            }
            SaveSystem.Slot slot = _slots[SlotIndex];
            CharacterSaveData data = _saves.ReadSlot(slot.Id);
            SlotDetails.text = data == null ? "Cannot read this saved game." :
                $"{slot.Name}\n{data.Player.PlayerName}    Level {data.Player.Level}\n{data.World.Map}\n{slot.ModifiedUtc.ToLocalTime():g}";
            SlotAccept.interactable = IsSaving || data != null;
        }

        private void Confirm(Confirmation action)
        {
            if (SlotIndex < 0) return;
            _confirmation = action;
            string verb = action == Confirmation.Delete ? "Delete" : "Overwrite";
            SlotMessage.text = $"{verb} this save? Press the right arrow to confirm.";
            SlotAccept.interactable = true;
        }

        private void AcceptSlot()
        {
            if (_selected < 0) return;
            if (_confirmation == Confirmation.Delete)
            {
                if (_saves.DeleteSlot(_slots[SlotIndex].Id)) Browse(_page);
                else SlotMessage.text = "Could not delete the save.";
                return;
            }
            if (!IsSaving)
            {
                if (!_demo.LoadSlot(_slots[SlotIndex].Id)) SlotMessage.text = "Could not load the save.";
                return;
            }
            if (SlotIndex >= 0 && _confirmation != Confirmation.Overwrite)
            {
                Confirm(Confirmation.Overwrite);
                return;
            }
            int? id = SlotIndex < 0 ? null : _slots[SlotIndex].Id;
            string name = id.HasValue ? _slots[SlotIndex].Name : SaveName.text;
            if (string.IsNullOrWhiteSpace(name)) SlotMessage.text = "Enter a name.";
            else if (!_saves.SaveSlot(name, id)) SlotMessage.text = "Could not save the game.";
            else
            {
                ShowPage(Page.Main);
                SetStatus("Game saved.");
            }
        }

        private void BackFromSlots()
        {
            if (_confirmation != Confirmation.None) SelectSlot(_selected);
            else ShowPage(AtTitle ? Page.SinglePlayer : Page.Main);
        }

        protected override void OnEscapePressed()
        {
            if (Browsing) BackFromSlots();
            else if (_page == Page.Controls) ShowPage(Page.Options);
            else if (_page != Page.Main) ShowPage(Page.Main);
            else if (AtTitle) ShowPage(Page.Quit);
            else base.OnEscapePressed();
        }

        private string MenuLabel(int id, string fallback) => _labelsMes?.Get(id)?.Trim() ?? fallback;

        private void QuitGame()
        {
            if (!AtTitle && _demo)
            {
                _demo.CloseConversation();
                _demo.ReturnToTitle(true);
                return;
            }
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private enum Page
        {
            Main,
            SinglePlayer,
            Quit,
            Save,
            Load,
            Options,
            Controls,
            Display,
        }

        private void ShowPage(Page page)
        {
            _page = page;
            SlotsPage.SetActive(Browsing);
            Background.gameObject.SetActive(!Browsing || AtTitle);
            bool buttons = page == Page.Main || page == Page.SinglePlayer || page == Page.Quit;
            if (buttons) ConfigureButtons();
            if (_mainPage) _mainPage.SetActive(buttons);
            if (_optionsPage != null) _optionsPage.SetActive(page == Page.Options);
            if (_controlsPage) _controlsPage.gameObject.SetActive(page == Page.Controls);
            if (_displayPage) _displayPage.gameObject.SetActive(page == Page.Display);
        }

        private void SetStatus(string text)
        {
            if (_statusText != null) _statusText.text = text;
        }
    }
}
