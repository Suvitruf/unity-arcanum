using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The schematic book (engine <c>schematic_ui.c</c>, opened by the HUD button next to the fatigue
    /// meter / key T): one schematic per page over the art-365 background — name, description, drawing,
    /// the two component slots with their expertise requirements, and the COMBINE button. Tech-discipline
    /// tabs down the right edge; Learned pages come from the crafter's tech degrees
    /// (<c>1990 + 200·tech + 10·degree</c>), Found pages from blueprints (<c>SchematicsFound</c>).
    /// Crafting is deterministic (no roll, no XP): both components leave the pack, the product(s) arrive.
    ///
    /// The buttons are the engine's (<see cref="UiArtButton"/>): the tabs are a radio group — the
    /// current discipline's stays pressed —, the arrows, the tabs and the Learned / Found pair act as
    /// they go down, COMBINE as it comes up (schematic_ui.c:797-911). What the book says goes to the
    /// interface's message window: its three answers as exclamations, its hints as feedback.
    /// </summary>
    public sealed class CraftingWindow : BaseWindow
    {
        [SerializeField] private TMP_Text _nameText;
        [SerializeField] private TMP_Text _descText;
        [SerializeField] private Image _drawing;                 // the schematic's interface art
        [SerializeField] private Image[] _slotBg = new Image[2]; // art 831 have / 830 missing; none without expertise
        [SerializeField] private Image[] _slotItem = new Image[2]; // the component's art, fitted into the slot
        [SerializeField] private TMP_Text[] _slotReq = new TMP_Text[2]; // required expertise (bare number)
        [SerializeField] private Image _readiness;               // arts 360 OK / 359 no items / 358 no expertise
        [SerializeField] private UiArtButton _combineBtn;        // art 357
        [SerializeField] private UiArtButton _prevBtn;           // art 372
        [SerializeField] private UiArtButton _nextBtn;           // art 373
        [SerializeField] private UiArtButton[] _techTabs = new UiArtButton[8];
        [SerializeField] private UiArtButton _learnedBtn;
        [SerializeField] private UiArtButton _foundBtn;
        [SerializeField] private Button _lensClose;
        [Tooltip("The discipline's picture left of the title: font 370, character '0' + the discipline of the first product.")]
        [SerializeField] private Image TechGlyph;
        [Tooltip("The discipline's picture in each component slot: font 300, character '1' + the component's discipline.")]
        [SerializeField] private Image[] SlotGlyphs = new Image[2];
        [Tooltip("The whole 99×67 rect of each component slot: the pointer on it describes the component.")]
        [SerializeField] private UiHover[] SlotHovers = new UiHover[2];

        [Inject(true)] private DatVirtualFileSystem _vfs;
        [Inject(true)] private UiSpriteProvider _sprites;
        [Inject(true)] private LocalPlayer _localPlayer;
        [Inject(true)] private ArcanumSectorDemo _demo;
        [Inject(true)] private GameEvents _events;
        [Inject(true)] private Audio.AudioService _sfx;

        private SchematicTable _schematics;
        private MesFile _textMes; // messages: 0 missing items / 1 no expertise / 2 combined / 3-5 button rollovers
        private readonly int[] _slotProto = new int[2]; // the prototype each slot currently shows (rollover)
        private static readonly Vector2 SlotSize = new Vector2(99f, 67f);
        private const int LargeIconFont = 370, SmallIconFont = 300; // schematic_ui_icons32_font / _icons17_font

        // schematic_ui_readiness: what the last redraw found, which is what COMBINE acts on (:888-906).
        private enum Readiness { Ok, NoItems, NoExpertise }

        private Readiness _ready = Readiness.NoItems;
        private static readonly Color NoExpertiseTint = new Color32(255, 204, 102, 255); // schematic_ui.c:1380
        private int _tech;        // current TechDiscipline tab
        private bool _foundView;  // false = learned pages, true = found (blueprint) pages
        private int _page;        // index into the current tech+view page list
        private int _learnedTech, _learnedPage, _foundTech, _foundPage;
        private Critter _crafter;
        private readonly List<int> _pages = new List<int>();

        public Critter Crafter => _crafter ?? (_localPlayer != null ? _localPlayer.Character : null);

        /// <summary>A script can open an NPC follower's book. Its degrees, expertise and inventory
        /// belong to that actor; only a PC has a Found-schematics list (schematic_ui.c:530–558).</summary>
        public void BindCrafter(Critter crafter)
        {
            _crafter = crafter;
            if (crafter is NpcCharacter)
            {
                _tech = _page = _learnedTech = _learnedPage = _foundTech = _foundPage = 0;
                _foundView = false;
            }
            RebuildPages();
            Render();
        }

        protected override UiSound OpenSound => UiSound.BookOpen;
        protected override UiSound CloseSound => UiSound.BookClose;

        protected override void OnInit()
        {
            if (_lensClose != null) _lensClose.onClick.AddListener(Close);
            // The arrows, the tabs and the Learned / Found pair act as they go down, COMBINE as it comes
            // up (schematic_ui.c:797-911, TIG_BUTTON_STATE_PRESSED / _RELEASED).
            if (_prevBtn) _prevBtn.Pressed += () => Turn(-1);
            if (_nextBtn) _nextBtn.Pressed += () => Turn(+1);
            if (_combineBtn) _combineBtn.Released += Combine;
            if (_learnedBtn) _learnedBtn.Pressed += () => SetView(false);
            if (_foundBtn) _foundBtn.Pressed += () => SetView(true);
            for (int i = 0; i < _techTabs.Length; i++)
            {
                int tech = i;
                if (!_techTabs[i]) continue;
                _techTabs[i].Pressed += () => SetTech(tech);
                // The discipline's name and description (:765-773, UI_MSG_TYPE_TECH).
                _techTabs[i].Hovered += inside => Say(inside && _demo ? _demo.TechMessage(tech) : null);
            }

            // Rollovers (:718-793): a component is described as an item under the pointer is, the three
            // buttons give their help line as feedback; leaving any of them wipes the window.
            for (int i = 0; i < SlotHovers.Length; i++)
            {
                int slot = i;
                if (SlotHovers[i]) SlotHovers[i].Changed += inside => DescribeComponent(inside ? _slotProto[slot] : 0);
            }

            HelpLine(_combineBtn, 3);
            HelpLine(_learnedBtn, 4);
            HelpLine(_foundBtn, 5);
        }

        private void HelpLine(UiArtButton button, int line)
        {
            if (!button) return;
            button.Hovered += inside =>
                Say(inside ? HudMessage.Plain(UiMessageKind.Feedback, _textMes?.Get(line)?.Trim() ?? "") : null);
        }

        // A message for the interface's window, or — null — the window wiped.
        private void Say(HudMessage message)
        {
            if (!_demo) return;
            if (message != null && !string.IsNullOrEmpty(message.Text)) _demo.ShowHudMessage(message);
            else _demo.ClearHudMessage();
        }

        private void DescribeComponent(int proto)
        {
            if (!_demo) return;
            if (proto > 0) _demo.ShowHudRollover(_demo.BuildProtoRollover(proto));
            else _demo.ClearHudMessage();
        }

        private bool _isBound;

        protected override void OnShow()
        {
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites);
            if (!_isBound && _sprites != null)
            {
                _isBound = true;
                foreach (UiArtButton button in GetComponentsInChildren<UiArtButton>(true)) button.Bind(_sprites, _events);
            }

            if (_schematics == null && _demo)
            {
                _schematics = _demo.Schematics;
                _textMes = _demo.SchematicText;
            }
            RebuildPages();
            Render();
        }

        protected override void OnHide() => _crafter = null;

        private void SetTech(int tech)
        {
            // A tab is a page turn (schematic_ui.c:797-804); BOOK_SWITCH is the Learned/Found pair only.
            // The current tab is latched and reports no press, so it neither sounds nor turns back to
            // the first page (tig button.c:497-500).
            _events?.Ui.Raise(UiSound.BookPageTurn);
            _tech = tech;
            _page = 0;
            RebuildPages();
            Render();
        }

        private void SetView(bool found)
        {
            if (_foundView == found) return;
            _events?.Ui.Raise(UiSound.BookSwitch);
            if (_foundView) { _foundTech = _tech; _foundPage = _page; }
            else { _learnedTech = _tech; _learnedPage = _page; }
            _foundView = found;
            _tech = found ? _foundTech : _learnedTech;
            _page = found ? _foundPage : _learnedPage;
            RebuildPages();
            Render();
        }

        private void Turn(int dir)
        {
            int next = Mathf.Clamp(_page + dir, 0, Mathf.Max(0, _pages.Count - 1));
            if (next == _page) return;
            _page = next;
            _events?.Ui.Raise(UiSound.BookPageTurn);
            Render();
        }

        internal SchematicInfo CurrentSchematic
            => _schematics?.Get(_pages.Count > 0 ? _pages[Mathf.Clamp(_page, 0, _pages.Count - 1)] : -1);

        // Native shows the title only when this discipline/view has no known recipes, otherwise page 0
        // is the first known recipe (schematic_ui_current_id + schematic_ui_info_get).
        private void RebuildPages()
        {
            _pages.Clear();
            Critter crafter = Crafter;
            if (crafter != null && _schematics != null && !_foundView)
            {
                int degree = Mathf.Clamp(crafter.TechDegrees[_tech], 0, 7);
                for (int d = 1; d <= degree; d++)
                    _pages.Add(SchematicTable.LearnedSchematic(_tech, d));
            }
            else if (_schematics != null && _foundView && crafter is PlayerCharacter pc)
            {
                foreach (int id in pc.SchematicsFound)
                {
                    SchematicInfo s = _schematics.Get(id);
                    if (s == null || s.Product.Length == 0) continue;
                    // A found schematic's discipline comes from its product proto (schematic_ui.c:935).
                    if ((_demo?.ProtoInfo(s.Product[0])?.ItemDiscipline ?? 0) == _tech) _pages.Add(id);
                }
            }
            if (_pages.Count == 0) _pages.Add(SchematicTable.TitlePage(_tech));
            _page = Mathf.Clamp(_page, 0, _pages.Count - 1);
        }

        private void Render()
        {
            SchematicInfo s = CurrentSchematic;
            Critter crafter = Crafter;

            // The radio group: the current discipline's tab stays on its pressed frame (:618-625).
            for (int i = 0; i < _techTabs.Length; i++)
                if (_techTabs[i]) _techTabs[i].SetLatched(i == _tech);
            // The discipline of the page, large and black, left of the title: that of the first product
            // (:1169-1182; retail 0x56E04B adds '0'). A found schematic's page can be of another
            // discipline than its components — the slots carry their own.
            ShowGlyph(TechGlyph, LargeIconFont, s != null && s.Product.Length > 0
                ? (char)('0' + (_demo?.ProtoInfo(s.Product[0])?.ItemDiscipline ?? 0)) : '\0');

            if (_nameText != null) _nameText.text = s?.Name ?? "";
            if (_descText != null) _descText.text = s?.Description ?? "";
            if (_drawing != null)
            {
                Sprite art = s != null && s.ArtNum > 0 && _sprites != null ? _sprites.GetInterfaceSprite(s.ArtNum) : null;
                _drawing.sprite = art;
                _drawing.enabled = art != null;
                if (art != null) _drawing.SetNativeSize();
            }
            // Every page — the title page included — is drawn the same way (schematic_ui_redraw); the
            // title page's components are the placeholder "Component 1/2" prototypes nobody carries.
            bool haveAll = s != null && s.Product.Length != 0, expertise = true;
            for (int slot = 0; slot < 2; slot++)
            {
                int[] alts = slot == 0 ? s?.Item1 : s?.Item2;
                bool show = crafter != null && alts != null && alts.Length > 0;
                WorldObject match = show ? FindComponent(alts, out _) : null;
                // The requirement is the matched alternative's, else the first one's (schematic_ui.c:1275).
                int proto = show ? (match ? match.PrototypeNumber : alts[0]) : 0;
                bool skilled = show && HasExpertiseFor(crafter, proto);
                _slotProto[slot] = proto;
                if (!match) haveAll = false;
                if (show && !skilled) expertise = false;
                if (_slotBg[slot] != null)
                {
                    // schem_have / schem_no_item — drawn only when the crafter has the expertise (:1280-1307).
                    Sprite bg = skilled && _sprites != null ? _sprites.GetInterfaceSprite(match ? 831 : 830) : null;
                    _slotBg[slot].sprite = bg;
                    _slotBg[slot].enabled = bg != null;
                }
                if (_slotItem[slot] != null)
                {
                    Sprite art = show && _demo ? _demo.ProtoSchematicIcon(proto) : null;
                    // Without the expertise the art's colours are made gray and then tinted (:1367-1385).
                    if (art && !skilled && _sprites != null) art = _sprites.Grayscale(art);
                    _slotItem[slot].sprite = art;
                    _slotItem[slot].color = art == null ? Color.clear : skilled ? Color.white : NoExpertiseTint;
                    if (art != null) FitInSlot(_slotItem[slot].rectTransform, art);
                }

                // The requirement and the picture of the discipline it is asked in — only for a
                // component that asks for any (:1393-1406; retail 0x56E696 adds '1').
                int complexity = show ? Complexity(proto) : 0;
                if (_slotReq[slot] != null) _slotReq[slot].text = complexity > 0 ? complexity.ToString() : "";
                if (slot < SlotGlyphs.Length)
                    ShowGlyph(SlotGlyphs[slot], SmallIconFont, complexity > 0
                        ? (char)('1' + (_demo?.ProtoInfo(proto)?.ItemDiscipline ?? 0)) : '\0');
            }

            // NO_EXPERTISE beats NO_ITEMS beats OK (:1189-1195).
            _ready = !expertise ? Readiness.NoExpertise : !haveAll ? Readiness.NoItems : Readiness.Ok;

            if (_readiness != null)
            {
                // Blitted at native size.
                Sprite icon = s != null && _sprites != null
                    ? _sprites.GetInterfaceSprite(_ready == Readiness.NoExpertise ? 358 : _ready == Readiness.NoItems ? 359 : 360) : null;
                _readiness.sprite = icon;
                _readiness.enabled = icon != null;
                if (icon != null) _readiness.SetNativeSize();
            }
            if (_prevBtn) _prevBtn.gameObject.SetActive(_page > 0);
            if (_nextBtn) _nextBtn.gameObject.SetActive(_page < _pages.Count - 1);
        }

        // schematic_ui.c:1345-1362: native size, centred; scaled down only when it overflows the slot,
        // by the larger of the two ratios — and when the two are equal the art is left as it is (the
        // engine asks for "greater" both ways).
        private static void FitInSlot(RectTransform rect, Sprite art)
        {
            Vector2 size = art.rect.size;
            float widthRatio = size.x / SlotSize.x, heightRatio = size.y / SlotSize.y;
            if (widthRatio > heightRatio && widthRatio > 1f) size = new Vector2(SlotSize.x, (int)(size.y / widthRatio));
            else if (heightRatio > widthRatio && heightRatio > 1f) size = new Vector2((int)(size.x / heightRatio), SlotSize.y);
            rect.sizeDelta = size;
        }

        private void ShowGlyph(Image image, int font, char ch)
        {
            if (!image) return;
            Sprite glyph = ch != '\0' && _sprites != null ? _sprites.GetGlyphSprite(font, ch) : null;
            image.sprite = glyph;
            image.enabled = glyph;
            if (glyph) image.SetNativeSize();
        }

        // COMBINE, as the button comes up (:887-911): by what the last redraw found. Ready — the
        // combine step, and the page drawn again whatever it answers; otherwise one of the two lines.
        // A title page goes the same way: its placeholder components ask for no expertise and nobody
        // carries them, so it answers "missing".
        private void Combine()
        {
            LastFeedback = null;
            SchematicInfo s = CurrentSchematic;
            Critter crafter = Crafter;
            if (s == null || crafter == null || !_demo) return;
            switch (_ready)
            {
                case Readiness.NoItems:
                    Feedback(0, "You are missing required item(s).");
                    return;
                case Readiness.NoExpertise:
                    Feedback(1, "You lack the expertise to combine these items.");
                    return;
            }

            bool isMade = _demo.CraftSchematic(s, crafter.Body);
            Render();
            if (!isMade) return;
            // schematic_ui_feedback (:1516-1525): the line, then the discipline's own sound.
            Feedback(2, "You have successfully combined the items into a new item.");
            if (_sfx != null) _sfx.PlayUi(3018 + _tech); // SND_INTERFACE_COM_HERBAL + tech (snd.h:22)
        }

        /// <summary>Presses COMBINE on the page shown (what the button does).</summary>
        public void CombineCurrent() => Combine();

        /// <summary>Presses a discipline's tab, as the pointer does: the current one does not answer.</summary>
        public void PressTab(int tech)
        {
            if (tech >= 0 && tech < _techTabs.Length && tech != _tech) SetTech(tech);
        }

        /// <summary>The tab the radio group holds pressed, or −1 — for scripted checks.</summary>
        public int LatchedTab
        {
            get
            {
                for (int i = 0; i < _techTabs.Length; i++)
                    if (_techTabs[i] && _techTabs[i].IsLatched) return i;
                return -1;
            }
        }

        /// <summary>Shows a page: discipline tab, Learned / Found view, page index.</summary>
        public void ShowPage(int tech, bool found, int page)
        {
            SetView(found);
            _tech = Mathf.Clamp(tech, 0, 7);
            _page = Mathf.Max(0, page);
            RebuildPages();
            Render();
        }

        /// <summary>A one-line dump of the page shown — id, name, each slot (prototype, held, expertise
        /// met) — for scripted checks.</summary>
        public string Describe()
        {
            SchematicInfo s = CurrentSchematic;
            if (s == null) return "no page";
            var sb = new System.Text.StringBuilder();
            sb.Append($"id={s.Id} title={s.IsTitlePage} tech={_tech} found={_foundView} page={_page}/{_pages.Count} name=\"{s.Name}\"");
            sb.Append($" ready={_ready} latched={LatchedTab} glyph={GlyphName(TechGlyph)}");
            Critter crafter = Crafter;
            int first = 0, second = 0;
            for (int slot = 0; slot < 2; slot++)
            {
                int[] alts = slot == 0 ? s.Item1 : s.Item2;
                if (alts.Length == 0) continue;
                WorldObject match = FindComponent(alts, out int alternative);
                if (slot == 0) first = alternative;
                else second = alternative;
                int proto = match ? match.PrototypeNumber : alts[0];
                sb.Append($" | slot{slot} proto={proto} \"{(_demo ? _demo.ProtoDisplayName(proto) : null)}\" held={(bool)match} skilled={HasExpertiseFor(crafter, proto)} req={ReqLabel(proto)}");
                if (slot < SlotGlyphs.Length) sb.Append($" glyph={GlyphName(SlotGlyphs[slot])}");
                if (_slotItem[slot] && _slotItem[slot].sprite)
                    sb.Append($" art={_slotItem[slot].sprite.texture.name}:{_slotItem[slot].rectTransform.sizeDelta.x}x{_slotItem[slot].rectTransform.sizeDelta.y}");
            }
            if (s.ProductFor(first, second) is int product)
                sb.Append($" | product={product} \"{(_demo ? _demo.ProtoDisplayName(product) : null)}\" x{s.Qty}");
            return sb.ToString();
        }

        private static string GlyphName(Image glyph) => glyph && glyph.enabled && glyph.sprite ? glyph.sprite.texture.name : "none";

        // The book answers in the message window with an exclamation (schematic_ui.c:893-906, :1516):
        // its picture and sound, kept in the history, and not wiped by the hint of a button the
        // pointer passes over in the next three seconds.
        private void Feedback(int textKey, string fallback)
        {
            LastFeedback = _textMes?.Get(textKey)?.Trim() ?? fallback;
            if (_demo) _demo.ShowHudWarning(LastFeedback);
        }

        /// <summary>The current combine attempt's HUD message, or null for a silent failure.</summary>
        public string LastFeedback { get; private set; }

        // The expertise gate (schematic_ui.c:1274-1277): the crafter's level in the component's own
        // discipline (INT-degraded, with effects — Advancement.TechLevelPct) against the component's
        // complexity. The engine compares for every component, a neutral or magickal one included: its
        // complexity is zero or below, so it fails only for a level that effects pushed under it.
        private bool HasExpertiseFor(Critter pc, int protoNum)
        {
            ObjectProtoInfo proto = _demo?.ProtoInfo(protoNum);
            if (proto == null || pc == null) return true;
            return Advancement.TechLevelPct(pc, (TechDiscipline)(proto.ItemDiscipline ?? 0)) >= Complexity(protoNum);
        }

        // −OBJ_F_ITEM_MAGIC_TECH_COMPLEXITY: positive for a technological item.
        private int Complexity(int protoNum) => -(_demo?.ProtoInfo(protoNum)?.ItemComplexity ?? 0);

        // "%d", no percent sign, and only for a component that asks for expertise (schematic_ui.c:1404).
        private string ReqLabel(int protoNum)
        {
            int complexity = Complexity(protoNum);
            return complexity > 0 ? complexity.ToString() : "";
        }

        // The shared selector applies native sub_462540 flags 0x7 and preserves alternative priority.
        private WorldObject FindComponent(int[] alternatives, out int matchedAlt)
        {
            matchedAlt = 0;
            return _demo ? _demo.FindCraftComponent(Crafter?.Body, alternatives, out matchedAlt) : null;
        }
    }
}
