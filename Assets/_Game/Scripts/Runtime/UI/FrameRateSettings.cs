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
    /// Self-bootstraps before the first scene loads (no scene wiring needed), persists the choice in
    /// <see cref="PlayerPrefs"/>, and survives scene loads. Toggle the widget with the frame-rate action (F4).
    /// </summary>
    public sealed class FrameRateSettings : MonoBehaviour
    {
        private const string PrefKey = "arcanum.framerate.mode";
        private const int CanvasOrder = 1000; // over the game's interface and the other panels
        private const float Width = 116f, RowHeight = 22f, Pad = 6f;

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

        // rolling fps readout (unscaled so it's honest while paused)
        private float _accum;
        private int _accumFrames;
        private float _fps;

        private GameObject _widget;
        private TMP_Text _current;
        private GameObject[] _choices;
        private TMP_Text[] _choiceCaptions;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            var go = new GameObject(nameof(FrameRateSettings));
            DontDestroyOnLoad(go);
            go.AddComponent<FrameRateSettings>();
        }

        private void Awake()
        {
            _mode = (FrameRateMode)PlayerPrefs.GetInt(PrefKey, (int)FrameRateMode.Fps60);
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

        private static void Apply(FrameRateMode mode)
        {
            // VSync is disabled so the explicit cap is honoured exactly: VSync forces the display's refresh,
            // which can only hit its own divisors (a 30 cap is unreachable on a 144Hz panel, 60 on 75Hz, …).
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = CapFor(mode);
        }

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
            if (Controls.InputMap.Instance.DownGlobal(Controls.GameAction.ToggleFrameRate)) _visible = !_visible;

            _accum += Time.unscaledDeltaTime;
            _accumFrames++;
            bool measured = _accum >= 0.5f;
            if (measured)
            {
                _fps = _accumFrames / _accum;
                _accum = 0f;
                _accumFrames = 0;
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
