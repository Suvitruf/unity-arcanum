using System.Collections.Generic;
using System.Text;
using ApanasikDI;
using Arcanum.Formats.Quest;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Debug quest panel (F2): seeds and inspects quest state with real logbook data, so the journal,
    /// notifications, and save persistence can be tested without hunting for quest-giving NPCs. The first
    /// button reinitialises to the default state and gives the starting quest; the per-quest rows set any
    /// state (which fires the same <c>QuestChanged</c> path that dialog <c>qu</c> effects use). A plain
    /// UGUI panel built in code (<see cref="PlainUi"/>) the first time it is opened.
    /// </summary>
    public sealed class QuestDebugPanel : MonoBehaviour
    {
        [Inject] private Controls.InputMap _keys;

        private const int MaxQuests = 30;    // the first 30 real quests
        private const int CanvasOrder = 900; // over the game's interface, under the corner overlays
        private const float PanelWidth = 620f;

        private static readonly (string Caption, QuestState State)[] Actions =
        {
            ("Mention", QuestState.Mentioned),
            ("Accept", QuestState.Accepted),
            ("Complete", QuestState.Completed),
            ("Botch", QuestState.Botched),
            ("Clear", QuestState.Unknown),
        };

        private readonly List<int> _nums = new List<int>();
        private readonly List<Row> _rows = new List<Row>();
        private QuestLog _log;
        private LocalPlayer _player;
        private System.Action _reinit;
        private GameObject _root;
        private RectTransform _list;
        private ScrollRect _scroll;
        private TMP_Text _header;
        private bool _isListStale = true;

        public bool IsOpen { get; private set; }

        public void Init(QuestLog log, LocalPlayer player, System.Action reinit)
        {
            _log = log;
            _player = player;
            _reinit = reinit;
            _nums.Clear();
            if (log != null)
            {
                foreach (int num in log.Numbers)
                {
                    _nums.Add(num);
                    if (_nums.Count >= MaxQuests) break;
                }
            }
            _isListStale = true;
        }

        /// <summary>The panel as shown, for probes: whether it is open and one "#number [state]" per
        /// quest row.</summary>
        public string Describe()
        {
            var text = new StringBuilder($"open={IsOpen} rows={_rows.Count}");
            CharacterStory story = Story;
            if (story != null)
                foreach (Row row in _rows) text.Append($" #{row.Num}[{QuestLog.Label((QuestState)story.Quest(row.Num))}]");
            return text.ToString();
        }

        private CharacterStory Story => _player != null && _player.Character != null ? _player.Character.Story : null;

        private void Update()
        {
            if (_keys.DownGlobal(Controls.GameAction.ToggleQuestDebug)) IsOpen = !IsOpen;
            if (_root && _root.activeSelf != IsOpen) _root.SetActive(IsOpen);
            if (!IsOpen) return;
            if (!_root) Build();

            CharacterStory story = Story;
            if (_scroll.gameObject.activeSelf != (story != null)) _scroll.gameObject.SetActive(story != null);
            if (story == null)
            {
                if (!_isListStale) _header.text = "(no player yet)";
                _isListStale = true; // the header is written again with the list
                return;
            }
            if (_isListStale) FillList();
            foreach (Row row in _rows)
            {
                int state = story.Quest(row.Num);
                if (state == row.ShownState) continue;
                row.ShownState = state;
                row.Label.text = $"#{row.Num}  [{QuestLog.Label((QuestState)state)}]  {row.Description}";
            }
        }

        private void OnDestroy()
        {
            if (_root) Destroy(_root);
        }

        // ── construction ───────────────────────────────────────────────────────────────────────────────

        private void Build()
        {
            Canvas canvas = PlainUi.Canvas("QuestDebug", null, CanvasOrder);
            _root = canvas.gameObject;
            RectTransform panel = PlainUi.Column("Panel", canvas.transform, spacing: 6f, padding: 10);
            panel.anchorMin = new Vector2(0.5f, 0.14f); // 72% of the screen's height, centred
            panel.anchorMax = new Vector2(0.5f, 0.86f);
            panel.sizeDelta = new Vector2(PanelWidth, 0f);

            PlainUi.Label(panel, "<b>Quest Debug</b>", 16f);
            PlainUi.Button(panel, "Reinit quests (default) + give starting quest", () => _reinit?.Invoke(), height: 30f);
            _header = PlainUi.Label(panel, "(no player yet)", 12f);
            _header.fontStyle = FontStyles.Bold;
            _scroll = PlainUi.Scroll("List", panel, out _list);
            PlainUi.Size(_scroll, flexibleHeight: 1f);
            PlainUi.Button(panel, "Close", () => IsOpen = false);
        }

        private void FillList()
        {
            _isListStale = false;
            _header.text = $"Set quest state — real logbook data ({_nums.Count} of {(_log != null ? _log.Count : 0)} quests):";
            PlainUi.Clear(_list);
            _rows.Clear();
            foreach (int num in _nums)
            {
                int quest = num;
                RectTransform box = PlainUi.Column($"Quest{num}", _list, spacing: 3f, padding: 5);
                box.GetComponent<Image>().color = PlainUi.ListColor;
                var row = new Row
                {
                    Num = num,
                    Description = Trunc(_log != null ? _log.Description(num) : null, 80),
                    Label = PlainUi.Label(box, "", 11f),
                    ShownState = int.MinValue,
                };
                RectTransform buttons = PlainUi.Row("Buttons", box);
                foreach ((string caption, QuestState state) in Actions)
                {
                    Button button = PlainUi.Button(buttons, caption, () => Set(quest, state), height: 20f);
                    button.name = caption;
                    PlainUi.Size(button, flexibleWidth: 1f);
                }
                _rows.Add(row);
            }
        }

        private void Set(int quest, QuestState state)
        {
            CharacterStory story = Story;
            if (story != null) story.ForceSetQuest(quest, (int)state);
        }

        private static string Trunc(string s, int n)
            => string.IsNullOrEmpty(s) ? "(no description)" : (s.Length <= n ? s : s.Substring(0, n) + "…");

        private sealed class Row
        {
            public int Num;
            public string Description;
            public TMP_Text Label;
            public int ShownState;
        }
    }
}
