using System.Linq;
using ApanasikDI;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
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
    /// profile), and its Controls button to the key list (<see cref="ControlsPage"/>). Opened by ESC through
    /// the <see cref="WindowsManager"/> when no other window is up. See <c>MainMenuBuilder</c>.
    /// </summary>
    public sealed class MainMenuWindow : BaseWindow
    {
        [SerializeField] private Button[] _buttons = new Button[5];  // Save/Load/Options/Quit/Continue
        [SerializeField] private TMP_Text[] _labels = new TMP_Text[5];
        [SerializeField] private GameObject _mainPage;
        [SerializeField] private GameObject _optionsPage;
        [SerializeField] private Slider _effectsSlider;
        [SerializeField] private Slider TextDuration;
        [SerializeField] private TMP_Text DurationLabel;
        [Tooltip("The engine's Brightness option: ten marks, 0 is the picture as it is.")]
        [SerializeField] private Slider BrightnessSlider;
        [SerializeField] private TMP_Text BrightnessLabel;
        [Tooltip("The engine's Floats option: never, minimal, verbose.")]
        [SerializeField] private Slider FloatsSlider;
        [SerializeField] private TMP_Text FloatsLabel;
        [SerializeField] private Slider FloatSpeedSlider;
        [SerializeField] private TMP_Text FloatSpeedLabel;
        [Tooltip("The engine's Difficulty option: three steps (easy, moderate, hard), kept in the save profile.")]
        [SerializeField] private Slider DifficultySlider;
        [SerializeField] private TMP_Text DifficultyLabel;
        [Tooltip("Gameplay divergence toggles — per-profile (save), default OFF = retail behaviour.")]
        [SerializeField] private Toggle _scriptedKillsToggle;
        [SerializeField] private Toggle NoLevelLimitToggle;
        [SerializeField] private Toggle FollowerSchemesToggle;
        [SerializeField] private Toggle _mapNotesToggle;
        [SerializeField] private Toggle _mapZoomToggle;
        [SerializeField] private Toggle ViewZoomToggle;
        [SerializeField] private Toggle QuestNoticesToggle;
        [SerializeField] private Toggle GroundItemLabelsToggle;
        [SerializeField] private Toggle ExtraCombatHudToggle;
        [SerializeField] private Toggle WideMapLensToggle;
        [SerializeField] private Toggle CombatTauntsToggle;
        [SerializeField] private Toggle FollowerSkillsToggle;
        [SerializeField] private Toggle AutoAttackToggle;
        [SerializeField] private Toggle ViolenceFilterToggle;
        [SerializeField] private Toggle AutoSwitchWeaponsToggle;
        [SerializeField] private Toggle AlwaysRunToggle;
        [SerializeField] private Toggle ProjectedShadowsToggle;
        [SerializeField] private Toggle SmoothDaylightToggle;
        [SerializeField] private Toggle SmoothRoofsToggle;
        [SerializeField] private Slider _musicSlider;
        [SerializeField] private Slider VoiceSlider;
        [Tooltip("Interface choice — client-side (PlayerPrefs), default OFF = the original interface.")]
        [SerializeField] private Toggle _modernUiToggle;
        [SerializeField] private Button _optionsBackBtn;
        [Tooltip("The key list, reached from the Options page.")]
        [SerializeField] private ControlsPage _controlsPage;
        [SerializeField] private Button _controlsBtn;
        [SerializeField] private Button _controlsBackBtn;
        [SerializeField] private DisplayPage DisplaySettings;
        [SerializeField] private Button DisplayButton;
        [SerializeField] private Button DisplayBackButton;
        [SerializeField] private ModsPage ModsList;
        [SerializeField] private TMP_Text _statusText;              // "Game saved." feedback line

        [Inject] private World.GameTexts _texts;
        [Inject] private World.GameTables _tables;
        [Inject] private WorldAreas _areas;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private ArcanumSectorDemo _demo;
        [Inject] private SaveSystem _saves;
        [Inject] private Mods.GameFiles _files;
        [Inject] private Audio.AudioService _sfx;
        [Inject] private Audio.MusicService _music;
        [Inject] private Audio.VoiceService _voice;
        [Inject] private GameEvents _events;
        [Inject] private ClientSettings _settings;
        [Inject] private ScreenBrightness _brightness;
        [Inject] private Controls.GameInput _input;
        [Inject] private Cutscenes _cutscenes;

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
            if (DisplayBackButton) DisplayBackButton.onClick.AddListener(() => ShowPage(Page.Options));
            if (DisplayButton) DisplayButton.onClick.AddListener(() => ShowPage(Page.Display));

            if (TextDuration)
            {
                TextDuration.SetValueWithoutNotify(_settings.SpeechSeconds);
                DurationLabel.text = _texts.Own("Text Duration (%1 s)", _settings.SpeechSeconds);
                TextDuration.onValueChanged.AddListener(value =>
                {
                    _settings.SpeechSeconds = (int)value;
                    DurationLabel.text = _texts.Own("Text Duration (%1 s)", _settings.SpeechSeconds);
                });
            }

            if (BrightnessSlider) // a prefab built before 2026-12-23 has none
            {
                BrightnessSlider.onValueChanged.AddListener(value =>
                {
                    _brightness.Level = (int)value;
                    ShowBrightness();
                });
            }

            FloatsSlider?.onValueChanged.AddListener(value =>
            {
                _settings.Floats = (FloatLevel)(int)value;
                ShowFloats();
            });
            FloatSpeedSlider?.onValueChanged.AddListener(value =>
            {
                _settings.FloatSpeed = (int)value;
                ShowFloats();
            });

            if (DifficultySlider)
            {
                DifficultySlider.onValueChanged.AddListener(value =>
                {
                    if (_saves?.Data == null) return;
                    _saves.Data.Gameplay.Difficulty = (Character.GameDifficulty)(int)value;
                    _saves.RequestSave();
                    ShowDifficulty();
                });
            }

            if (_effectsSlider != null)
            {
                _effectsSlider.value = _settings.Effects;
                _effectsSlider.onValueChanged.AddListener(v =>
                {
                    if (_sfx != null) _sfx.EffectsVolume = v;
                    _settings.Effects = v;
                });
            }
            if (_musicSlider != null)
            {
                _musicSlider.value = _settings.Music;
                _musicSlider.onValueChanged.AddListener(v =>
                {
                    if (_music != null) _music.MusicVolume = v;
                    _settings.Music = v;
                });
            }
            if (VoiceSlider)
            {
                VoiceSlider.value = _settings.Voice;
                VoiceSlider.onValueChanged.AddListener(v =>
                {
                    if (_voice) _voice.VoiceVolume = v;
                    _settings.Voice = v;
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
            ViolenceFilterToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.ViolenceFilter = v;
                _saves.RequestSave();
            });
            AutoAttackToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.AutoAttack = v;
                _saves.RequestSave();
            });
            AutoSwitchWeaponsToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.AutoSwitchWeapons = v;
                _saves.RequestSave();
            });
            AlwaysRunToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.AlwaysRun = v;
                _saves.RequestSave();
            });
            ProjectedShadowsToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.ProjectedShadows = v;
                _saves.RequestSave();
            });
            SmoothDaylightToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.SmoothDaylight = v;
                _saves.RequestSave();
            });
            SmoothRoofsToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.SmoothRoofs = v;
                _saves.RequestSave();
            });
            NoLevelLimitToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.NoLevelLimit = v;
                _saves.RequestSave();
            });
            FollowerSchemesToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.FollowerSchemes = v;
                _saves.RequestSave();
            });
            _mapZoomToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.WorldMapZoom = v;
                _saves.RequestSave();
            });
            ViewZoomToggle?.onValueChanged.AddListener(v =>
            {
                if (_saves?.Data == null) return;
                _saves.Data.Gameplay.WorldViewZoom = v;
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
            // Reflect the profile's gameplay toggles (without re-triggering the save listeners).
            if (_saves?.Data != null)
            {
                _scriptedKillsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.CreditScriptedKills);
                NoLevelLimitToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.NoLevelLimit);
                FollowerSchemesToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.FollowerSchemes);
                _mapNotesToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.PlayerMapNotes);
                _mapZoomToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.WorldMapZoom);
                ViewZoomToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.WorldViewZoom);
                QuestNoticesToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.QuestNotices);
                GroundItemLabelsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.GroundItemLabels);
                WideMapLensToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.WideMapLens);
                ExtraCombatHudToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.ExtraCombatHud);
                CombatTauntsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.CombatTaunts);
                FollowerSkillsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.FollowerSkills);
                ViolenceFilterToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.ViolenceFilter);
                AutoAttackToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.AutoAttack);
                AutoSwitchWeaponsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.AutoSwitchWeapons);
                AlwaysRunToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.AlwaysRun);
                ProjectedShadowsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.ProjectedShadows);
                SmoothDaylightToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.SmoothDaylight);
                SmoothRoofsToggle?.SetIsOnWithoutNotify(_saves.Data.Gameplay.SmoothRoofs);
            }
            ShowBrightness();
            ShowDifficulty();
            ShowFloats();
            ShowPage(AtTitle && _saves.ResumeSinglePlayer ? Page.SinglePlayer : Page.Main);
        }

        // The slider and its caption follow the profile: "Difficulty: Moderate", in the game's own words
        // (options_ui.mes 101 and OptionsDifficulty.mes 0-2).
        private void ShowDifficulty()
        {
            if (!DifficultySlider) return;
            Character.GameDifficulty difficulty = _saves?.Data?.Gameplay.Difficulty ?? Character.GameDifficulty.Normal;
            DifficultySlider.SetValueWithoutNotify((int)difficulty);
            if (!DifficultyLabel) return;
            string title = OptionTitle(101, "Difficulty");
            string fallback = difficulty == Character.GameDifficulty.Normal ? "Moderate" : difficulty.ToString();
            DifficultyLabel.text = $"{title}: {Label("mes/OptionsDifficulty.mes", (int)difficulty, fallback)}";
        }

        private void ShowBrightness()
        {
            if (BrightnessSlider) BrightnessSlider.SetValueWithoutNotify(_brightness.Level);
            if (BrightnessLabel) BrightnessLabel.text = $"{OptionTitle(200, "Brightness")}: {_brightness.Level}";
        }

        // "Floats: Minimal" and "Float Speed: 2" (options_ui.mes 202 and 203, OptionsFloats.mes 0-2).
        private void ShowFloats()
        {
            FloatsSlider?.SetValueWithoutNotify((int)_settings.Floats);
            FloatSpeedSlider?.SetValueWithoutNotify(_settings.FloatSpeed);
            if (FloatsLabel)
                FloatsLabel.text = $"{OptionTitle(202, "Floats")}: {Label("mes/OptionsFloats.mes", (int)_settings.Floats, _settings.Floats.ToString())}";
            if (FloatSpeedLabel)
                FloatSpeedLabel.text = $"{OptionTitle(203, "Float Speed")}: {_settings.FloatSpeed}";
        }

        // The words of the game, or ours where the install has none.
        private string Label(string file, int line, string fallback) => _texts?.File(file)?.Get(line)?.Trim() ?? fallback;

        private string OptionTitle(int line, string fallback) => Label("mes/options_ui.mes", line, fallback);

        private bool AtTitle => _saves?.AtTitle == true;

        private void ConfigureButtons()
        {
            bool picker = CharacterPicker != null;
            bool single = _page == Page.SinglePlayer;
            bool quit = _page == Page.Quit;
            bool locked = !AtTitle && !picker && _demo && (_demo.IsInConversation || _demo.IsCreatingCharacter || _demo.IsOthersTurn);
            int first = picker ? 420 : single ? 50 : AtTitle ? 460 : 30;
            bool isTitle = AtTitle && !single && !quit && !picker;
            int count = quit ? 2 : picker ? 3 : 5;
            bool hasSave = single && _saves.LastSlot().HasValue;
            if (_sprites != null) Background.sprite = _sprites.GetInterfaceSprite(single ? 331 : 329);
            for (int i = 0; i < _buttons.Length; i++)
            {
                _buttons[i].gameObject.SetActive(i < count);
                if (i >= count) continue;
                _buttons[i].interactable = quit || !locked || i >= 2;
                if (single && i == 2) _buttons[i].interactable = hasSave;
                if (quit) _labels[i].text = i == 0 ? MenuLabel(AtTitle ? 463 : 33, "Quit") : MenuLabel(54, "Cancel");
                // The original's title has four entries. Ours has one more between them.
                else if (isTitle && i == ModsEntry) _labels[i].text = _texts.Own("Mods");
                else _labels[i].text = MenuLabel(first + (isTitle && i > ModsEntry ? i - 1 : i), _labels[i].text);
            }
            SetStatus(quit ? MenuLabel(5100, "Are you sure you want to quit?")
                : !AtTitle ? "" : _saves.LeftUnsaved ? _texts.Own("The game could not be saved.") : LeftOutText());
        }

        private string LeftOutText()
        {
            if (_files == null) return "";
            if (_files.IsSuspended) return _texts.Own("Started without mods: the game failed with them.");
            if (_files.Unreadable.Count == 0) return "";
            return _texts.Own("Cannot be read and left out: %1.", string.Join(", ", _files.Unreadable.Keys.Select(System.IO.Path.GetFileName)));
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
                        ContinueLast();
                        break;
                    case 3: _cutscenes.PlayIntro(); break;
                    case 4: ShowPage(Page.Main); break;
                }
                return;
            }
            switch (index)
            {
                case 0: ShowPage(Page.SinglePlayer); break;
                case 1: ShowPage(Page.Options); break;
                case ModsEntry: OpenMods(); break;
                case 3: _demo.PlayCredits(); break;
                case 4: ShowPage(Page.Quit); break;
            }
        }

        private const int ModsEntry = 2;

        private void OpenMods()
        {
            ShowPage(Page.Mods);
            ModsList.Open(() =>
            {
                if (ModsList.IsChanged) _demo.ReloadTitle();
                else ShowPage(Page.Main);
            });
        }

        // The last save goes on at once, unless it was made with other files: then its page tells what is different.
        private void ContinueLast()
        {
            int? last = _saves.LastSlot();
            if (last.HasValue && _saves.FileDifference(_saves.ReadSlot(last.Value)) != null)
            {
                Browse(Page.Load);
                SelectSlot(_slots.FindIndex(slot => slot.Id == last.Value));
                ScrollSlots(_selected);
            }
            else if (!last.HasValue || !_saves.StartFromTitle(last.Value)) SetStatus(_texts.Own("Could not load the save."));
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
                if (_cutscenes.IsScreenTaken) return;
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
                if (_input.KeyDown(KeyCode.Y)) QuitGame();
                else if (_input.KeyDown(KeyCode.N)) ShowPage(Page.Main);
                return;
            }
            if (!Browsing) return;
            int steps = _input.ScrollSteps;
            if (steps != 0) ScrollSlots(-steps * Controls.ScrollNotches.ListRows);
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
                SlotNames[row].text = file < 0 ? _texts.Own("New Save") : NameOf(_slots[file]);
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
                SlotDetails.text = _texts.Own("No saved games.");
                return;
            }
            if (SlotIndex < 0)
            {
                SaveName.SetTextWithoutNotify(_saves.Data.Player.PlayerName ?? "");
                SlotDetails.text = _texts.Own("Name your saved game");
                SaveName.ActivateInputField();
                return;
            }
            SaveSystem.Slot slot = _slots[SlotIndex];
            CharacterSaveData data = _saves.ReadSlot(slot.Id);
            SlotDetails.text = data == null ? _texts.Own("Cannot read this saved game.") : Describe(slot, data);
            string difference = IsSaving ? null : _saves.FileDifference(data);
            if (difference != null) SlotMessage.text = _texts.Own("Made with other files. %1", difference);
            if (!IsSaving && data?.IsBackup == true) SlotMessage.text = _texts.Own("This save is damaged. The one before it will be loaded.");
            SlotAccept.interactable = IsSaving || data != null;
        }

        // What the original tells of a save (mainmenu_ui_load_game_refresh): who, where, the date of the game, and how far
        // the story has come.
        private string Describe(SaveSystem.Slot slot, CharacterSaveData data)
        {
            string level = MenuLabel(5051, "Level %d").Replace("%d", data.Player.Level.ToString());
            string text = $"{data.Player.PlayerName}    {level}\n{NameOf(slot)}\n{PlaceOf(data.World)}";
            if (data.World.CalendarDays >= 0)
            {
                var at = new GameCalendar { StartYear = _tables.StartYear };
                at.Set(data.World.CalendarDays, data.World.CalendarMs);
                text += $"\n{at.FormatTime()} {at.FormatDate()}";
            }
            string story = _texts?.Read("mes/storystate.mes")?.Get(data.Player.StoryState);
            return string.IsNullOrEmpty(story) ? text : $"{text}\n{story}";
        }

        private string NameOf(SaveSystem.Slot slot) => slot.Id == SaveSystem.AutoSlot ? MenuLabel(5056, slot.Name) : slot.Name;

        private string PlaceOf(WorldSaveData world)
        {
            string folder = world.Map ?? "";
            int area = 0;
            if (_tables.Maps != null && _tables.Maps.TryGetByName(folder.Substring(folder.LastIndexOf('/') + 1), out MapListEntry map))
                area = map.Type == MapType.StartMap ? _areas.NearestInRange(world.GlobalX, world.GlobalY, safe: true) : map.Area;
            return area > 0 && _areas.TryGet(area, out Area place) ? place.Name : MenuLabel(5050, "Unknown location.");
        }

        private void Confirm(Confirmation action)
        {
            if (SlotIndex < 0) return;
            _confirmation = action;
            SlotMessage.text = action == Confirmation.Delete ? _texts.Own("Delete this save? Press the right arrow to confirm.")
                : _texts.Own("Overwrite this save? Press the right arrow to confirm.");
            SlotAccept.interactable = true;
        }

        private void AcceptSlot()
        {
            if (_selected < 0) return;
            if (_confirmation == Confirmation.Delete)
            {
                if (_saves.DeleteSlot(_slots[SlotIndex].Id)) Browse(_page);
                else SlotMessage.text = _texts.Own("Could not delete the save.");
                return;
            }
            if (!IsSaving)
            {
                if (!_demo.LoadSlot(_slots[SlotIndex].Id)) SlotMessage.text = _texts.Own("Could not load the save.");
                return;
            }
            if (SlotIndex >= 0 && _confirmation != Confirmation.Overwrite)
            {
                Confirm(Confirmation.Overwrite);
                return;
            }
            int? id = SlotIndex < 0 ? null : _slots[SlotIndex].Id;
            string name = id.HasValue ? _slots[SlotIndex].Name : SaveName.text;
            if (string.IsNullOrWhiteSpace(name)) SlotMessage.text = _texts.Own("Enter a name.");
            else if (!_saves.SaveSlot(name, id)) SlotMessage.text = _texts.Own("Could not save the game.");
            else
            {
                ShowPage(Page.Main);
                SetStatus(_texts.Own("Game saved."));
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
            else if (_page == Page.Mods) ModsList.GoBack();
            else if (_page == Page.Controls || _page == Page.Display) ShowPage(Page.Options);
            else if (_page != Page.Main) ShowPage(Page.Main);
            else if (AtTitle) ShowPage(Page.Quit);
            else base.OnEscapePressed();
        }

        private string MenuLabel(int id, string fallback) => Label("mes/mainmenu.mes", id, fallback);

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
            Mods,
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
            if (DisplaySettings) DisplaySettings.gameObject.SetActive(page == Page.Display);
            if (ModsList && page != Page.Mods) ModsList.gameObject.SetActive(false);
            if (!buttons && !AtTitle && _demo) _demo.CentreViewOnPlayer(); // the lens of these pages, mainmenu_ui.c:2109, :2283, :2995
        }

        private void SetStatus(string text)
        {
            if (_statusText != null) _statusText.text = text;
        }
    }
}
