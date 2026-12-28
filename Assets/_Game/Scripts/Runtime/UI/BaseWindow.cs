using System;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Defines what happens to a window when it's closed.
    /// </summary>
    public enum WindowCloseMode
    {
        /// <summary>Destroy the window GameObject on close (one-time use)</summary>
        Destroy,
        /// <summary>Disable the window on close and reuse it next time (pooled)</summary>
        Disable
    }

    /// <summary>
    /// Base class for all UI windows and popups.
    /// Provides lifecycle methods and integration with WindowsManager.
    /// </summary>
    // [RequireComponent(typeof(Canvas))]
    public abstract class BaseWindow : MonoBehaviour
    {
        [Header("Window Settings")]
        [SerializeField]
        private bool _alwaysOnTop;

        [SerializeField]
        private bool _closeOnEscapeKey = true;

        [SerializeField]
        private bool _blockInteractionBehind = true;

        [SerializeField]
        [Tooltip("What happens when this window is closed:\n- Destroy: GameObject is destroyed (one-time use)\n- Disable: GameObject is disabled and reused next time (pooled)")]
        private WindowCloseMode _closeMode = WindowCloseMode.Disable;

        private Canvas _canvas;
        private bool _isInitialized;
        private bool _isShown;
        private WindowState _state = WindowState.Closed;

        internal bool HasMenuNavigation { get; set; }
        public bool IsShown => _isShown;
        public bool AlwaysOnTop => _alwaysOnTop;
        public bool BlockInteractionBehind => _blockInteractionBehind;
        public WindowCloseMode CloseMode => _closeMode;
        public WindowState State => _state;
        public Canvas Canvas => _canvas;

        public event Action<BaseWindow> OnWindowShown;
        public event Action<BaseWindow> OnWindowHidden;
        public event Action<BaseWindow> OnWindowClosed;

        private void Awake()
        {
            _canvas = GetComponent<Canvas>();
            // if (_canvas == null)
            // {
            //     Debug.LogError($"BaseWindow requires a Canvas component on {gameObject.name}");
            // }

            OnAwake();
        }

        /// <summary>
        /// Called once when the window is first created.
        /// Use this for one-time initialization.
        /// </summary>
        public void Initialize()
        {
            if (_isInitialized)
                return;

            _isInitialized = true;
            _state = WindowState.Initialized;
            OnInit();
        }

        /// <summary>
        /// Shows the window. Calls OnShow if not already visible.
        /// </summary>
        public void Show() => Show(false);

        /// <param name="silent">One window gives way to another that is, to the player, the same window in another mode
        /// (the map's town / world / continent views): neither plays its sound.</param>
        internal void Show(bool silent)
        {
            if (!_isInitialized)
                Initialize();

            if (_isShown)
                return;

            _isShown = true;
            _keys.PushContext(Controls.InputContext.WindowModal); // gameplay hotkeys mute
            _state = WindowState.Showing;
            gameObject.SetActive(true);

            OnShow();
            if (!silent) _events?.Ui.Raise(OpenSound);
            OnWindowShown?.Invoke(this);

            _state = WindowState.Shown;
        }

        /// <summary>
        /// Hides the window without destroying it.
        /// </summary>
        public void Hide()
        {
            if (!_isShown)
                return;

            _isShown = false;
            _keys.PopContext(Controls.InputContext.WindowModal);
            _state = WindowState.Hiding;

            OnHide();
            OnWindowHidden?.Invoke(this);

            gameObject.SetActive(false);
            _state = WindowState.Hidden;
        }

        /// <summary>
        /// Closes and cleans up the window.
        /// Behavior depends on CloseMode: Destroy or Disable.
        /// </summary>
        public void Close() => Close(false);

        /// <inheritdoc cref="Show(bool)"/>
        internal void Close(bool silent)
        {
            if (_state == WindowState.Closed)
                return;

            _state = WindowState.Closing;

            if (_isShown)
            {
                OnHide();
                if (!silent) _events?.Ui.Raise(CloseSound);
                OnWindowHidden?.Invoke(this);
                _isShown = false;
                _keys.PopContext(Controls.InputContext.WindowModal);
            }

            OnClose();
            OnWindowClosed?.Invoke(this);

            if (_closeMode == WindowCloseMode.Disable)
            {
                // Disable the window for reuse
                gameObject.SetActive(false);
            }
            else
            {
                // Destroy the window
                Destroy(gameObject);
            }

            _state = WindowState.Closed;
        }

        /// <summary>
        /// Sets the close mode for this window.
        /// </summary>
        public void SetCloseMode(WindowCloseMode mode)
        {
            _closeMode = mode;
        }

        /// <summary>
        /// Toggles window visibility.
        /// </summary>
        public void Toggle()
        {
            if (_isShown)
                Hide();
            else
                Show();
        }

        protected void Update()
        {
            if (_isShown)
            {
                OnUpdate();

                // Cancel is polled in the WindowModal layer — with a dialog/cutscene on top of this
                // window, ESC goes to that layer instead (documentation_unity/controls.md).
                if (!HasMenuNavigation && _closeOnEscapeKey && _keys.Down(Controls.GameAction.Cancel, Controls.InputContext.WindowModal))
                {
                    OnEscapePressed();
                }
            }
        }

        // A shown window destroyed without Hide/Close (world teardown on a map change or load) must
        // still release its input layer, or gameplay hotkeys stay muted forever.
        protected void OnDestroy()
        {
            if (_isShown) _keys.PopContext(Controls.InputContext.WindowModal);
            OnDestroyed();
        }

        /// <summary>Called when the window object is destroyed. Override to release what it created.</summary>
        protected virtual void OnDestroyed()
        {
        }

        #region Lifecycle Methods

        /// <summary>
        /// Called during Unity's Awake. Override for early setup.
        /// </summary>
        protected virtual void OnAwake()
        {
        }

        /// <summary>
        /// Called once during initialization. Use for setup that should happen before first show.
        /// </summary>
        protected virtual void OnInit()
        {
        }

        /// <summary>
        /// Called when the window is shown. Use for opening animations, resetting state, etc.
        /// </summary>
        [ApanasikDI.Inject] private GameEvents _events;
        [ApanasikDI.Inject] private Controls.InputMap _keys;

        /// <summary>The UI sound this window opens/closes with — the logbook overrides with the book pair.</summary>
        protected virtual UiSound OpenSound => UiSound.WindowOpen;

        protected virtual UiSound CloseSound => UiSound.WindowClose;

        protected virtual void OnShow()
        {
        }

        /// <summary>
        /// Called every frame while window is visible.
        /// </summary>
        protected virtual void OnUpdate()
        {
        }

        /// <summary>
        /// Called when the window is hidden. Use for cleanup that should happen on hide.
        /// </summary>
        protected virtual void OnHide()
        {
        }

        /// <summary>
        /// Called when the window is permanently closed. Use for final cleanup.
        /// </summary>
        protected virtual void OnClose()
        {
        }

        /// <summary>
        /// Called when Escape key is pressed while window is open (if closeOnEscapeKey is true).
        /// Default behavior is to hide the window.
        /// </summary>
        protected virtual void OnEscapePressed()
        {
            Close();
        }

        #endregion
    }

    public enum WindowState
    {
        Closed,
        Initialized,
        Showing,
        Shown,
        Hiding,
        Hidden,
        Closing
    }
}
