using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.Combat
{
    /// <summary>
    /// Optional combat HUD: a health bar over the head of everyone in the fight (framed in yellow for the
    /// one whose turn it is, a status word under it), and a strip under the interface's top bar with the
    /// mode, whose turn it is, the action points, and the "toggle mode" / "end turn" buttons. Shown only
    /// while a fight is active; the data all comes from <see cref="CombatManager"/>.
    /// <para>Enabled by ExtraCombatHud alongside the turn-order strip. Built in code on its own canvas, which scales
    /// like the interface and is drawn under it, so an open window covers the bars. Added to the demo
    /// object at startup.</para>
    /// </summary>
    public sealed class CombatHud : MonoBehaviour
    {
        [Inject] private InputMap _keys;
        [Inject] private GameTexts _texts;

        // Sizes in the classic interface's 800×600 units.
        private const float BarWidth = 26f, BarHeight = 3f, HeadOffset = 1.4f;
        private const float StripTop = 102f, StripWidth = 236f, StripHeight = 14f, ButtonHeight = 15f;
        private const int CanvasOrder = -10; // under the interface's canvas (0)

        private static readonly Color EmptyColor = new Color(0.25f, 0f, 0f, 0.85f);
        private static readonly Color PanelColor = new Color(0.05f, 0.05f, 0.06f);
        private static readonly Color ButtonColor = new Color(0.2f, 0.2f, 0.22f);

        private readonly List<Bar> _bars = new List<Bar>();
        private ArcanumSectorDemo _world;
        private Camera _cam;
        private GameObject _root;
        private RectTransform _barLayer;
        private TMP_Text _status, _toggleLabel, _endTurnLabel;
        private Button _toggle, _endTurn;
        private CombatMode _shownMode;
        private Critter _shownCurrent;
        private int _shownAp = int.MinValue;

        /// <summary>The HUD as shown, for probes: whether it is up, the strip's line, the bars on screen
        /// and whether "end turn" is offered.</summary>
        public string Describe()
        {
            if (!_root || !_root.activeSelf) return "shown=False";
            int bars = 0;
            foreach (Bar bar in _bars)
                if (bar.Root.gameObject.activeSelf) bars++;
            return $"shown=True strip='{_status.text}' bars={bars} endturn={_endTurn.gameObject.activeSelf}";
        }

        private void Awake()
        {
            _world = GetComponent<ArcanumSectorDemo>();
            _cam = Camera.main;
        }

        private void LateUpdate()
        {
            CombatManager combat = _world ? _world.Combat : null;
            bool active = combat != null && combat.CombatActive && _world.Gameplay.ExtraCombatHud && _cam;
            if (!_root)
            {
                if (!active) return;
                Build();
                _root.SetActive(false);
            }
            if (_root.activeSelf != active)
            {
                _root.SetActive(active);
                if (active) NameButtons();
            }
            if (!active) return;

            ShowStatus(combat);
            int used = 0;
            IReadOnlyList<Critter> combatants = combat.Fighters;
            for (int i = 0; i < combatants.Count; i++)
            {
                Critter critter = combatants[i];
                if (critter == null || !critter.Body || critter.Body.IsDead) continue;
                if (critter.Body.View && critter.Body.View.forceRenderingOff) continue; // under a roof
                Vector3 screen = _cam.WorldToScreenPoint(critter.Body.transform.position + Vector3.up * HeadOffset);
                if (screen.z <= 0f) continue; // behind the camera
                if (used == _bars.Count) _bars.Add(new Bar(_barLayer));
                _bars[used++].Show(screen, critter, critter == combat.Current);
            }
            for (int i = used; i < _bars.Count; i++) _bars[i].Hide();
        }

        private void ShowStatus(CombatManager combat)
        {
            bool turnBased = combat.TurnBasedActive;
            if (_endTurn.gameObject.activeSelf != turnBased) _endTurn.gameObject.SetActive(turnBased);
            int ap = turnBased ? combat.ActionPoints : 0;
            if (combat.Mode == _shownMode && combat.Current == _shownCurrent && ap == _shownAp) return;
            _shownMode = combat.Mode;
            _shownCurrent = combat.Current;
            _shownAp = ap;
            bool isPlayer = combat.Current != null && combat.Current == _world.LocalCritter;
            _status.text = !turnBased ? _texts.Own("Real-Time")
                : isPlayer ? _texts.Own("Turn-Based — your turn — AP %1", ap)
                : _texts.Own("Turn-Based — %1's turn — AP %2", Name(combat.Current), ap);
        }

        // The buttons say which keys do the same; the keys can be rebound.
        private void NameButtons()
        {
            _toggleLabel.text = _texts.Own("Toggle Mode (%1)", ControlNames.KeyName(_keys.BindingOf(GameAction.ToggleCombatMode)));
            _endTurnLabel.text = _texts.Own("End Turn (%1)", ControlNames.KeyName(_keys.BindingOf(GameAction.EndTurn)));
        }

        private void OnToggleMode()
        {
            if (_world) _world.Combat.ToggleMode();
        }

        private void OnEndTurn()
        {
            if (_world) _world.TryEndPlayerTurn();
        }

        private static string Name(Critter critter) => critter != null && critter.Body ? critter.Body.DisplayName : "?";

        // ── construction ───────────────────────────────────────────────────────────────────────────────

        private void Build()
        {
            _root = new GameObject("CombatHud", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _root.transform.SetParent(transform, false);
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasOrder;
            var scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(800f, 600f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            _barLayer = Child("Bars", _root.transform);
            _barLayer.anchorMin = Vector2.zero;
            _barLayer.anchorMax = Vector2.one;
            _barLayer.offsetMin = _barLayer.offsetMax = Vector2.zero;

            RectTransform strip = Child("Strip", _root.transform, typeof(Image));
            strip.anchorMin = strip.anchorMax = strip.pivot = new Vector2(0.5f, 1f);
            strip.anchoredPosition = new Vector2(0f, -StripTop);
            strip.sizeDelta = new Vector2(StripWidth, StripHeight);
            strip.GetComponent<Image>().color = PanelColor;
            _status = Text("Status", strip, 8.5f);
            Stretch(_status.rectTransform);

            float half = (StripWidth - 2f) / 2f;
            _toggle = MakeButton("ToggleMode", strip, -half / 2f - 1f, half, out _toggleLabel);
            _toggle.onClick.AddListener(OnToggleMode);
            _endTurn = MakeButton("EndTurn", strip, half / 2f + 1f, half, out _endTurnLabel);
            _endTurn.onClick.AddListener(OnEndTurn);
        }

        // A button hanging under the strip, its centre at x from the strip's middle.
        private static Button MakeButton(string name, RectTransform strip, float x, float width, out TMP_Text label)
        {
            RectTransform rect = Child(name, strip, typeof(Image), typeof(Button));
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(x, -2f);
            rect.sizeDelta = new Vector2(width, ButtonHeight);
            var image = rect.GetComponent<Image>();
            image.color = ButtonColor;
            var button = rect.GetComponent<Button>();
            button.targetGraphic = image;
            label = Text("Label", rect, 8f);
            Stretch(label.rectTransform);
            return button;
        }

        private static TMP_Text Text(string name, RectTransform parent, float size)
        {
            RectTransform rect = Child(name, parent, typeof(TextMeshProUGUI));
            var text = rect.GetComponent<TextMeshProUGUI>();
            text.fontSize = size;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }

        private static RectTransform Child(string name, Transform parent, params System.Type[] components)
        {
            var child = new GameObject(name, typeof(RectTransform));
            child.transform.SetParent(parent, false);
            foreach (System.Type component in components) child.AddComponent(component);
            return (RectTransform)child.transform;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        // One combatant's bar: a frame (yellow on its turn), the empty track, the fill, a status word.
        private sealed class Bar
        {
            public readonly RectTransform Root;
            private readonly Image _frame, _fill;
            private readonly RectTransform _fillRect;
            private readonly TMP_Text _label;
            private string _status;

            public Bar(RectTransform layer)
            {
                Root = Child("Bar", layer, typeof(Image));
                Root.anchorMin = Root.anchorMax = Vector2.zero;
                Root.pivot = new Vector2(0.5f, 1f); // hangs from the point above the head
                Root.sizeDelta = new Vector2(BarWidth + 2f, BarHeight + 2f);
                _frame = Root.GetComponent<Image>();
                _frame.raycastTarget = false;

                RectTransform track = Child("Track", Root, typeof(Image));
                Stretch(track);
                track.offsetMin = Vector2.one;
                track.offsetMax = -Vector2.one;
                var trackImage = track.GetComponent<Image>();
                trackImage.color = EmptyColor;
                trackImage.raycastTarget = false;

                _fillRect = Child("Fill", track, typeof(Image));
                _fillRect.anchorMin = Vector2.zero;
                _fillRect.anchorMax = new Vector2(0f, 1f);
                _fillRect.pivot = new Vector2(0f, 0.5f);
                _fillRect.offsetMin = _fillRect.offsetMax = Vector2.zero;
                _fill = _fillRect.GetComponent<Image>();
                _fill.raycastTarget = false;

                _label = Text("Status", Root, 7f);
                _label.rectTransform.anchorMin = _label.rectTransform.anchorMax = new Vector2(0.5f, 0f);
                _label.rectTransform.pivot = new Vector2(0.5f, 1f);
                _label.rectTransform.sizeDelta = new Vector2(BarWidth + 20f, 9f);
                _label.color = Color.yellow;
                _label.text = "";
            }

            public void Show(Vector3 screen, Critter critter, bool isCurrent)
            {
                if (!Root.gameObject.activeSelf) Root.gameObject.SetActive(true);
                Root.position = new Vector3(screen.x, screen.y, 0f); // an overlay canvas: world units are pixels
                float ratio = critter.Stats.MaxHp > 0 ? Mathf.Clamp01((float)critter.Stats.Hp / critter.Stats.MaxHp) : 0f;
                _frame.color = isCurrent ? Color.yellow : Color.black;
                _fillRect.sizeDelta = new Vector2(BarWidth * ratio, 0f);
                _fill.color = Color.Lerp(Color.red, Color.green, ratio);
                string status = critter.Status?.Label;
                if (status == _status) return;
                _status = status;
                _label.text = status ?? "";
            }

            public void Hide()
            {
                if (Root.gameObject.activeSelf) Root.gameObject.SetActive(false);
            }
        }
    }
}
