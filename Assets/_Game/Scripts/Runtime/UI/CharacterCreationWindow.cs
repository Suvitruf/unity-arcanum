using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Character;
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

        [Inject(true)] private World.ArcanumSectorDemo _demo;
        [Inject(true)] private LocalPlayer _localPlayer;
        [Inject(true)] private DatVirtualFileSystem _vfs;
        [Inject(true)] private UiSpriteProvider _sprites;
        [Inject(true)] private GameEvents _events;

        private MesFile _mainMenuMes;                       // 500 name hint, 720+race, 740+gender, 770+desc
        private readonly List<int> _portraits = new List<int>();
        private int _portraitIdx;
        private Description _description;
        private string _previousName;
        private string NameHint => _mainMenuMes?.Get(500)?.Trim() ?? "Choose Name";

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
                _nameInput.onSelect.AddListener(value =>
                {
                    _previousName = value;
                    _nameInput.text = "";
                });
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
            if (_mainMenuMes == null && _vfs != null && _vfs.Exists("mes/mainmenu.mes"))
                _mainMenuMes = MesReader.Read(_vfs.ReadAllBytes("mes/mainmenu.mes"));
            if (StatLabels != null && _vfs != null && _vfs.Exists("mes/stat.mes"))
            {
                MesFile stats = MesReader.Read(_vfs.ReadAllBytes("mes/stat.mes"));
                for (int i = 0; i < StatLabels.Length; i++)
                    if (StatLabels[i]) StatLabels[i].text = stats.Get(500 + i) + ":";
            }

            CustomArt.SetActive(!Preview);
            PregenArt.SetActive(Preview);
            _nameInput.interactable = !Preview;
            _raceNext.gameObject.SetActive(!Preview);
            _racePrev.gameObject.SetActive(!Preview);
            _bgNext.gameObject.SetActive(!Preview);
            _bgPrev.gameObject.SetActive(!Preview);
            _genderNext.gameObject.SetActive(!Preview && _demo.CanSelectGender);
            _genderPrev.gameObject.SetActive(!Preview && _demo.CanSelectGender);
            _description = Description.Background;
            if (Preview)
            {
                ShowPregen(1);
                return;
            }
            _doneBtn.interactable = true;
            if (_nameInput != null)
            {
                string name = _demo != null ? _demo.PlayerName : null;
                _nameInput.text = string.IsNullOrEmpty(name) ? NameHint : name;
            }
            RefilterPortraits();
            Refresh();
        }

        // ── steppers ──────────────────────────────────────────────────────────────────────────────────

        protected override void OnHide()
        {
            Preview = false;
        }

        private void ShowPregen(int index)
        {
            _previewIndex = index;
            bool available = _demo.PreviewPregen(index);
            _doneBtn.interactable = available;
            _nameInput.SetTextWithoutNotify(available ? _demo.PlayerName : "");
            _portrait.sprite = available ? _demo.PortraitSprite(_demo.PlayerPortrait, large: true) : null;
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
            if (Preview || !_demo.CanSelectGender) return;
            _events?.Ui.Raise(UiSound.ButtonClick);
            Apply(_demo.PlayerRace, !_demo.PlayerFemale);
        }

        private void CycleRace(int dir)
        {
            if (Preview) return;
            _events?.Ui.Raise(UiSound.ButtonClick);
            Apply(CharacterIdentity.Cycle(_demo.PlayerRace, _demo.PlayerFemale, dir), _demo.PlayerFemale);
        }

        private void Apply(Race race, bool female)
        {
            // mainmenu_ui_new_char_next_gender clears the biography even on a refused toggle.
            _demo.SetPlayerBackground(_demo.Backgrounds?.Find(0));
            if (CharacterIdentity.Available(race, female))
            {
                _demo.SetPlayerRaceGender(race, female);
                _demo.SetPlayerPortrait(-1);
            }
            RefilterPortraits();
            Refresh();
        }

        private void CycleBackground(int dir)
        {
            if (Preview) return;
            _events?.Ui.Raise(UiSound.ButtonClick);
            IReadOnlyList<BackgroundLibrary.Background> all = _demo?.Backgrounds?.All;
            if (all == null || all.Count == 0) return;

            var legal = new List<BackgroundLibrary.Background>();
            foreach (BackgroundLibrary.Background b in all)
                if (b.IsLegalFor(_demo.PlayerRace, _demo.PlayerFemale)) legal.Add(b);
            if (legal.Count == 0) return;

            int cur = _demo.PlayerBackground != null ? legal.IndexOf(_demo.PlayerBackground) : -1;
            int next = cur < 0 ? 0 : (cur + dir + legal.Count) % legal.Count;
            _demo.SetPlayerBackground(legal[next]);
            Refresh();
        }

        private void RefilterPortraits()
        {
            _demo.Portraits.Select(_demo.PlayerRace, _demo.PlayerFemale, _portraits);
            _portraitIdx = Mathf.Max(0, _portraits.IndexOf(_demo.PlayerPortrait));
            CommitPortrait();
        }

        private void CyclePortrait(int dir)
        {
            if (Preview)
            {
                _events?.Ui.Raise(UiSound.ButtonClick);
                ShowPregen(1 + (_previewIndex - 1 + dir + _demo.PregenCount) % _demo.PregenCount);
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
            _demo.SetPlayerPortrait(id);
            if (!_portrait) return;
            _portrait.sprite = id < 0 ? null : _demo.PortraitSprite(id, large: true);
            _portrait.enabled = _portrait.sprite;
        }

        // ── readout ───────────────────────────────────────────────────────────────────────────────────

        private void Refresh()
        {
            if (_demo == null) return;
            if (_statsTitle != null) _statsTitle.text = _mainMenuMes?.Get(739)?.Trim() ?? "Initial Stats";
            if (_genderText != null)
                _genderText.text = _mainMenuMes?.Get(740 + (_demo.PlayerFemale ? 0 : 1))?.Trim()
                                   ?? (_demo.PlayerFemale ? "Female" : "Male");
            if (_raceText != null)
                _raceText.text = _mainMenuMes?.Get(720 + (int)_demo.PlayerRace)?.Trim()
                                 ?? _demo.PlayerRace.ToString();

            BackgroundLibrary.Background bg = _demo.PlayerBackground;
            if (_bgText != null) _bgText.text = bg?.Name ?? "None";

            RefreshDescription();

            PlayerCharacter pc = _localPlayer != null ? _localPlayer.Character : null;
            if (pc == null) return;
            for (int i = 0; i < _statValues.Length && i < CritterStats.BasicCount; i++)
                if (_statValues[i] != null)
                    _statValues[i].text = pc.Stats.Effective((Stat)i).ToString();
            for (int i = 0; i < _derivedValues.Length; i++)
                if (_derivedValues[i]) _derivedValues[i].text = _demo.StatLevel(pc.Body, 8 + i).ToString();
        }

        private void RefreshDescription()
        {
            if (!_demo || !_descTitle || !_descBody) return;
            int gender = _demo.PlayerFemale ? 0 : 1;
            BackgroundLibrary.Background bg = _demo.PlayerBackground;
            bool race = _description != Description.Gender
                        && (_description == Description.Race || bg == null || bg.DescriptionId <= 1000);
            _descTitle.text = race ? _mainMenuMes?.Get(745)?.Trim() : "";
            _descBody.text = race ? _mainMenuMes?.Get(770 + 2 * (int)_demo.PlayerRace + gender)?.Trim()
                : _description == Description.Gender ? _mainMenuMes?.Get(742 + gender)?.Trim() : bg.Body;
            RectTransform panel = _descBody.rectTransform;
            panel.anchoredPosition = new Vector2(358, race ? -190 : -166);
            panel.sizeDelta = new Vector2(404, race ? 178 : 202);
        }

        private void Proceed()
        {
            _events?.Ui.Raise(UiSound.ButtonClick);
            if (Preview)
            {
                if (_demo.PregenIndex > 0) _demo.NavigateCreation(true);
                return;
            }
            string name = _nameInput ? _nameInput.text.Trim() : "";
            if (name.Length == 0 || name == NameHint)
            {
                if (_nameInput) _nameInput.text = NameHint;
                _demo.ShowHudText(_mainMenuMes?.Get(506) ?? "You must choose a name.");
                return;
            }
            _demo.ClearHudMessage();
            _demo.SetPlayerName(name);
            _demo.NavigateCreation(true);
        }

        private void Back()
        {
            _events?.Ui.Raise(UiSound.WindowClose);
            _demo.NavigateCreation(false);
        }
    }
}
