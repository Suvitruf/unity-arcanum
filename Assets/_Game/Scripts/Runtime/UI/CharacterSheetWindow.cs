using ApanasikDI;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    public enum CharacterSheetMode { Create, Active, Passive, Revisit }

    /// <summary>
    /// The character sheet over the engine's charedit background (interface art #22) — layout from
    /// charedit_ui.c (see the builder). Shows the header (name/level/XP/unspent points), the 8 primary
    /// stats (green/red when effective ≠ base, like the engine's morph15 colouring), HP/fatigue, the
    /// derived secondary stats + resistances, alignment, and the skills sub-panel (4 groups × 4 rows with
    /// gauge bars). Unspent character points are spent here with the engine "+" buttons
    /// (<see cref="Advancement"/> rules).
    /// </summary>
    public sealed class CharacterSheetWindow : BaseWindow, IScrollHandler
    {
        [SerializeField] private TMP_Text _nameText;       // header block (engine stru_5C8150)
        [SerializeField] private TMP_Text _levelValue;
        [SerializeField] private TMP_Text _xpValue;
        [SerializeField] private TMP_Text _unspentValue;
        [SerializeField] private TMP_Text _raceText;
        [SerializeField] private TMP_Text _genderText;

        [SerializeField] private TMP_Text[] _statValues = new TMP_Text[8]; // STAT_* order (STR..CHA)
        [SerializeField] private Button[] _statPlus = new Button[8];       // engine art 24 spend buttons
        [SerializeField] private Button[] StatMinus = new Button[8];
        [SerializeField] private Button[] PoolPlus = new Button[2];
        [SerializeField] private Button[] PoolMinus = new Button[2];
        [SerializeField] private Button[] SkillMinus = new Button[4];
        [SerializeField] private Button[] DegreeUndo = new Button[7];
        [SerializeField] private TMP_Text _hpValue;
        [SerializeField] private TMP_Text _fatigueValue;
        [SerializeField] private TMP_Text[] _derivedValues = new TMP_Text[8]; // carry/dmg/AC/speed | heal/poison/reaction/followers
        [SerializeField] private TMP_Text[] _resistValues = new TMP_Text[5];  // Normal/Magic/Fire/Poison/Electrical rows
        [SerializeField] private TMP_Text _alignmentValue;
        [SerializeField] private Image _portrait;
        [SerializeField] private Image AlignmentNeedle, AptitudeSlider;
        [SerializeField] private TMP_Text Age, MagicValue, TechnologyValue;
        [SerializeField] private Image[] Hints;
        [SerializeField] private TMP_Text DerivedTitle, ResistanceTitle, Expertise;
        [SerializeField] private Image DisciplineGlyph;
        private static readonly int[] StatHints = { 109, 111, 110, 112, 113, 115, 114, 116 };
        private static readonly int[] StatDenials = { 32, 33, 34, 35, 26, 37, 36, 38 };
        [SerializeField] private GameObject LensView;
        [SerializeField] private Button LensClose, PreviousFollower, NextFollower;

        private bool IsGameplay => Mode == CharacterSheetMode.Active || Mode == CharacterSheetMode.Passive;
        private bool _showingHint;


        [SerializeField] private GameObject _skillsPanel;  // the sub-pages at (503,63); one visible at a time
        [SerializeField] private GameObject _spellsPanel;
        [SerializeField] private GameObject _techPanel;
        [SerializeField] private Button _pageSkillsBtn;    // top tab circles (charedit arts 34/35/36)
        [SerializeField] private Button _pageSpellsBtn;
        [SerializeField] private Button _pageTechBtn;
        [SerializeField] private Button PageScheme, SchemeUp, SchemeDown;
        [SerializeField] private GameObject SchemePanel;
        [SerializeField] private Scrollbar SchemeScroll;
        [SerializeField] private TMP_Text SchemeHeader;
        [SerializeField] private TMP_Text[] SchemeLabels;
        [SerializeField] private Button[] SchemeRows;
        private int _schemeTop;

        [SerializeField] private Button[] _skillGroupBtns = new Button[4]; // Combat/Thieving/Social/Tech tabs (art 302–305)
        [SerializeField] private TMP_Text[] _skillNames = new TMP_Text[4]; // the 4 visible rows of the chosen group
        [SerializeField] private TMP_Text[] _skillValues = new TMP_Text[4];
        [SerializeField] private Image[] _skillGauges = new Image[4];      // art 623 fill, 0..20 ranks
        [SerializeField] private Button[] _skillPlus = new Button[4];      // art 624 spend buttons

        [SerializeField] private Button[] _collegeBtns = new Button[16];      // spells page: college tabs (s_* icons)
        [SerializeField] private UiSpriteRef[] _collegeArts = new UiSpriteRef[16]; // frame 1 = selected
        [SerializeField] private TMP_Text[] _spellNames = new TMP_Text[5];    // the chosen college's 5 spells
        [SerializeField] private TMP_Text[] _spellMinLevels = new TMP_Text[5];
        private AdvancementSnapshot _opening;
        [SerializeField] private Button[] SpellUndo = new Button[5];
        [SerializeField] private Button[] _spellLearn = new Button[5];        // art 647 buy buttons
        [SerializeField] private Image[] _spellIcons = new Image[5];          // known spells' icons in the slots

        [SerializeField] private Button[] _disciplineBtns = new Button[8];    // tech page: discipline tabs (arts 306–313)
        [SerializeField] private UiSpriteRef[] _disciplineArts = new UiSpriteRef[8]; // frame 1 = selected
        [SerializeField] private TMP_Text _techHeader;                        // discipline name and degree
        [SerializeField] private TMP_Text[] _degreeTexts = new TMP_Text[7];   // Novice..Doctorate rows
        [SerializeField] private Image[] _degreeIcons = new Image[7];         // held degrees' icons
        [SerializeField] private Button[] _degreeLearn = new Button[7];       // art 647 buy buttons

        [Inject(true)] private DatVirtualFileSystem _vfs; // tech.mes names/blurbs
        [Inject(true)] private UiSpriteProvider _sprites;
        [Inject(true)] private World.ArcanumSectorDemo _demo;

        private int _skillGroup; // 0 Combat, 1 Thieving, 2 Social (BasicSkill 4-blocks), 3 = the tech skills
        private int _college;    // spells page: the selected MagickCollege
        private int _tech;       // tech page: the selected TechDiscipline
        private MesFile _techMes; // mes/tech.mes: disciplines 0–7, degrees 8–15, degree blurbs 24 + tech·8 + degree
        public CharacterSheetMode Mode { get; private set; }
        public Critter Subject { get; private set; }
        private bool CanEdit => Mode != CharacterSheetMode.Passive && Subject is PlayerCharacter;

        internal static CharacterSheetWindow Open(WindowsManager windows, Critter subject,
            CharacterSheetMode mode, AdvancementSnapshot opening = null)
        {
            if (!windows || subject == null) return null;
            bool pregame = mode == CharacterSheetMode.Create || mode == CharacterSheetMode.Revisit;
            if (pregame != windows.InCharacterCreation) return null;
            if (mode == CharacterSheetMode.Revisit && opening == null) return null;
            if (windows.TryGetOpenWindow(out CharacterSheetWindow open)) open.Close();
            return windows.OpenWindow<CharacterSheetWindow>(sheet =>
            {
                sheet.Subject = subject;
                sheet.Mode = mode;
                sheet._opening = opening ?? new AdvancementSnapshot(subject);
            });
        }

        private void ResetCreationDamage()
        {
            if (Mode != CharacterSheetMode.Create || Subject == null) return;
            Subject.Stats.HpDamage = 0;
            Subject.Stats.FatigueDamage = 0;
        }

        protected override void OnHide()
        {
            ResetCreationDamage();
            ClearHint();
            if (IsGameplay && _demo) _demo.EndCharacterFocus();
            LensView.SetActive(false);
            Subject = null;
            _opening = null;
        }

        protected override void OnDestroyed()
        {
            if (Subject != null && IsGameplay && _demo) _demo.EndCharacterFocus();
        }

        protected override void OnUpdate()
        {
            if (IsGameplay && (Subject == null || !Subject.Body)) Close();
        }

        private void CycleFollower(bool next)
        {
            if (!IsShown || Mode != CharacterSheetMode.Passive) return;
            Critter other = _demo.AdjacentFollower(Subject, next);
            if (other == null || other == Subject) return;
            Subject = other;
            _opening = new AdvancementSnapshot(other);
            ShowSubject();
        }

        private void ClearHint()
        {
            if (_showingHint && _demo) _demo.ClearHudMessage();
            _showingHint = false;
        }

        private void BindHint(Graphic target, System.Func<HudMessage> message)
        {
            if (!target) return;
            target.raycastTarget = true;
            target.gameObject.AddComponent<UiHover>().Changed += show =>
            {
                if (!show) ClearHint();
                else if (Subject != null && _demo) _showingHint = _demo.ShowHudMessage(message());
            };
        }

        private void Deny(int line)
        {
            _showingHint = false;
            _demo.ShowHudWarning(_demo.SheetLine(line));
        }

        protected override void OnInit()
        {
            LensClose.onClick.AddListener(() => { if (IsGameplay) Close(); });
            PreviousFollower.onClick.AddListener(() => CycleFollower(false));
            NextFollower.onClick.AddListener(() => CycleFollower(true));
            for (int i = 0; i < Hints.Length; i++)
            {
                int line = 100 + i;
                BindHint(Hints[i], () => _demo.SheetHint(line));
            }
            for (int i = 0; i < _statPlus.Length; i++)
            {
                int stat = i;
                BindHint(_statPlus[i].image, () => _demo.SheetHint(StatHints[stat]));
                BindHint(StatMinus[i].image, () => _demo.SheetHint(StatHints[stat]));
                if (_statPlus[i]) _statPlus[i].onClick.AddListener(() => ChangeStat((Stat)stat, true));
                if (StatMinus[i]) StatMinus[i].onClick.AddListener(() => ChangeStat((Stat)stat, false));
            }
            for (int i = 0; i < PoolPlus.Length; i++)
            {
                bool fatigue = i == 1;
                BindHint(PoolPlus[i].image, () => _demo.SheetHint(fatigue ? 107 : 106));
                BindHint(PoolMinus[i].image, () => _demo.SheetHint(fatigue ? 107 : 106));
                if (PoolPlus[i]) PoolPlus[i].onClick.AddListener(() => ChangePool(fatigue, true));
                if (PoolMinus[i]) PoolMinus[i].onClick.AddListener(() => ChangePool(fatigue, false));
            }
            for (int i = 0; i < _skillGroupBtns.Length; i++)
            {
                int group = i;
                if (_skillGroupBtns[i] != null) _skillGroupBtns[i].onClick.AddListener(() => { _skillGroup = group; Refresh(); });
            }
            for (int i = 0; i < _skillPlus.Length; i++)
            {
                int row = i;
                HudMessage SkillHelp() => _demo.SkillHint(Subject, _skillGroup * 4 + row);
                BindHint(_skillNames[row], SkillHelp);
                BindHint(_skillGauges[row], SkillHelp);
                BindHint(_skillPlus[row].image, SkillHelp);
                BindHint(SkillMinus[row].image, SkillHelp);
                if (_skillPlus[i]) _skillPlus[i].onClick.AddListener(() => ChangeSkill(row, true));
                if (SkillMinus[i]) SkillMinus[i].onClick.AddListener(() => ChangeSkill(row, false));
            }
            if (_pageSkillsBtn != null) _pageSkillsBtn.onClick.AddListener(() => ShowPage(0));
            if (_pageSpellsBtn != null) _pageSpellsBtn.onClick.AddListener(() => ShowPage(1));
            if (_pageTechBtn != null) _pageTechBtn.onClick.AddListener(() => ShowPage(2));
            if (PageScheme) PageScheme.onClick.AddListener(() => ShowPage(3));
            if (SchemeUp) SchemeUp.onClick.AddListener(() => ScrollSchemes(_schemeTop - 1));
            if (SchemeDown) SchemeDown.onClick.AddListener(() => ScrollSchemes(_schemeTop + 1));
            if (SchemeScroll) SchemeScroll.onValueChanged.AddListener(value => ScrollSchemes(Mathf.RoundToInt(value * LastSchemeTop)));
            for (int i = 0; SchemeRows != null && i < SchemeRows.Length; i++)
            {
                int row = i;
                SchemeRows[i].onClick.AddListener(() => SelectScheme(row));
                SchemeRows[i].gameObject.AddComponent<UiHover>().Changed += show =>
                    SchemeLabels[row].color = show ? new Color(0.55f, 0.8f, 1f) : Color.white;
            }
            for (int i = 0; i < _collegeBtns.Length; i++)
            {
                int college = i;
                if (!_collegeBtns[i]) continue;
                _collegeBtns[i].gameObject.AddComponent<UiHover>().Changed += show =>
                {
                    if (_demo) _demo.HoverCollege(college, show);
                };
                _collegeBtns[i].onClick.AddListener(() => { _college = college; Refresh(); });
            }
            for (int i = 0; i < _spellLearn.Length; i++)
            {
                int row = i;
                if (_spellLearn[i]) _spellLearn[i].onClick.AddListener(() => LearnSpell(row));
                if (SpellUndo[i]) SpellUndo[i].onClick.AddListener(() => UndoSpell(row));
                BindSpellHint(_spellNames[i], row);
                BindSpellHint(_spellMinLevels[i], row);
            }
            for (int i = 0; i < _disciplineBtns.Length; i++)
            {
                int tech = i;
                BindHint(_disciplineBtns[i].image, () => _demo.TechMessage(tech));
                if (_disciplineBtns[i] != null) _disciplineBtns[i].onClick.AddListener(() => { _tech = tech; Refresh(); });
            }
            for (int i = 0; i < _degreeLearn.Length; i++)
            {
                int row = i;
                HudMessage DegreeHelp() => _demo.DegreeMessage(_tech, row + 1);
                BindHint(_degreeTexts[i], DegreeHelp);
                BindHint(_degreeIcons[i], DegreeHelp);
                BindHint(_degreeLearn[i].image, DegreeHelp);
                BindHint(DegreeUndo[i].image, DegreeHelp);
                if (_degreeLearn[i]) _degreeLearn[i].onClick.AddListener(() => ChangeDegree(row, true));
                if (DegreeUndo[i]) DegreeUndo[i].onClick.AddListener(() => ChangeDegree(row, false));
            }
        }

        private void ShowPage(int page) // 0 = skills, 1 = spells, 2 = tech, 3 = schemes
        {
            ClearHint();
            if (_skillsPanel != null) _skillsPanel.SetActive(page == 0);
            if (_spellsPanel != null) _spellsPanel.SetActive(page == 1);
            if (_techPanel != null) _techPanel.SetActive(page == 2);
            if (SchemePanel) SchemePanel.SetActive(page == 3);
            Refresh();
        }

        protected override void OnShow()
        {
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites); // background + button art
            foreach (Button b in _statPlus) SizeToArt(b);
            foreach (Button b in StatMinus) SizeToArt(b);
            foreach (Button b in PoolPlus) SizeToArt(b);
            foreach (Button b in PoolMinus) SizeToArt(b);
            foreach (Button b in SkillMinus) SizeToArt(b);
            foreach (Button b in DegreeUndo) SizeToArt(b);
            foreach (Button b in _skillPlus) SizeToArt(b);
            foreach (Button b in _skillGroupBtns) SizeToArt(b);
            ResetCreationDamage();
            foreach (Button b in SpellUndo) SizeToArt(b);
            foreach (Button b in _spellLearn) SizeToArt(b);
            foreach (Button b in _degreeLearn) SizeToArt(b);
            SizeToArt(_pageSkillsBtn);
            SizeToArt(_pageSpellsBtn);
            SizeToArt(_pageTechBtn);
            SizeToArt(PageScheme);
            SizeToArt(SchemeUp);
            SizeToArt(SchemeDown);
            if (_techMes == null && _vfs != null && _vfs.Exists("mes/tech.mes"))
                _techMes = MesReader.Read(_vfs.ReadAllBytes("mes/tech.mes"));
            SizeToArt(PreviousFollower);
            SizeToArt(NextFollower);
            ShowSubject();
        }

        private void ShowSubject()
        {
            bool cycle = Mode == CharacterSheetMode.Passive && _demo.AdjacentFollower(Subject, true) != null;
            PreviousFollower.gameObject.SetActive(cycle);
            NextFollower.gameObject.SetActive(cycle);
            if (IsGameplay) _demo.FocusCharacter(Subject.Body);
            LensView.SetActive(IsGameplay);
            LensClose.gameObject.SetActive(IsGameplay);
            _skillGroup = _tech = _college = _schemeTop = 0;
            RefreshIdentity();
            ShowPage(0);
        }

        private void RefreshIdentity()
        {
            var body = Subject.Body;
            bool player = Subject is PlayerCharacter;
            bool details = player || body && !AiKos.IsMonstrous(body);
            _nameText.text = body ? body.DisplayName : "";
            _raceText.text = details ? $"{_demo.SheetLine(4)}: {_demo.StatLine(30 + _demo.StatLevel(body, 27))}" : "";
            string gender = _demo.StatLine(28 + _demo.StatLevel(body, 26));
            _genderText.text = details ? $"{_demo.SheetLine(5)}: {gender}" : "";
            DerivedTitle.text = _demo.SheetLine(7);
            ResistanceTitle.text = _demo.SheetLine(8);
            Age.text = player ? $"{_demo.SheetLine(6)}: {_demo.StatLevel(body, 25)}" : "";
            Sprite portrait = _demo.ExaminePortrait(body, out int art);
            _portrait.sprite = portrait ? portrait : _sprites?.GetInterfaceSprite(art);
            _portrait.enabled = _portrait.sprite;
        }

        private void Gauge(Image image, int art, int frame, int x, int y, bool hotspot)
        {
            image.sprite = _sprites?.GetInterfaceSprite(art, frame);
            image.enabled = image.sprite;
            if (!image.sprite) return;
            Vector2 point = hotspot ? _sprites.Hotspot(image.sprite) : Vector2.zero;
            image.rectTransform.anchoredPosition = new Vector2(x - point.x, point.y - y);
            image.SetNativeSize();
        }

        private void Refresh()
        {
            Critter pc = Subject;
            if (pc == null) return;
            CritterStats s = pc.Stats;

            _levelValue.text = $"{_demo.SheetLine(1)}: {pc.Level}";
            _xpValue.text = $"{_demo.SheetLine(2)}: {_demo.RemainingExperience(pc)}";
            _unspentValue.text = $"{_demo.SheetLine(0)}: {pc.UnspentPoints}";
            _unspentValue.color = pc.UnspentPoints > 0 ? new Color(1f, 0.85f, 0f) : Color.white;
            for (int i = 0; i < 8; i++)
            {
                var stat = (Stat)i;
                int eff = s.Effective(stat), bas = s.Base(stat);
                if (_statValues[i] != null)
                {
                    _statValues[i].text = eff.ToString();
                    // The engine's morph15 colouring: green when buffed, red when debuffed, white otherwise.
                    int change = s.SheetAdjustment(stat);
                    _statValues[i].color = change > 0 ? new Color(0.4f, 1f, 0.4f)
                                        : change < 0 ? new Color(1f, 0.4f, 0.4f) : Color.white;
                }
                if (StatMinus[i]) StatMinus[i].gameObject.SetActive(CanEdit && bas > _opening.Stats[i]);
                if (_statPlus[i] != null)
                    _statPlus[i].gameObject.SetActive(CanEdit);
            }

            foreach (Button button in PoolPlus)
                if (button) button.gameObject.SetActive(CanEdit);
            if (PoolMinus[0]) PoolMinus[0].gameObject.SetActive(CanEdit && s.HpPts > _opening.HpPoints);
            if (PoolMinus[1]) PoolMinus[1].gameObject.SetActive(CanEdit && s.FatiguePts > _opening.FatiguePoints);
            if (_hpValue) _hpValue.text = s.MaxHp.ToString();
            if (_fatigueValue) _fatigueValue.text = s.MaxFatigue.ToString();

            for (int i = 0; i < _derivedValues.Length; i++)
                SetDerived(i, _demo.StatLine(8 + i), _demo.StatLevel(pc.Body, 8 + i));

            // Resistances in the engine's display order: Normal, Magic, Fire, Poison, Electrical.
            int[] resistTypes = { 0, 4, 1, 3, 2 }; // RESISTANCE_TYPE_* per row
            for (int i = 0; i < _resistValues.Length; i++)
                if (_resistValues[i] != null)
                    _resistValues[i].text = $"{_demo.SheetLine(12 + i)}: {CombatStats.Resistance(pc, resistTypes[i])}";

            int alignment = _demo.StatLevel(pc.Body, 19) / 10;
            _alignmentValue.text = alignment.ToString();
            int aptitude = Mathf.Clamp(_demo.StatLevel(pc.Body, 16), -100, 100);
            MagicValue.text = Mathf.Max(0, aptitude).ToString();
            TechnologyValue.text = Mathf.Max(0, -aptitude).ToString();
            Gauge(AlignmentNeedle, 254, alignment / 10 + 10, 56, 181, true);
            Gauge(AptitudeSlider, 255, 0, 775, 221 - aptitude * 128 / 100, false);

            RefreshSkills(pc);
            RefreshSpells(pc);
            RefreshTech(pc);
            RefreshSchemes();
        }

        private int LastSchemeTop => Mathf.Max(0, _demo.AutoLevelSchemes.Named.Count - SchemeRows.Length);

        public void OnScroll(PointerEventData eventData)
        {
            if (!SchemePanel || !SchemePanel.activeSelf || eventData.scrollDelta.y == 0) return;
            ScrollSchemes(_schemeTop + (eventData.scrollDelta.y < 0 ? 1 : -1));
            eventData.Use();
        }

        private void ScrollSchemes(int index)
        {
            if (!_demo || _demo.AutoLevelSchemes == null) return;
            _schemeTop = Mathf.Clamp(index, 0, LastSchemeTop);
            RefreshSchemes();
        }

        private void SelectScheme(int row)
        {
            if (!CanEdit || !Subject.Body || !SchemePanel.activeSelf) return;
            var choices = _demo.AutoLevelSchemes.Named;
            if (_schemeTop + row >= choices.Count) return;
            Subject.Body.AutoLevelScheme = choices[_schemeTop + row];
            RefreshSchemes();
        }

        private void RefreshSchemes()
        {
            if (!SchemePanel || !SchemePanel.activeSelf || Subject == null || !_demo || _demo.AutoLevelSchemes == null) return;
            var schemes = _demo.AutoLevelSchemes;
            int last = LastSchemeTop;
            int scheme = Subject.Body ? Subject.Body.AutoLevelScheme : 0;
            SchemeHeader.text = schemes.Name(scheme) ?? "";
            SchemeUp.interactable = _schemeTop > 0;
            SchemeDown.interactable = _schemeTop < last;
            SchemeScroll.numberOfSteps = last + 1;
            SchemeScroll.size = last == 0 ? 1f : (float)SchemeRows.Length / schemes.Named.Count;
            SchemeScroll.SetValueWithoutNotify(last == 0 ? 0f : (float)_schemeTop / last);
            for (int row = 0; row < SchemeRows.Length; row++)
            {
                int index = _schemeTop + row;
                bool visible = index < schemes.Named.Count;
                SchemeRows[row].gameObject.SetActive(visible);
                SchemeRows[row].interactable = CanEdit;
                if (visible) SchemeLabels[row].text = schemes.Name(schemes.Named[index]);
            }
        }

        // The icon of a held degree: ONE art for each discipline, repeated on every held row. The table
        // (retail 0x5C8FA8 = 653, 649, 650, 651, 652, 654, 655, 656) is indexed by the selected
        // DISCIPLINE (0x55C2E3-0x55C2F0; arcanum-ce's own code does the same at charedit_ui.c:2325,
        // though its labels name degrees): TTI_Herb, _Chem, _Electric, _Explosives, _Gun, _Mechanical,
        // _Smithy, _Theru.
        private static readonly int[] DisciplineIconArt = { 653, 649, 650, 651, 652, 654, 655, 656 };

        // The seven degrees of the selected discipline show the schematic
        // product and component names. Buying follows tech_degree_inc.
        private void RefreshTech(Critter pc)
        {
            if (_techPanel == null || !_techPanel.activeSelf) return;
            int held = pc.TechDegrees[_tech];
            for (int i = 0; i < _disciplineArts.Length; i++)
            {
                if (_disciplineArts[i] == null) continue;
                _disciplineArts[i].Frame = i == _tech ? 1 : 0;
                if (_sprites != null) _disciplineArts[i].Apply(_sprites);
            }

            if (_techHeader != null)
            {
                string discipline = _techMes?.Get(_tech) ?? ((TechDiscipline)_tech).ToString();
                string degree = _techMes?.Get(8 + held) ?? held.ToString();
                _techHeader.text = $"{discipline} {degree}";
                Expertise.text = Advancement.TechLevelPct(pc, (TechDiscipline)_tech).ToString();
                DisciplineGlyph.sprite = _sprites?.GetGlyphSprite(300, (char)('1' + _tech));
                DisciplineGlyph.enabled = DisciplineGlyph.sprite;
            }

            for (int row = 0; row < 7; row++)
            {
                int degree = row + 1; // row 0 = Novice .. row 6 = Doctorate
                if (_degreeTexts[row] != null)
                {
                    _degreeTexts[row].text = _demo.DegreeLines(_tech, degree);
                    _degreeTexts[row].color = degree <= held ? Color.white
                        : degree == held + 1 ? new Color(1f, 0.85f, 0f)
                        : new Color(0.6f, 0.6f, 0.6f);
                }
                if (_degreeIcons[row] != null)
                {
                    Sprite icon = degree <= held && _sprites != null
                        ? _sprites.GetInterfaceSprite(DisciplineIconArt[_tech]) : null;
                    _degreeIcons[row].sprite = icon;
                    _degreeIcons[row].enabled = icon != null;
                }
                if (DegreeUndo[row]) DegreeUndo[row].gameObject.SetActive(CanEdit && degree == held && held > _opening.Degrees[_tech]);
                if (_degreeLearn[row] != null)
                {
                    _degreeLearn[row].gameObject.SetActive(CanEdit && degree == held + 1);
                    _degreeLearn[row].interactable = CanEdit;
                }
            }
        }

        private void ChangeDegree(int row, bool raise)
        {
            if (!CanEdit) return;
            int held = Subject.TechDegrees[_tech];
            if (raise && held == row)
            {
                if (!Advancement.TryRaiseTechDegree(Subject, (TechDiscipline)_tech))
                    Deny(Subject.UnspentPoints <= 0 ? 18 : 26);
            }
            else if (!raise && held == row + 1) _opening.TryUndoDegree((TechDiscipline)_tech);
            Refresh();
        }

        // Spell icon art numbers follow the college's small icon: college art N → its 5 spells are
        // N+1..N+5 (spell.c:92 spell_icons, e.g. Earth 92 → Strength of Earth 93).
        private static readonly int[] CollegeIconArt = { 11, 44, 38, 92, 50, 86, 56, 98, 62, 68, 74, 104, 110, 80, 116, 122 };

        // Spells page: the selected college's 5 spells with the engine's inks — known white, next
        // purchasable yellow, out of reach gray (charedit_ui.c:2690). Learning follows spell_add:
        // sequential level, character level tier, willpower, 1 point.
        private void RefreshSpells(Critter pc)
        {
            if (_spellsPanel == null || !_spellsPanel.activeSelf) return;
            System.Collections.Generic.IReadOnlyList<Magick.Spell> catalog = _demo != null ? _demo.SpellCatalog : null;
            int collegeLevel = Advancement.SpellCollegeLevel(pc, (Magick.MagickCollege)_college);
            for (int i = 0; i < _collegeArts.Length; i++)
            {
                if (_collegeArts[i] == null) continue;
                _collegeArts[i].Frame = i == _college ? 1 : 0;
                if (_sprites != null) _collegeArts[i].Apply(_sprites);
            }

            for (int row = 0; row < 5; row++)
            {
                Magick.Spell spell = FindSpell(catalog, _college, row + 1);
                bool next = CanEdit && spell != null && row == collegeLevel;
                bool undo = CanEdit && spell != null && row + 1 == collegeLevel && collegeLevel > _opening.Colleges[_college];
                Color ink = row < collegeLevel ? Color.white : next ? new Color(1f, 0.85f, 0f) : new Color(0.6f, 0.6f, 0.6f);
                if (_spellNames[row])
                {
                    _spellNames[row].text = spell?.Name ?? "—";
                    _spellNames[row].color = ink;
                }
                if (_spellMinLevels[row])
                {
                    _spellMinLevels[row].text = spell != null ? _demo.SpellMinimumLine(row) : "";
                    _spellMinLevels[row].color = ink;
                }
                if (_spellLearn[row]) _spellLearn[row].gameObject.SetActive(next);
                if (SpellUndo[row]) SpellUndo[row].gameObject.SetActive(undo);
                if (_spellIcons[row] != null)
                {
                    // A learned spell shows its icon in the slot (the "+" occupies the next slot, so the
                    // two never collide); unowned rows keep the empty socket.
                    bool owned = row + 1 <= collegeLevel && !undo;
                    Sprite icon = owned && _sprites != null
                        ? _sprites.GetInterfaceSprite(CollegeIconArt[_college] + 1 + row) : null;
                    _spellIcons[row].sprite = icon;
                    _spellIcons[row].enabled = icon != null;
                }
            }
        }

        private void LearnSpell(int row)
        {
            if (!CanEdit) return;
            var pc = (PlayerCharacter)Subject;
            if (pc == null || _demo == null) return;
            Magick.Spell spell = FindSpell(_demo.SpellCatalog, _college, row + 1);
            if (spell == null) return;
            if (!Advancement.TryLearnSpell(pc, spell)) _demo.SpellPurchaseError(pc, row);
            else _demo.ClearHudMessage();
            Refresh();
        }

        private void BindSpellHint(TMP_Text text, int row)
        {
            if (!text) return;
            text.raycastTarget = true;
            text.gameObject.AddComponent<UiHover>().Changed += show =>
            {
                if (_demo) _demo.HoverSpell(FindSpell(_demo.SpellCatalog, _college, row + 1), show);
            };
        }

        private void UndoSpell(int row)
        {
            if (!CanEdit || !_demo) return;
            Magick.Spell spell = FindSpell(_demo.SpellCatalog, _college, row + 1);
            if (!Advancement.TryUndoSpell((PlayerCharacter)Subject, spell, _opening.Colleges[_college])) return;
            _demo.RemoveSpellHotkeys(spell.Id);
            _demo.ClearHudMessage();
            Refresh();
        }

        private static Magick.Spell FindSpell(System.Collections.Generic.IReadOnlyList<Magick.Spell> catalog,
            int college, int level)
        {
            if (catalog == null) return null;
            foreach (Magick.Spell s in catalog)
                if (s != null && (int)s.College == college && s.Level == level)
                    return s;
            return null;
        }

        // The engine's skill groups are consecutive 4-blocks of BASIC_SKILL_* (Combat/Thieving/Social);
        // group 3 shows the 4 tech skills.
        private void RefreshSkills(Critter pc)
        {
            for (int row = 0; row < 4; row++)
            {
                int index = _skillGroup * 4 + row;
                bool basic = _skillGroup < 3;
                var skill = (BasicSkill)index;
                var tech = (TechSkill)row;
                int paid = basic ? pc.Skills.Basic(skill) : pc.Skills.Tech(tech);
                int floor = basic ? _opening.BasicSkills[index] : _opening.TechSkills[row];
                int level = basic ? Advancement.SkillLevel(pc, skill) : Advancement.SkillLevel(pc, tech);
                SkillTraining training = basic ? Advancement.Training(pc, skill) : pc.Skills.TechTraining(tech);
                string name = _demo.SkillLine(index);
                if (training != SkillTraining.None) name += $" ({_demo.SkillLine(16 + (int)training)})";
                if (SkillMinus[row]) SkillMinus[row].gameObject.SetActive(CanEdit && paid > floor);
                if (_skillNames[row]) _skillNames[row].text = name;
                if (_skillValues[row]) _skillValues[row].text = level.ToString();
                if (_skillGauges[row]) _skillGauges[row].fillAmount = level / 20f;
                if (_skillPlus[row]) _skillPlus[row].gameObject.SetActive(CanEdit);
            }
        }

        private void ChangeStat(Stat stat, bool raise)
        {
            if (!CanEdit) return;
            int value = Subject.Stats.Base(stat);
            if (raise)
            {
                if (!Advancement.TryRaiseStat(Subject, stat))
                    Deny(Subject.UnspentPoints < Advancement.StatCost(value + 1) ? 18 : 17);
            }
            else if (!_opening.TryUndoStat(stat))
            {
                int error = Advancement.RequirementFailure(Subject, stat, value - 1);
                Deny(value <= _opening.Stats[(int)stat] ? 19 : error == 0 ? 20 : error);
            }
            Refresh();
        }

        private void ChangePool(bool fatigue, bool raise)
        {
            if (!CanEdit) return;
            if (raise)
            {
                if (!Advancement.TryRaisePool(Subject, fatigue)) Deny(18);
            }
            else if (!_opening.TryUndoPool(fatigue)) Deny(19);
            Refresh();
        }

        private void ChangeSkill(int row, bool raise)
        {
            if (!CanEdit) return;
            bool basic = _skillGroup < 3;
            var skill = (BasicSkill)(_skillGroup * 4 + row);
            var tech = (TechSkill)row;
            if (raise)
            {
                bool bought = basic ? Advancement.TryRaiseBasicSkill(Subject, skill) : Advancement.TryRaiseTechSkill(Subject, tech);
                if (!bought)
                {
                    int paid = basic ? Subject.Skills.Basic(skill) : Subject.Skills.Tech(tech);
                    Stat stat = basic ? Advancement.GoverningStat(skill) : Advancement.GoverningStat(tech);
                    Deny(Subject.UnspentPoints <= 0 ? 18 : paid >= CritterSkills.MaxPoints ? 21 : StatDenials[(int)stat]);
                }
            }
            else if (!(basic ? _opening.TryUndoBasicSkill(skill) : _opening.TryUndoTechSkill(tech))) Deny(23);
            Refresh();
        }

        private void SetDerived(int index, string label, int value)
        {
            if (index < _derivedValues.Length && _derivedValues[index] != null)
                _derivedValues[index].text = $"{label}: {value}";
        }

        private static void SizeToArt(Button b)
        {
            if (!b) return;
            Image img = b.GetComponent<Image>();
            if (img && img.sprite) img.SetNativeSize();
        }
    }
}
