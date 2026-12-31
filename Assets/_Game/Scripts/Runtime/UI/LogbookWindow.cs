using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Quest;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>The logbook's tabbed sections (engine <c>LogbookUiTab</c> order).</summary>
    public enum LogbookSection { RumorsNotes, Quests, Reputations, BlessingsCurses, KillsInjuries, Background, Keys }

    /// <summary>
    /// UGUI logbook — Arcanum's two-page book (engine <c>logbook_ui.c</c>): right-edge tabs (radio group —
    /// the active tab holds its pressed art frame) switch sections; entries flow down the LEFT page rect
    /// then the RIGHT, and the corner page-turn arrows step through spreads with <c>-1-</c>/<c>-2-</c>
    /// footers (<c>logbook_ui_draw_page_spread</c>). Labels come from <c>mes/logbk_ui.mes</c> (tab titles
    /// 0–6, quest states 19–25, kills 26–33); quest text from <c>mes/gamequestlog.mes</c>, rumors from
    /// <c>mes/game_rd_npc_m2m.mes</c> (key = 20·rumor, <c>rumor_copy_logbook_normal_str</c>). Clicking the
    /// PC lens closes the book, like the original. See <c>LogbookWindowBuilder</c>.
    /// </summary>
    public sealed class LogbookWindow : BaseWindow
    {
        private const float ContentW = 215f, ContentH = 270f; // logbook_ui_page_content_rects {222/468, 72, 215, 270}

        [SerializeField] private TMP_Text _leftHeader;    // "-Title-", both pages (logbook_ui_page_header_rects)
        [SerializeField] private TMP_Text _rightHeader;
        [SerializeField] private RectTransform _leftContent;  // entry flow rects
        [SerializeField] private RectTransform _rightContent;
        [SerializeField] private TMP_Text _leftFooter;    // "-N-" page numbers (logbook_ui_page_footer_rects)
        [SerializeField] private TMP_Text _rightFooter;
        [SerializeField] private Button _prevBtn;         // page-turn arrows (art 272/273)
        [SerializeField] private Button _nextBtn;
        [SerializeField] private Button _lensClose;       // the PC-lens circle — clicking it closes the book
        [SerializeField] private TMP_Text _entryTemplate; // inactive row, cloned per entry (rich text)
        [SerializeField] private LocalMapView _lensView;
        [SerializeField] private UiSpriteRef[] _tabArts = new UiSpriteRef[7]; // section order; frame 1 = active

        [Inject] private World.GameTexts _texts;
        [Inject] private World.GameTables _tables;
        [Inject] private HudMessages _messages;
        [Inject] private LocalPlayer _localPlayer;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private GameState _gameState;          // quelled rumors (struck-through entries)
        [Inject] private GameEvents _uiEvents;           // page-turn/tab sounds
        [Inject] private World.ArcanumSectorDemo _demo;
        [Inject] private GameInput _input;
        [Inject] private Character.HeroIdentity _hero;

        private LogbookSection _tab = LogbookSection.RumorsNotes; // logbook_ui.c:452 — the book first opens on its first tab
        private bool _showQuotes;
        private LogbookSection? _hovered;
        private CharacterStory _story;
        private readonly List<string> _entries = new List<string>();
        private readonly List<int> _spreadStarts = new List<int> { 0 }; // spread index → first entry index
        private int _spread;
        private int _lastVisible = -1;
        private readonly List<GameObject> _spawned = new List<GameObject>();

        protected override UiSound OpenSound => UiSound.BookOpen;
        protected override UiSound CloseSound => UiSound.BookClose;

        // The engine's logbook ink colours (logbook_ui.c fonts): blue = active quests/blessings,
        // red = curses/failed, green-strike = completed.
        private const string InkActive = "#000096", InkBad = "#960000", InkDone = "#007800";
        private const string InkPlain = "#000000"; // the quest font's own colour (a quest only mentioned)
        private const string QuotesFile = "mes/quotes.mes";
        private const int MonthNameBase = 6;       // logbk_ui.mes 7–18 = Jan..Dec (logbook_ui_format_timestamp)
        private const int QuestStateBase = 19;     // logbk_ui.mes 19–25 = the quest state labels
        private const int LowIntelligence = 4;     // LOW_INTELLIGENCE (stat.h)

        protected override void OnInit()
        {
            SetCloseMode(WindowCloseMode.Disable); // a registered scene window — hide for reuse, don't destroy
            if (_lensClose) _lensClose.onClick.AddListener(Close);
            if (_prevBtn) _prevBtn.onClick.AddListener(() => TurnPage(-1));
            if (_nextBtn) _nextBtn.onClick.AddListener(() => TurnPage(+1));
        }

        protected override void OnShow()
        {
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites);
            PlayerCharacter pc = _localPlayer?.Character;
            if (_lensView) _lensView.Focus = pc?.Body ? pc.Body.transform : null;
            // The engine's lens copies the middle of the world view, so opening the book first centres
            // that view on the character — and leaves it there (logbook_ui_create, 0x53F27A).
            if (_demo) _demo.CentreViewOnPlayer();
            _story = pc?.Story;
            if (_story != null) _story.QuestChanged += OnQuestChanged;
            if (_input.KeyHeld(KeyCode.LeftControl) && _input.KeyHeld(KeyCode.LeftAlt) && _texts.File(QuotesFile) != null)
            {
                _showQuotes = true;
                _tab = LogbookSection.RumorsNotes;
                _spread = 0;
                _uiEvents?.Ui.Raise(UiSound.Bless);
            }
            // logbook_ui_draw_panel(261, true): the book reopens on the tab and the spread it was closed on.
            _uiEvents?.Ui.Raise(UiSound.BookSwitch);
            SwitchTab(_tab, preservePage: true);
        }

        protected override void OnHide()
        {
            if (_story != null) _story.QuestChanged -= OnQuestChanged;
            _story = null;
            if (_hovered.HasValue) LeaveTab(_hovered.Value);
            if (_showQuotes) _spread = 0;
            _showQuotes = false;
            Clear();
        }

        internal void HoverTab(LogbookSection section)
        {
            _hovered = section;
            _messages?.Hint(TabTitle(section));
        }

        internal void LeaveTab(LogbookSection section)
        {
            if (_hovered != section) return;
            _hovered = null;
            _messages?.Clear();
        }

        private void OnQuestChanged(int num, QuestSetResult result, object npc)
        {
            if (_tab == LogbookSection.Quests) RefreshEntries();
        }

        /// <summary>Switch the active section (called by a tab button) and restart at the first spread.</summary>
        public void ShowTab(int section) => SwitchTab((LogbookSection)section, preservePage: false);

        // logbook_ui_switch_tab (0x53F5F0): a pressed tab — the current one included — goes back to the first
        // spread; a reopened book keeps its place. Either way the entries are read anew and a page turns.
        private void SwitchTab(LogbookSection tab, bool preservePage)
        {
            _tab = tab;
            if (!preservePage) _spread = 0;
            RefreshEntries();
            RefreshTabArt();
            _uiEvents?.Ui.Raise(UiSound.BookPageTurn);
        }

        private void RefreshEntries()
        {
            BuildEntries();
            // The entries or their heights can change while closed. Replay the same layout up
            // to the requested spread, stopping at the last one that still exists.
            _spreadStarts.Clear();
            _spreadStarts.Add(0);
            for (int i = 0; i < _spread; i++)
            {
                int next = LayoutSpread(_spreadStarts[i], false);
                if (next >= _entries.Count || next <= _spreadStarts[i]) break;
                _spreadStarts.Add(next);
            }
            _spread = _spreadStarts.Count - 1;
            RenderSpread();
        }

        private void TurnPage(int dir)
        {
            if (dir < 0 && _spread > 0) _spread--;
            else if (dir > 0 && _lastVisible < _entries.Count - 1)
            {
                if (_spread + 1 >= _spreadStarts.Count) _spreadStarts.Add(_lastVisible + 1);
                _spread++;
            }
            else return;
            _uiEvents?.Ui.Raise(UiSound.BookPageTurn); // SND_INTERFACE_BOOK_PAGE_TURN
            RenderSpread();
        }

        // The active tab holds its pressed art frame (the engine's radio group of 2-frame tab arts).
        private void RefreshTabArt()
        {
            for (int i = 0; i < _tabArts.Length; i++)
            {
                if (!_tabArts[i]) continue;
                _tabArts[i].Frame = i == (int)_tab ? 1 : 0;
                if (_sprites != null) _tabArts[i].Apply(_sprites);
            }
        }

        // Flow entries into the left content rect, then the right; stop when the spread is full
        // (logbook_ui_draw_page_spread). Rows are positioned manually — the page rects clip via RectMask2D.
        private void RenderSpread()
        {
            Clear();
            string heading = _showQuotes && _tab == LogbookSection.RumorsNotes ? Ui(100) : TabTitle(_tab);
            string title = $"-{heading}-";
            if (_leftHeader) _leftHeader.text = title;
            if (_rightHeader) _rightHeader.text = title;
            if (_leftFooter) _leftFooter.text = $"-{2 * _spread + 1}-";
            if (_rightFooter) _rightFooter.text = $"-{2 * _spread + 2}-";

            _lastVisible = LayoutSpread(_spreadStarts[_spread], true) - 1;
            if (_prevBtn) _prevBtn.gameObject.SetActive(_spread > 0);
            if (_nextBtn) _nextBtn.gameObject.SetActive(_lastVisible < _entries.Count - 1);
        }

        private int LayoutSpread(int i, bool draw)
        {
            if (_entries.Count > 0 && _entryTemplate && _leftContent && _rightContent)
            {
                float gap = _tab == LogbookSection.KillsInjuries ? 0f // fixed stat block, no blank lines
                    : _entryTemplate.GetPreferredValues("test", ContentW, 0f).y;
                RectTransform page = _leftContent;
                float y = 0f;
                for (; i < _entries.Count; i++)
                {
                    if (string.IsNullOrEmpty(_entries[i]))
                    {
                        if (page == _rightContent) return i + 1;
                        page = _rightContent;
                        y = 0f;
                        continue;
                    }
                    string entry = _entries[i];
                    float h = Mathf.Ceil(_entryTemplate.GetPreferredValues(entry, ContentW, 0f).y);
                    if (y + h > ContentH && y > 0f)
                    {
                        if (page == _rightContent) break; // spread full — the rest goes to the next one
                        page = _rightContent;
                        y = 0f;
                    }
                    if (h > ContentH)
                    {
                        // Only the first entry of a page can be taller than the page.
                        entry = FitToPage(entry);
                        h = Mathf.Ceil(_entryTemplate.GetPreferredValues(entry, ContentW, 0f).y);
                    }
                    if (!draw)
                    {
                        y += h + gap;
                        continue;
                    }
                    TMP_Text row = Instantiate(_entryTemplate, page);
                    row.gameObject.SetActive(true);
                    row.text = entry;
                    var rowRt = (RectTransform)row.transform;
                    rowRt.anchorMin = rowRt.anchorMax = rowRt.pivot = new Vector2(0f, 1f);
                    rowRt.sizeDelta = new Vector2(ContentW, h);
                    rowRt.anchoredPosition = new Vector2(0f, -y);
                    _spawned.Add(row.gameObject);
                    y += h + gap;
                }
            }
            return i;
        }

        // logbook_ui_draw_text (0x53FAD0): an entry that opens a page and is taller than the page loses
        // its end, a character at a time, until what is left fits; the rest is shown nowhere. A cut
        // never lands inside a rich-text tag.
        private string FitToPage(string text)
        {
            var cuts = new List<int>();
            bool isInTag = false;
            for (int length = 1; length < text.Length; length++)
            {
                char last = text[length - 1];
                if (last == '<') isInTag = true;
                else if (last == '>') isInTag = false;
                if (!isInTag) cuts.Add(length);
            }

            int low = -1, high = cuts.Count; // the longest cut that fits lies in [low, high)
            while (low + 1 < high)
            {
                int mid = (low + high) / 2;
                if (_entryTemplate.GetPreferredValues(text.Substring(0, cuts[mid]), ContentW, 0f).y <= ContentH) low = mid;
                else high = mid;
            }
            return low < 0 ? string.Empty : text.Substring(0, cuts[low]);
        }

        private void AddBackground(string text)
        {
            // logbook_ui.c paginates the body at word boundaries. Measure with the actual TMP font.
            if (string.IsNullOrWhiteSpace(text) || !_entryTemplate) return;
            while (_entryTemplate.GetPreferredValues(text, ContentW, 0f).y > ContentH && text.Length > 1)
            {
                int low = 1, high = text.Length;
                while (low + 1 < high)
                {
                    int mid = (low + high) / 2;
                    if (_entryTemplate.GetPreferredValues(text.Substring(0, mid), ContentW, 0f).y <= ContentH) low = mid;
                    else high = mid;
                }
                int end = low;
                while (end > 0 && !char.IsWhiteSpace(text[end])) end--;
                if (end == 0) end = low;
                _entries.Add(text.Substring(0, end).TrimEnd());
                text = text.Substring(end).TrimStart();
            }
            if (text.Length > 0) _entries.Add(text);
        }

        private void BuildEntries()
        {
            _entries.Clear();
            CharacterStory story = _localPlayer != null && _localPlayer.Character != null ? _localPlayer.Character.Story : null;
            if (story == null) return;

            bool isDumb = _localPlayer.Character.Stats.Effective(Stat.Intelligence) <= LowIntelligence;
            switch (_tab)
            {
                case LogbookSection.RumorsNotes:
                    if (_showQuotes)
                    {
                        for (int i = 0; i < _texts.File(QuotesFile).Count; i++) _entries.Add(_texts.Line(QuotesFile, i));
                        break;
                    }
                    MesFile rumors = _texts.File(isDumb ? "mes/game_rd_npc_m2m_dumb.mes" : "mes/game_rd_npc_m2m.mes");
                    foreach (int id in story.JournalRumors())
                    {
                        string text = Dated(story.RumorTime(id), rumors?.Get(20 * id));
                        _entries.Add(_gameState != null && _gameState.RumorQuelled(id) ? $"<s>{text}</s>" : text);
                    }
                    break;

                case LogbookSection.Quests:
                    // quest_get_logbook_data: the quests the PC knows, oldest change first. Each entry is
                    // "<time of the last change>    <state>" and, on the next line, the description
                    // (logbook_ui_format_quest); a PC of low intelligence reads the dumb wording
                    // (quest_copy_description).
                    QuestLog log = _demo ? ((IDialogHost)_demo).QuestLog : null;
                    foreach (QuestLogEntry q in story.QuestJournal.LogbookEntries())
                    {
                        QuestState state = q.State;
                        string label = Ui(QuestStateBase + (int)state) ?? QuestLog.Label(state);
                        string entry = $"{QuestStamp(q.Time)}{label}\n{log?.Description(q.Num, isDumb)}";
                        // The engine's per-state fonts: completed = green strike, botched/other = red strike,
                        // accepted/achieved = blue, mentioned = the plain one.
                        if (state == QuestState.Completed) entry = $"<color={InkDone}><s>{entry}</s></color>";
                        else if (state == QuestState.Botched || state == QuestState.OtherCompleted) entry = $"<color={InkBad}><s>{entry}</s></color>";
                        else if (state == QuestState.Accepted || state == QuestState.Achieved) entry = $"<color={InkActive}>{entry}</color>";
                        else entry = $"<color={InkPlain}>{entry}</color>";
                        _entries.Add(entry);
                    }

                    break;

                case LogbookSection.Reputations:
                    foreach (int rep in story.Reputations)
                    {
                        _entries.Add(Dated(story.ReputationTime(rep), ReputationRules.Name(rep)));
                    }
                    break;

                case LogbookSection.KillsInjuries:
                    AddCombatHistory(_localPlayer.Character);
                    break;

                case LogbookSection.Background:
                    AddBackground(_hero.Background?.Body);
                    break;

                case LogbookSection.Keys:
                    // "Keyring Contents" (logbook_ui.c:1442, item_get_keys): the keys on the player's ring,
                    // each by its line of gamekey.mes — a key that is not on a ring is not listed.
                    World.WorldObject body = _localPlayer.Character.Body;
                    if (body && _demo)
                        foreach (int keyId in World.ItemRules.KeysOnRing(body))
                        {
                            string name = _texts.Key(keyId);
                            _entries.Add(string.IsNullOrEmpty(name) ? _texts.Own("Key %1", keyId) : name);
                        }

                    break;

                case LogbookSection.BlessingsCurses:
                    int blessing = 0, curse = 0;
                    while (blessing < story.Blessings.Count || curse < story.Curses.Count)
                    {
                        // Retail 0x53FEC9 takes the blessing first on equal timestamps.
                        bool bless = curse >= story.Curses.Count || (blessing < story.Blessings.Count &&
                            story.Blessings[blessing].Time <= story.Curses[curse].Time);
                        BlessCurseMark mark = bless ? story.Blessings[blessing++] : story.Curses[curse++];
                        string text = Dated(mark.Time, _tables.Marks(bless)?.Get(mark.Id)?.LogEntry);
                        _entries.Add($"<color={(bless ? InkActive : InkBad)}>{text}</color>");
                    }
                    break;
            }
        }

        private string Dated(long time, string text)
            => time > 0 ? $"{QuestStamp(time)}\n{text}" : text ?? string.Empty;

        private void AddCombatHistory(PlayerCharacter pc)
        {
            Logbook lb = pc.Story.Logbook;
            _entries.Add($"{Ui(26)}: {lb.TotalKills}");
            void Row(int id, Logbook.Record record) => _entries.Add($"{Ui(id)}: {record.Name ?? "-----"}");
            Row(27, lb.Strongest);
            Row(28, lb.Weakest);
            Row(29, lb.MostGood);
            Row(30, lb.MostEvil);
            Row(31, lb.MostMagical);
            Row(32, lb.MostTechnical);
            _entries.Add(string.Empty); // logbook_ui_draw_text returns -1 here, starting the injuries on a new page.
            _entries.Add(Ui(33));

            // Only the most recent occurrence of each active condition is left unstruck.
            int flags = pc.Body ? pc.Body.CritterFlags : 0;
            bool[] active = {
                pc.Status.Blind || (flags & 0x80) != 0,
                pc.Status.CrippledArm || (flags & 0x300) != 0,
                pc.Status.CrippledLeg || (flags & 0x400) != 0,
                pc.Effects.Count(50) > 0
            };
            int start = _entries.Count;
            for (int i = lb.Injuries.Count - 1; i >= 0; i--)
            {
                LogbookInjury injury = lb.Injuries[i];
                int kind = (int)injury.Kind;
                if ((uint)kind >= active.Length) continue;
                string name = injury.Description != 0 ? _texts.Description(injury.Description) : null;
                string line = $"{Ui(34 + kind)} {name ?? injury.Attacker}";
                _entries.Add(active[kind] ? line : $"<s>{line}</s>");
                active[kind] = false;
            }
            _entries.Reverse(start, _entries.Count - start);
        }

        private string Ui(int key) => _texts?.File("mes/logbk_ui.mes")?.Get(key);

        // logbook_ui_format_timestamp (0x5403C0): "Jan 1, 1885  10:05am    ". A record carried over from a
        // save that kept no times has none to show.
        private string QuestStamp(long time)
        {
            if (time <= 0) return "";
            World.GameCalendar.Split(time, _tables.StartYear, out int year, out int month, out int day, out int hour, out int minute);
            char half = hour < 12 ? 'a' : 'p';
            if (hour == 0) hour = 12;
            else if (hour > 12) hour -= 12;
            return $"{Ui(month + MonthNameBase) ?? month.ToString()} {day}, {year}  {hour}:{minute:00}{half}m    ";
        }

        private string TabTitle(LogbookSection s) => Ui((int)s) ?? s switch
        {
            LogbookSection.RumorsNotes => "Rumors & Notes",
            LogbookSection.Quests => "Quests",
            LogbookSection.Reputations => "Reputations",
            LogbookSection.BlessingsCurses => "Blessings & Curses",
            LogbookSection.KillsInjuries => "Kills & Injuries",
            LogbookSection.Background => "Background",
            LogbookSection.Keys => "Keys",
            _ => "Logbook",
        };

        private void Clear()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i]) Destroy(_spawned[i]);
            _spawned.Clear();
        }
    }
}
