using System;
using ApanasikDI;
using Arcanum.Runtime.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The "how many" tab of the rotating window (engine <c>INTGAME_MODE_QUANTITY</c>, intgame.c:4647):
    /// art 298 at (196, 492), a count that starts at 0 and may go up to the size of the stack, and five
    /// buttons — Take All (the whole stack; it does not confirm), plus and minus, OK and Cancel. Digits
    /// add to the count on its right, clamped to the stack; Backspace and Delete take the last digit off;
    /// Enter is OK. Asked whenever gold or ammunition is to leave its holder by anything but looting.
    /// Built by <c>InterfaceHudBuilder</c>.
    /// </summary>
    public sealed class QuantityTray : MonoBehaviour
    {
        [SerializeField] private Button TakeAllButton;
        [SerializeField] private Button PlusButton;
        [SerializeField] private Button MinusButton;
        [SerializeField] private Button OkButton;
        [SerializeField] private Button CancelButton;
        [SerializeField] private TMP_Text Number;
        [SerializeField] private Image Icon;

        [Inject(true)] private UiSpriteProvider _sprites;
        [Inject(true)] private GameEvents _events;

        private bool _isBound;
        private bool _hasContext;
        private int _max;
        private Action<int> _confirmed;
        private Action _cancelled;

        private int _closedFrame = -1;
        public bool IsOpen => gameObject.activeSelf;
        internal bool OwnsInput => IsOpen || _closedFrame == Time.frameCount;

        /// <summary>The count as it stands.</summary>
        public int Quantity { get; private set; }

        private void Awake()
        {
            if (TakeAllButton) TakeAllButton.onClick.AddListener(() => Set(_max));
            if (PlusButton) PlusButton.onClick.AddListener(() => Set(Quantity + 1));
            if (MinusButton) MinusButton.onClick.AddListener(() => Set(Quantity - 1));
            if (OkButton) OkButton.onClick.AddListener(Confirm);
            if (CancelButton) CancelButton.onClick.AddListener(Cancel);
        }

        /// <summary>Asks how many of a stack of <paramref name="max"/>. <paramref name="confirmed"/> gets
        /// the count on OK — also 0, which the engine takes as "none" (sub_578B80).</summary>
        public void Ask(int max, Sprite icon, Action<int> confirmed, Action cancelled = null)
        {
            if (IsOpen) Cancel();
            _max = Mathf.Max(1, max);
            _confirmed = confirmed;
            _cancelled = cancelled;
            gameObject.SetActive(true);
            if (!_isBound && _sprites != null)
            {
                UiSpriteBinder.BindAll(gameObject, _sprites);
                _isBound = true;
            }

            if (Icon)
            {
                Icon.sprite = icon;
                Icon.enabled = icon;
            }

            // The keys are the count's while it is asked: the window under it must not hear Esc.
            InputMap.Instance.PushContext(InputContext.TextEntry);
            _hasContext = true;
            Set(0);
        }

        /// <summary>Sets the count, held to 0 … the stack.</summary>
        public void Set(int quantity)
        {
            Quantity = Mathf.Clamp(quantity, 0, _max);
            if (Number) Number.text = Quantity.ToString();
        }

        /// <summary>The OK button.</summary>
        public void Confirm()
        {
            if (!IsOpen) return;
            Action<int> confirmed = _confirmed;
            int quantity = Quantity;
            Close();
            _events?.Ui.Raise(UiSound.ButtonClick);
            confirmed?.Invoke(quantity);
        }

        /// <summary>The Cancel button.</summary>
        public void Cancel()
        {
            if (!IsOpen) return;
            Action cancelled = _cancelled;
            Close();
            cancelled?.Invoke();
        }

        private void Close()
        {
            _closedFrame = Time.frameCount;
            _confirmed = null;
            _cancelled = null;
            if (_hasContext) InputMap.Instance.PopContext(InputContext.TextEntry);
            _hasContext = false;
            gameObject.SetActive(false);
        }

        private void OnDisable()
        {
            if (_hasContext) InputMap.Instance.PopContext(InputContext.TextEntry);
            _hasContext = false;
        }

        private void Update()
        {
            GameInput input = GameInput.Instance;
            for (int digit = 0; digit <= 9; digit++)
            {
                if (!input.KeyDown(KeyCode.Keypad0 + digit) && !input.KeyDown(KeyCode.Alpha0 + digit)) continue;
                Set(Quantity * 10 + digit > _max ? _max : Quantity * 10 + digit); // intgame.c:2403
                return;
            }

            if (input.KeyDown(KeyCode.Backspace) || input.KeyDown(KeyCode.Delete)) Set(Quantity / 10);
            else if (input.KeyDown(KeyCode.Return) || input.KeyDown(KeyCode.KeypadEnter)) Confirm();
            else if (input.KeyDown(KeyCode.Escape)) Cancel();
        }
    }
}
