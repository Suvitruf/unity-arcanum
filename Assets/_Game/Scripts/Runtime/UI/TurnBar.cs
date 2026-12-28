using ApanasikDI;
using Arcanum.Runtime.Combat;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The turn-based action-point bar (engine ui/combat_ui.c): the AP_Bar strip (art 294 at 222,412 —
    /// just above the bottom panel) with 20 lights at the engine's slot positions and the end-turn arrow
    /// (art 297) on the right. It is there for as long as turns are taken.
    /// <para>On the player's turn the lights are, from the left: green (art 295) for the points that
    /// would be left after the action under the pointer, orange (art 296) for the points that action
    /// would take, red (art 315) for the points the pool is short of (<c>sub_56F430</c>); the rest are
    /// dark. On anybody else's turn three green lights run along the bar, a slot every 100 ms
    /// (<c>combat_ui_refresh</c>). The component stays active and drives the panel child.</para>
    /// </summary>
    public sealed class TurnBar : MonoBehaviour
    {
        private const float SweepSeconds = 0.1f; // ANIM_UI_EVENT_TYPE_REFRESH_COMBAT_UI, 100 ms of real time

        [SerializeField] private GameObject _panel;      // the bar visuals (art 294 + dots + button)
        [SerializeField] private Image[] _dots = new Image[ActionPointLights.Slots];
        [SerializeField] private Button _endTurnBtn;     // art 297
        [SerializeField] private Sprite Available, Cost, Deficit;

        [Inject] private World.ArcanumSectorDemo _demo;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private GameEvents _events;

        private readonly Sprite[] _lit = new Sprite[ActionPointLights.Slots];
        private Sprite _green, _orange, _red;
        private int _shown = -1; // what the lights were last laid out from: no sprites are assigned twice
        private int _sweep;      // dword_680EB4
        private float _sweepAt;

        /// <summary>The lights as they are shown, a letter a slot: g, o, r, or a dot for a dark one.
        /// Empty while the bar is away.</summary>
        public string Lights
        {
            get
            {
                if (!_panel || !_panel.activeSelf) return "";
                var text = new char[_lit.Length];
                for (int i = 0; i < _lit.Length; i++)
                    text[i] = !_lit[i] ? '.' : _lit[i] == _green ? 'g' : _lit[i] == _orange ? 'o' : 'r';
                return new string(text);
            }
        }

        private void Awake()
        {
            _green = Available;
            _orange = Cost;
            _red = Deficit;
            if (_endTurnBtn) _endTurnBtn.onClick.AddListener(() =>
            {
                if (_demo && _demo.TryEndPlayerTurn()) _events?.Ui.Raise(UiSound.ButtonClick);
            });
        }

        private void Update()
        {
            var cm = _demo ? _demo.Combat : null;
            bool show = cm != null && cm.TurnBasedActive;
            if (_panel && _panel.activeSelf != show)
            {
                _panel.SetActive(show);
                _shown = -1;
                _sweep = 0; // combat_ui_create
                _sweepAt = 0f;
            }
            if (!show) return;

            if (!_green && _sprites != null)
            {
                _green = _sprites.GetInterfaceSprite(295);  // AP_Green.ART
                _orange = _sprites.GetInterfaceSprite(296); // AP_Orange.ART
                _red = _sprites.GetInterfaceSprite(315);    // AP_Red.ART
                UiSpriteBinder.BindAll(_panel, _sprites);    // the bar strip + end-turn button art
                if (_endTurnBtn)
                {
                    string path = _sprites.InterfacePath(297);
                    _endTurnBtn.transition = Selectable.Transition.SpriteSwap;
                    _endTurnBtn.spriteState = new SpriteState
                    {
                        highlightedSprite = _sprites.GetButtonSprite(path, 2),
                        pressedSprite = _sprites.GetButtonSprite(path, 1)
                    };
                }
            }

            if (cm.Current == _demo.LocalCritter)
            {
                ActionPointLights.Split(cm.ActionPoints, cm.RequiredActionPoints, out int green, out int orange, out int red);
                int key = green | (orange << 5) | (red << 10);
                if (key == _shown) return;
                _shown = key;
                for (int i = 0; i < _lit.Length; i++)
                    _lit[i] = i < green ? _green : i < green + orange ? _orange : i < green + orange + red ? _red : null;
                Apply();
                return;
            }

            // Somebody else's turn: three lights run along the bar.
            if (Time.unscaledTime < _sweepAt) return;
            _sweepAt = Time.unscaledTime + SweepSeconds;
            if (_sweep >= ActionPointLights.Slots) _sweep = 0;
            ActionPointLights.Sweep(_sweep, out int a, out int b, out int c);
            for (int i = 0; i < _lit.Length; i++) _lit[i] = i == a || i == b || i == c ? _green : null;
            _sweep++;
            _shown = -1;
            Apply();
        }

        private void Apply()
        {
            for (int i = 0; i < _lit.Length && i < _dots.Length; i++)
            {
                if (!_dots[i]) continue;
                _dots[i].sprite = _lit[i];
                _dots[i].enabled = _lit[i];
            }
        }
    }
}
