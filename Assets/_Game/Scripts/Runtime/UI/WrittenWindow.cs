using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The written-item reading window (engine <c>written_ui.c</c>): books, notes, newspapers, telegrams,
    /// plaques and scripted images, on an 800×400 big window (engine frame y=41; sidebar art 494 at x0,
    /// the per-type background at x132). Text comes from the per-subtype mes file as the run
    /// <c>[start, start+10)</c> (see <see cref="WrittenText"/>). Books paginate paragraph-wise into the
    /// two 200×290 page rects with prev/next (arts 495/496, ±1 spread, engine ±2 pages); a paragraph
    /// taller than a page gets its own page and truncates (the engine splits mid-paragraph at pixel fit —
    /// documented divergence). Clicking the PC lens {25,24,89,89} closes, like the logbook.
    /// A newspaper is composed exactly as the engine does it, with the engine's bitmap fonts
    /// (<see cref="NewspaperLayout"/> drawn on a <see cref="TigTextCanvas"/>); the other types still
    /// approximate those fonts with TMP sizes.
    /// </summary>
    public sealed class WrittenWindow : BaseWindow
    {
        [SerializeField] private Image _background;              // per-type art, set at open
        [SerializeField] private GameObject _bookGroup;
        [SerializeField] private GameObject _noteGroup;
        [SerializeField] private GameObject _telegramGroup;
        [SerializeField] private GameObject _newsGroup;
        [SerializeField] private GameObject _plaqueGroup;
        [SerializeField] private TMP_Text _bookLeft, _bookRight; // {227,57,200,290} / {476,57,200,290}
        [SerializeField] private Button _prevBtn, _nextBtn;      // arts 495/496 at (213,36)/(675,36)
        [SerializeField] private TMP_Text _note;                 // {349,49,215,300}
        [SerializeField] private TMP_Text[] _telegramHeaders;    // 11 elements (written_ui.c:0x5CA538)
        [SerializeField] private TMP_Text _telegramDisclaimer;   // mes 1011 @ {335,90,234,20}
        [SerializeField] private TMP_Text _telegramBody;         // {327,126,250,240}
        [SerializeField] private RawImage _newsCanvas;           // the whole window, 800×400: the page's text
        [SerializeField] private TMP_Text _plaque;               // {269,40,428,327}, white text
        [SerializeField] private Button _lensClose;              // {25,24,89,89} — click closes

        [Inject(true)] private DatVirtualFileSystem _vfs;
        [Inject(true)] private UiSpriteProvider _sprites;
        [Inject(true)] private GameEvents _events;

        // Background interface arts per type (written_ui.c:122; Vendigroth newspaper override :738).
        private const int ArtBook = 477, ArtNote = 489, ArtNewspaper = 487, ArtVendigroth = 817,
            ArtTelegram = 491, ArtPlaque = 633;
        private const float PageWidth = 200f, PageHeight = 290f;

        private readonly Dictionary<WrittenType, MesFile> _mes = new Dictionary<WrittenType, MesFile>();
        private readonly List<string> _bookSides = new List<string>();
        private int _spread; // left page index of the visible spread (steps by 2)

        protected override void OnInit()
        {
            if (_lensClose != null) _lensClose.onClick.AddListener(Close);
            if (_prevBtn != null) _prevBtn.onClick.AddListener(() => TurnPage(-2));
            if (_nextBtn != null) _nextBtn.onClick.AddListener(() => TurnPage(+2));
        }

        protected override void OnShow()
        {
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites);
            _events?.Ui.Raise(UiSound.BookOpen); // engine open sfx 3008
        }

        protected override void OnHide() => _events?.Ui.Raise(UiSound.BookClose); // sfx 3009

        /// <summary>Show a written text (engine <c>written_ui_start_type</c>). For
        /// <see cref="WrittenType.Image"/>, <paramref name="start"/> IS the interface art number.</summary>
        public void Open(WrittenType type, int start, bool vendigroth = false)
        {
            if (_bookGroup != null) _bookGroup.SetActive(type == WrittenType.Book);
            if (_noteGroup != null) _noteGroup.SetActive(type == WrittenType.Note);
            if (_telegramGroup != null) _telegramGroup.SetActive(type == WrittenType.Telegram);
            if (_newsGroup != null) _newsGroup.SetActive(type == WrittenType.Newspaper);
            if (_plaqueGroup != null) _plaqueGroup.SetActive(type == WrittenType.Plaque);

            int art = type switch
            {
                WrittenType.Book => ArtBook,
                WrittenType.Note => ArtNote,
                WrittenType.Newspaper => vendigroth ? ArtVendigroth : ArtNewspaper,
                WrittenType.Telegram => ArtTelegram,
                WrittenType.Plaque => ArtPlaque,
                WrittenType.Image => start,
                _ => 0,
            };
            if (_background != null && _sprites != null)
                _background.sprite = _sprites.GetInterfaceSprite(art);

            MesFile mes = MesFor(type);
            switch (type)
            {
                case WrittenType.Book: FillBook(mes, start); break;
                case WrittenType.Note: if (_note != null) _note.text = WrittenText.AssembleNote(mes, start); break;
                case WrittenType.Telegram: FillTelegram(mes, start); break;
                case WrittenType.Newspaper: FillNewspaper(mes, start, vendigroth); break;
                case WrittenType.Plaque: FillPlaque(mes, start); break;
            }
        }

        private MesFile MesFor(WrittenType type)
        {
            if (_mes.TryGetValue(type, out MesFile cached)) return cached;
            string path = type switch
            {
                WrittenType.Book => "mes/gamebook.mes",
                WrittenType.Note => "mes/gamenote.mes",
                WrittenType.Newspaper => "mes/gamenewspaper.mes",
                WrittenType.Telegram => "mes/gametelegram.mes",
                WrittenType.Plaque => "mes/gameplaque.mes",
                _ => null,
            };
            MesFile mes = path != null && _vfs != null && _vfs.Exists(path)
                ? MesReader.Read(_vfs.ReadAllBytes(path)) : null;
            _mes[type] = mes;
            return mes;
        }

        // One mes entry = one paragraph; pack whole paragraphs into 200×290 sides by measured height.
        private void FillBook(MesFile mes, int start)
        {
            _bookSides.Clear();
            _spread = 0;
            if (_bookLeft == null) return;
            var side = new System.Text.StringBuilder();
            float used = 0f;
            foreach (string raw in WrittenText.Gather(mes, start))
            {
                string body = WrittenText.ParsePrefix(raw, out _, out bool centered);
                string para = centered ? $"<align=\"center\">{body}</align>" : body;
                float h = _bookLeft.GetPreferredValues(para, PageWidth, 0f).y;
                if (used > 0f && used + h > PageHeight)
                {
                    _bookSides.Add(side.ToString());
                    side.Clear();
                    used = 0f;
                }
                side.Append(para).Append('\n');
                used += h;
            }
            if (side.Length > 0) _bookSides.Add(side.ToString());
            RefreshBook();
        }

        private void TurnPage(int delta)
        {
            int next = Mathf.Clamp(_spread + delta, 0, Mathf.Max(0, _bookSides.Count - 1));
            if (next == _spread) return;
            _spread = next;
            _events?.Ui.Raise(UiSound.BookPageTurn); // engine page-turn sfx 3010
            RefreshBook();
        }

        private void RefreshBook()
        {
            if (_bookLeft != null) _bookLeft.text = _spread < _bookSides.Count ? _bookSides[_spread] : string.Empty;
            if (_bookRight != null) _bookRight.text = _spread + 1 < _bookSides.Count ? _bookSides[_spread + 1] : string.Empty;
            if (_prevBtn != null) _prevBtn.gameObject.SetActive(_spread > 0);
            if (_nextBtn != null) _nextBtn.gameObject.SetActive(_spread + 2 < _bookSides.Count);
        }

        private void FillTelegram(MesFile mes, int start)
        {
            if (_telegramHeaders != null)
                for (int i = 0; i < _telegramHeaders.Length; i++)
                    if (_telegramHeaders[i] != null)
                        _telegramHeaders[i].text = mes?.Get(1000 + i) ?? string.Empty;
            if (_telegramDisclaimer != null) _telegramDisclaimer.text = mes?.Get(1011) ?? string.Empty;
            if (_telegramBody != null) _telegramBody.text = WrittenText.AssembleTelegram(mes, start);
        }

        // The page is drawn into one 800×400 surface in window coordinates, pure black ink
        // (written_ui_draw_paragraph, 0x56C800).
        private const int WindowWidth = 800, WindowHeight = 400;
        private static readonly Color32 PrintInk = new Color32(0, 0, 0, 255);
        private TigTextCanvas _canvas;

        private void FillNewspaper(MesFile mes, int start, bool vendigroth)
        {
            if (!_newsCanvas || _sprites == null) return;
            _canvas ??= new TigTextCanvas(WindowWidth, WindowHeight);
            _canvas.Clear();
            NewspaperLayout.Draw(mes, start, vendigroth, _sprites.GetInterfaceFont,
                (font, ch, x, y) => _canvas.DrawGlyph(_sprites.GetInterfaceFont(font), ch, x, y, PrintInk));
            _canvas.Apply();
            _newsCanvas.texture = _canvas.Texture;
        }

        protected override void OnDestroyed() => _canvas?.Destroy();

        private void FillPlaque(MesFile mes, int start)
        {
            if (_plaque == null) return;
            var text = new System.Text.StringBuilder();
            foreach (string raw in WrittenText.Gather(mes, start))
            {
                string body = WrittenText.ParsePrefix(raw, out _, out bool centered);
                text.Append(centered ? $"<align=\"center\">{body}</align>" : body).Append('\n');
            }
            _plaque.text = text.ToString();
        }
    }
}
