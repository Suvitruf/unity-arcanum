using ApanasikDI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>Render frame-rate cap modes exposed by the in-game dropdown.</summary>
    public enum FrameRateMode { Fps30 = 0, Fps60 = 1, Unlimited = 2 }

    /// <summary>
    /// Runtime frame-rate cap with a small on-screen dropdown (30 / 60 / Unlimited) — a UGUI button in the
    /// top-right corner, built in code (<see cref="PlainUi"/>).
    ///
    /// The game's animation is fps-independent (sprite clips cycle at the art's baked fps, heartbeat/combat
    /// run on ms timers), so this knob only affects *render* smoothness — camera pan/zoom and input latency.
    /// Made by <see cref="GameApplication"/>, so it is there in every scene; keeps the choice in
    /// <see cref="PlayerPrefs"/>. Toggle the widget with the frame-rate action (F4).
    /// </summary>
    public sealed class FrameRateSettings : MonoBehaviour
    {
        [Inject] private Controls.InputMap _keys;

        private const string PrefKey = "arcanum.framerate.mode";
        private const int CanvasOrder = 1000; // over the game's interface and the other panels
        private const float Width = 116f, RowHeight = 22f, Pad = 6f;
        private const double RateTolerance = 0.01; // a 59.94 Hz display is one of 60

        // mode, label, target fps (-1 = uncapped)
        private static readonly (FrameRateMode mode, string label, int cap)[] Modes =
        {
            (FrameRateMode.Fps30, "30 FPS", 30),
            (FrameRateMode.Fps60, "60 FPS", 60),
            (FrameRateMode.Unlimited, "Unlimited", -1),
        };

        private FrameRateMode _mode;
        private bool _expanded;
        private bool _visible = true;
        private double _refreshRate; // of the display the cap was set for

        // rolling fps readout (unscaled so it's honest while paused)
        private float _accum;
        private int _accumFrames;
        private float _fps;

        private GameObject _widget;
        private TMP_Text _current;
        private GameObject[] _choices;
        private TMP_Text[] _choiceCaptions;

        private void Awake()
        {
            _mode = (FrameRateMode)PlayerPrefs.GetInt(PrefKey, (int)DefaultMode);
            Apply(_mode);
        }

        /// <summary>Set and persist the cap. Public so a future settings window can drive it too.</summary>
        public void SetMode(FrameRateMode mode)
        {
            _mode = mode;
            Apply(mode);
            PlayerPrefs.SetInt(PrefKey, (int)mode);
            PlayerPrefs.Save();
        }

        private void Apply(FrameRateMode mode)
        {
            // VSync is disabled so the explicit cap is honoured exactly: VSync forces the display's refresh,
            // which can only hit its own divisors (a 30 cap is unreachable on a 144Hz panel, 60 on 75Hz, …).
            // On a Mac a frame for every refresh is shown evenly with VSync alone, and nothing shows 60
            // evenly on 120 Hz: not every second refresh, not rendering every second frame
            // (measured). The cap is set in both cases, it is ignored while VSync is on.
            int cap = CapFor(mode);
            _refreshRate = Screen.currentResolution.refreshRateRatio.value;
            QualitySettings.vSyncCount = PacedByDisplay && IsEveryRefresh(cap, _refreshRate) ? 1 : 0;
            Application.targetFrameRate = cap;
        }

        private static bool PacedByDisplay => Application.platform == RuntimePlatform.OSXPlayer;

        // Until the player chooses.
        private static FrameRateMode DefaultMode => PacedByDisplay ? FrameRateMode.Unlimited : FrameRateMode.Fps60;

        /// <summary>Whether a cap asks for a frame at every refresh of the display: there is none, or it is
        /// the refresh rate itself.</summary>
        public static bool IsEveryRefresh(int cap, double refreshRate)
            => cap < 0 || (refreshRate > 0d && System.Math.Abs(cap / refreshRate - 1d) < RateTolerance);

        private static int CapFor(FrameRateMode mode)
        {
            foreach ((FrameRateMode m, _, int cap) in Modes)
                if (m == mode) return cap;
            return -1;
        }

        private static string LabelFor(FrameRateMode mode)
        {
            foreach ((FrameRateMode m, string label, _) in Modes)
                if (m == mode) return label;
            return "FPS";
        }

        private void Update()
        {
            if (_keys.DownGlobal(Controls.GameAction.ToggleFrameRate)) _visible = !_visible;

            _accum += Time.unscaledDeltaTime;
            _accumFrames++;
            bool measured = _accum >= 0.5f;
            if (measured)
            {
                _fps = _accumFrames / _accum;
                _accum = 0f;
                _accumFrames = 0;
                // The window went to another display, or the display's own rate was changed.
                if (PacedByDisplay && Screen.currentResolution.refreshRateRatio.value != _refreshRate) Apply(_mode);
            }

            if (_widget && _widget.activeSelf != _visible) _widget.SetActive(_visible);
            if (!_visible) return;
            if (!_widget) Build();
            else if (!measured) return;
            ShowState();
        }

        // The button in the top-right corner and the three choices that drop from it, on a canvas over
        // everything else. The scene's own event system serves it: a widget that outlives scenes must
        // not leave one of its own behind for the next scene to collide with.
        private void Build()
        {
            Canvas canvas = PlainUi.Canvas("FrameRate", transform, CanvasOrder, interactive: false);
            canvas.gameObject.AddComponent<GraphicRaycaster>();
            _widget = canvas.gameObject;
            RectTransform column = PlainUi.Column("Panel", canvas.transform, filled: false, spacing: 1f, padding: 0);
            column.anchorMin = column.anchorMax = column.pivot = Vector2.one;
            column.anchoredPosition = new Vector2(-Pad, -Pad);
            column.sizeDelta = new Vector2(Width, 0f);
            column.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _current = PlainUi.Caption(PlainUi.Button(column, "", ToggleChoices, height: RowHeight));
            _choices = new GameObject[Modes.Length];
            _choiceCaptions = new TMP_Text[Modes.Length];
            for (int i = 0; i < Modes.Length; i++)
            {
                FrameRateMode mode = Modes[i].mode;
                Button choice = PlainUi.Button(column, "", () => Choose(mode), height: RowHeight);
                _choices[i] = choice.gameObject;
                _choiceCaptions[i] = PlainUi.Caption(choice);
                choice.gameObject.SetActive(false);
            }
        }

        private void ToggleChoices()
        {
            _expanded = !_expanded;
            ShowState();
        }

        private void Choose(FrameRateMode mode)
        {
            SetMode(mode);
            _expanded = false;
            ShowState();
        }

        private void ShowState()
        {
            _current.text = $"{LabelFor(_mode)}   {_fps:0} fps";
            for (int i = 0; i < Modes.Length; i++)
            {
                if (_choices[i].activeSelf != _expanded) _choices[i].SetActive(_expanded);
                if (_expanded) _choiceCaptions[i].text = (Modes[i].mode == _mode ? "> " : "") + Modes[i].label;
            }
        }
    }
}
