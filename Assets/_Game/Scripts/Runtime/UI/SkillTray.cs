using ApanasikDI;
using Arcanum.Runtime.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The HUD's skills tab (engine <c>skill_ui.c</c> over the rotating window: art 274 at (196, 492),
    /// opened by the Skills button or its key). Four buttons — Prowling, Pick Pocket, Disarm Traps, Repair
    /// (<c>intgame.c:420</c>) — and a caption that names the one under the pointer
    /// (<c>mes/skill_ui.mes</c> 100–103). The world owns what a button does. Built by
    /// <c>InterfaceHudBuilder</c>.
    /// </summary>
    public sealed class SkillTray : MonoBehaviour
    {
        private const int NameLine = 100; // skill_ui.mes 100–103

        public const int ButtonCount = World.ArcanumSectorDemo.SkillButtonCount;

        [SerializeField] private Button[] Buttons = new Button[ButtonCount];
        [SerializeField] private TMP_Text Caption;

        [Inject] private World.ArcanumSectorDemo _demo;
        [Inject] private World.GameTexts _texts;
        [Inject] private World.Hotkeys _hotkeys;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private GameEvents _events;
        [Inject] private GameInput _input;

        private bool _isBound;
        private int _hovered = -1;

        public bool IsOpen => gameObject.activeSelf;

        private void Awake()
        {
            for (int i = 0; i < Buttons.Length; i++)
            {
                int index = i;
                if (Buttons[i]) Buttons[i].onClick.AddListener(() => Press(index));
            }
        }

        public void Toggle() => Show(!gameObject.activeSelf);

        public void Show(bool shown)
        {
            if (shown == gameObject.activeSelf) return;
            gameObject.SetActive(shown);
            _events?.Ui.Raise(UiSound.ButtonClick);
            if (!shown) return;
            if (!_isBound && _sprites != null)
            {
                UiSpriteBinder.BindAll(gameObject, _sprites);
                _isBound = true;
            }

            _hovered = -1;
            if (Caption) Caption.text = "";
        }

        /// <summary>A button of the bar is pressed (engine <c>sub_579FA0(pc, index)</c>).</summary>
        public void Press(int index)
        {
            if (!_demo) return;
            _hotkeys.Remember(World.HotkeyKind.Skill, index);
            _demo.PressSkillButton(index);
        }

        private void Update()
        {
            int hovered = -1;
            Vector2 pointer = _input.PointerPosition;
            for (int i = 0; i < Buttons.Length && hovered < 0; i++)
            {
                if (Buttons[i] && RectTransformUtility.RectangleContainsScreenPoint((RectTransform)Buttons[i].transform, pointer, null))
                    hovered = i;
            }

            if (hovered == _hovered) return;
            _hovered = hovered;
            if (Caption) Caption.text = hovered >= 0 ? _texts.SkillBar(NameLine + hovered) : "";
        }
    }
}
