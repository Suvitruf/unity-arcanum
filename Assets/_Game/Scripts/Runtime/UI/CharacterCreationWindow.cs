using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The character-creation window — the engine's main-menu NEW_CHAR screen (mainmenu_ui.c, art 765
    /// <c>CreateCharacterBase.ART</c>, an 800×400 big-window) brought in-game: name, the BIG portrait
    /// (gameport.mes <c>&lt;name&gt;_b.bmp</c>, filtered by the race+gender filename prefix), gender /
    /// race / background stepper bands, the Initial Stats panel (primaries + the stat.c derived block),
    /// and the description panel — the race text (mainmenu.mes 770 + race·2 + gender) or the background
    /// blurb. The pregame menu owns the transition to allocation and shopping.
    /// </summary>
    public sealed class CharacterCreationWindow : BaseWindow
    {
        internal bool Preview { get; set; }
        private int _previewIndex;
        [SerializeField] private GameObject CustomArt, PregenArt;
        private enum Description { Background, Race, Gender }

        [SerializeField] private TMP_Text[] StatLabels;
        [SerializeField] private Image GenderArea, RaceArea;
        [SerializeField] private TMP_InputField _nameInput;
        [SerializeField] private TMP_Text _genderText, _raceText, _bgText;
        [SerializeField] private TMP_Text _statsTitle, _descTitle, _descBody;
        [SerializeField] private Image _portrait;
        [SerializeField] private Button _portraitPrev, _portraitNext;
        [SerializeField] private Button _genderPrev, _genderNext;
        [SerializeField] private Button _racePrev, _raceNext;
        [SerializeField] private Button _bgPrev, _bgNext;
        [SerializeField] private TMP_Text[] _statValues = new TMP_Text[8];
        [SerializeField] private TMP_Text[] _derivedValues = new TMP_Text[7]; // stat.c block, retail order
        [SerializeField] private Button _doneBtn, _backBtn;

        [Inject] private World.ArcanumSectorDemo _demo;
        [Inject] private World.CharacterCreation _creation;
        [Inject] private HeroIdentity _hero;
        [Inject] private PortraitGallery _gallery;
        [Inject] private LocalPlayer _localPlayer;
        [Inject] private World.GameTexts _texts;
        [Inject] private World.GameTables _tables;
        [Inject] private HudMessages _messages;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private GameEvents _events;
        [Inject] private InputMap _keys;

        private readonly List<int> _portraits = new List<int>();
        private int _portraitIdx;
        private Description _description;
        private string _previousName;
        private bool _hasTextEntry;
        private string NameHint => _texts.Menu(500).Trim();

        protected override void OnInit()
        {
            SetCloseMode(WindowCloseMode.Disable);
            if (_genderPrev != null) _genderPrev.onClick.AddListener(() => CycleGender());
            if (_genderNext != null) _genderNext.onClick.AddListener(() => CycleGender());
            if (_racePrev != null) _racePrev.onClick.AddListener(() => CycleRace(-1));
            if (_raceNext != null) _raceNext.onClick.AddListener(() => CycleRace(+1));
            if (_bgPrev != null) _bgPrev.onClick.AddListener(() => CycleBackground(-1));
            if (_bgNext != null) _bgNext.onClick.AddListener(() => CycleBackground(+1));
            if (_portraitPrev != null) _portraitPrev.onClick.AddListener(() => CyclePortrait(-1));
            if (_portraitNext != null) _portraitNext.onClick.AddListener(() => CyclePortrait(+1));
            if (_doneBtn != null) _doneBtn.onClick.AddListener(Proceed); // engine NextBut
            if (_backBtn != null) _backBtn.onClick.AddListener(Back);    // engine BackBut
            if (_nameInput)
            {
                // WindowModal alone doesn't mute hotkeys: A still presses the recent hotkey bar slot,
                // 1-9/0 still press its numbered slots.
                _nameInput.onSelect.AddListener(value =>
                {
                    _previousName = value;
                    _nameInput.text = "";
                    _keys.PushContext(InputContext.TextEntry);
                    _hasTextEntry = true;
                });
                _nameInput.onDeselect.AddListener(_ => ReleaseTextEntry());
                _nameInput.onEndEdit.AddListener(value =>
                {
                    if (_nameInput.wasCanceled) _nameInput.text = _previousName;
                });
            }
            BindHover(GenderArea, Description.Gender);
            BindHover(RaceArea, Description.Race);
            BindHover(_genderNext, Description.Gender);
            BindHover(_genderPrev, Description.Gender);
            BindHover(_raceNext, Description.Race);
            BindHover(_racePrev, Description.Race);
        }

        private void BindHover(Component target, Description description)
        {
            if (!target) return;
            target.gameObject.AddComponent<UiHover>().Changed += show =>
            {
                _description = show ? description : Description.Background;
                RefreshDescription();
            };
        }

        protected override void OnShow()
        {
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites);
            for (int i = 0; StatLabels != null && i < StatLabels.Length; i++)
                if (StatLabels[i]) StatLabels[i].text = _texts.Stat(500 + i) + ":";

            CustomArt.SetActive(!Preview);
            PregenArt.SetActive(Preview);
            _nameInput.interactable = !Preview;
            _raceNext.gameObject.SetActive(!Preview);
            _racePrev.gameObject.SetActive(!Preview);
            _bgNext.gameObject.SetActive(!Preview);
            _bgPrev.gameObject.SetActive(!Preview);
            _genderNext.gameObject.SetActive(!Preview && _creation.CanChooseGender);
            _genderPrev.gameObject.SetActive(!Preview && _creation.CanChooseGender);
            _description = Description.Background;
            if (Preview)
            {
                ShowPregen(1);
                return;
            }
            _doneBtn.interactable = true;
            if (_nameInput != null)
            {
                string name = _hero.Name;
                _nameInput.text = string.IsNullOrEmpty(name) ? NameHint : name;
            }
            RefilterPortraits();
            Refresh();
        }

        // ── steppers ──────────────────────────────────────────────────────────────────────────────────

        protected override void OnHide()
        {
            Preview = false;
            ReleaseTextEntry();
        }

        private void OnDisable() => ReleaseTextEntry(); // Unity calls this before OnDestroy, covering teardown without Hide.

        private void ReleaseTextEntry()
        {
            if (!_hasTextEntry) return;
            _hasTextEntry = false;
            _keys.PopContext(InputContext.TextEntry);
        }

        private void ShowPregen(int index)
        {
            _previewIndex = index;
            bool available = _creation.ShowPregen(index);
            _doneBtn.interactable = available;
            _nameInput.SetTextWithoutNotify(available ? _hero.Name : "");
            _portrait.sprite = available ? _gallery.Find(_hero.Portrait, isLarge: true) : null;
            _portrait.enabled = _portrait.sprite;
            if (available) Refresh();
            else
            {
                _genderText.text = _raceText.text = _bgText.text = _descTitle.text = _descBody.text = "";
                foreach (TMP_Text value in _statValues) value.text = "";
                foreach (TMP_Text value in _derivedValues) value.text = "";
            }
        }

        private void CycleGender()
        {
            if (Preview || !_creation.CanChooseGender) return;
            _events?.Ui.Raise(UiSound.ButtonClick);
            Apply(_hero.Race, !_hero.IsFemale);
        }

        private void CycleRace(int dir)
        {
            if (Preview) return;
            _events?.Ui.Raise(UiSound.ButtonClick);
            Apply(CharacterIdentity.Cycle(_hero.Race, _hero.IsFemale, dir), _hero.IsFemale);
        }

        private void Apply(Race race, bool female)
        {
            // mainmenu_ui_new_char_next_gender clears the biography even on a refused toggle.
            _hero.SetBackground(_tables.Backgrounds?.Find(0));
            if (CharacterIdentity.Available(race, female))
            {
                _hero.SetRaceAndGender(race, female);
                _hero.Portrait = -1;
            }
            RefilterPortraits();
            Refresh();
        }

        private void CycleBackground(int dir)
        {
            if (Preview) return;
            _events?.Ui.Raise(UiSound.ButtonClick);
            IReadOnlyList<BackgroundLibrary.Background> all = _tables.Backgrounds?.All;
            if (all == null || all.Count == 0) return;

            var legal = new List<BackgroundLibrary.Background>();
            foreach (BackgroundLibrary.Background b in all)
                if (b.IsLegalFor(_hero.Race, _hero.IsFemale)) legal.Add(b);
            if (legal.Count == 0) return;

            int cur = _hero.Background != null ? legal.IndexOf(_hero.Background) : -1;
            int next = cur < 0 ? 0 : (cur + dir + legal.Count) % legal.Count;
            _hero.SetBackground(legal[next]);
            Refresh();
        }

        private void RefilterPortraits()
        {
            _gallery.Select(_hero.Race, _hero.IsFemale, _portraits);
            _portraitIdx = Mathf.Max(0, _portraits.IndexOf(_hero.Portrait));
            CommitPortrait();
        }

        private void CyclePortrait(int dir)
        {
            if (Preview)
            {
                _events?.Ui.Raise(UiSound.ButtonClick);
                ShowPregen(1 + (_previewIndex - 1 + dir + _creation.PregenCount) % _creation.PregenCount);
                return;
            }
            if (_portraits.Count == 0) return;
            _events?.Ui.Raise(UiSound.ButtonClick);
            _portraitIdx = (_portraitIdx + dir + _portraits.Count) % _portraits.Count;
            CommitPortrait();
        }

        private void CommitPortrait()
        {
            int id = _portraits.Count == 0 ? -1 : _portraits[_portraitIdx];
            _hero.Portrait = id;
            if (!_portrait) return;
            _portrait.sprite = id < 0 ? null : _gallery.Find(id, isLarge: true);
            _portrait.enabled = _portrait.sprite;
        }

        // ── readout ───────────────────────────────────────────────────────────────────────────────────

        private void Refresh()
        {
            if (_demo == null) return;
            if (_statsTitle != null) _statsTitle.text = _texts.Menu(739).Trim();
            if (_genderText != null)
                _genderText.text = _texts.Menu(740 + (_hero.IsFemale ? 0 : 1)).Trim();
            if (_raceText != null)
                _raceText.text = _texts.Menu(720 + (int)_hero.Race).Trim();

            BackgroundLibrary.Background bg = _hero.Background;
            if (_bgText != null) _bgText.text = bg?.Name ?? "None";

            RefreshDescription();

            PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (pc == null) return;
            for (int i = 0; i < _statValues.Length && i < CritterStats.BasicCount; i++)
                if (_statValues[i] != null)
                    _statValues[i].text = pc.Stats.Effective((Stat)i).ToString();
            for (int i = 0; i < _derivedValues.Length; i++)
                if (_derivedValues[i]) _derivedValues[i].text = StatLevels.Of(pc.Body, 8 + i).ToString();
        }

        private void RefreshDescription()
        {
            if (!_demo || !_descTitle || !_descBody) return;
            int gender = _hero.IsFemale ? 0 : 1;
            BackgroundLibrary.Background bg = _hero.Background;
            bool race = _description != Description.Gender
                        && (_description == Description.Race || bg == null || bg.DescriptionId <= 1000);
            _descTitle.text = race ? _texts.Menu(745).Trim() : "";
            _descBody.text = race ? _texts.Menu(770 + 2 * (int)_hero.Race + gender).Trim()
                : _description == Description.Gender ? _texts.Menu(742 + gender).Trim() : bg.Body;
            RectTransform panel = _descBody.rectTransform;
            panel.anchoredPosition = new Vector2(358, race ? -190 : -166);
            panel.sizeDelta = new Vector2(404, race ? 178 : 202);
        }

        private void Proceed()
        {
            _events?.Ui.Raise(UiSound.ButtonClick);
            if (Preview)
            {
                if (_creation.PregenIndex > 0) _creation.Navigate(true);
                return;
            }
            string name = _nameInput ? _nameInput.text.Trim() : "";
            if (name.Length == 0 || name == NameHint)
            {
                if (_nameInput) _nameInput.text = NameHint;
                _messages.ShowText(_texts.Menu(506));
                return;
            }
            _messages.Clear();
            _hero.SetName(name);
            _creation.Navigate(true);
        }

        private void Back()
        {
            _events?.Ui.Raise(UiSound.WindowClose);
            _creation.Navigate(false);
        }
    }
}
