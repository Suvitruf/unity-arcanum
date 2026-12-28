using System;
using System.Collections.Generic;
using System.Linq;
using ApanasikDI;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Manages all UI windows and popups in the game.
    /// Handles z-ordering, always-on-top windows, and window lifecycle.
    /// </summary>
    public class WindowsManager : MonoBehaviour
    {
        [Inject] private Controls.InputMap _keys;

        [Header("Settings")]
        [SerializeField]
        private int _baseWindowSortOrder = 100;

        [SerializeField]
        private int _alwaysOnTopSortOrder = 1000;

        [SerializeField]
        private int _sortOrderIncrement = 10;

        [Header("Runtime Info")]
        [SerializeField]
        private List<BaseWindow> _activeWindows = new List<BaseWindow>();

        private int _currentSortOrder;
        private Dictionary<Type, BaseWindow> _windowRegistry = new Dictionary<Type, BaseWindow>();
        private int _blockingWindowsCount = 0;

        public event Action<BaseWindow> OnWindowOpened;
        public event Action<BaseWindow> OnWindowClosed;

        public IReadOnlyList<BaseWindow> ActiveWindows => _activeWindows;

        private void Awake()
        {
            _currentSortOrder = _baseWindowSortOrder;
        }

        internal bool InCharacterCreation { get; set; }

        protected void Update()
        {
            if (InCharacterCreation) return;
            // Cancel in the Gameplay layer: open windows own their layer's ESC (BaseWindow polls
            // WindowModal), so this only fires with nothing modal up — ESC is the main menu
            // (engine MM_TYPE_IN_PLAY). In a conversation Esc is one of the two keys that get past the
            // dialog (retail 0x54B61D) and it opens the same menu, locked: no saving, no loading.
            if (_keys.Down(Controls.GameAction.Cancel)
                || _keys.Down(Controls.GameAction.Cancel, Controls.InputContext.Dialog))
            {
                OnEscapePressed();
            }
        }

        private void OnEscapePressed()
        {
            if (!IsAnyWindowOpen() && _windowRegistry.ContainsKey(typeof(MainMenuWindow)))
                OpenWindow<MainMenuWindow>();
        }

        private bool IsAnyWindowOpen()
        {
            return _activeWindows.Count > 0;
        }

        private void Start()
        {
            InitializeSceneWindows();
        }

        /// <summary>
        /// Initializes all scene windows.
        /// Automatically discovers all BaseWindow components in children.
        /// </summary>
        private void InitializeSceneWindows()
        {
            Debug.Log("Discovering and initializing scene windows...");

            // Automatically find all windows in children (including inactive ones)
            var windows = GetComponentsInChildren<BaseWindow>(true);

            foreach (var window in windows)
            {
                // Ensure window starts disabled
                window.gameObject.SetActive(false);
                window.Initialize();

                // Register in the dictionary
                var windowType = window.GetType();
                if (_windowRegistry.ContainsKey(windowType))
                {
                    Debug.LogWarning($"Multiple windows of type {windowType.Name} found! Using the first one. " +
                                     $"Consider having only one window of each type.");
                }
                else
                {
                    _windowRegistry[windowType] = window;
                    Debug.Log($"Registered window: {windowType.Name}");
                }
            }

            Debug.Log($"Initialized {_windowRegistry.Count} window(s).");
        }

        #region Window Opening

        /// <summary>Whether a window of this type is registered in the scene (placed under the manager).</summary>
        public bool HasWindow<T>() where T : BaseWindow => _windowRegistry.ContainsKey(typeof(T));

        /// <summary>
        /// Opens a window of the specified type.
        /// Returns the window instance, or null if not found.
        /// </summary>
        public T OpenWindow<T>() where T : BaseWindow => OpenWindow<T>(null);

        internal T OpenWindow<T>(Action<T> prepare) where T : BaseWindow => OpenWindow(prepare, false);

        /// <summary>One window gives way to another that is, to the player, the same window in another mode: the engine
        /// only changes the view, so neither plays its sound.</summary>
        internal T SwitchWindow<T>(BaseWindow from) where T : BaseWindow
        {
            from.Close(silent: true);
            return OpenWindow<T>(null, silent: true);
        }

        private T OpenWindow<T>(Action<T> prepare, bool silent) where T : BaseWindow
        {
            if (_windowRegistry.TryGetValue(typeof(T), out var window))
            {
                prepare?.Invoke((T)window);
                ShowSceneWindow(window, silent);
                return window as T;
            }

            Debug.LogError($"Window of type {typeof(T).Name} not found in registry! Make sure it's assigned in the Inspector and registered in InitializeSceneWindows().");
            return null;
        }

        // Example: Confirmation dialog with callback
        // public ConfirmDialog OpenConfirmDialog(string message, System.Action onConfirm, System.Action onCancel = null)
        // {
        //     var window = OpenWindow<ConfirmDialog>();
        //     if (window != null)
        //         window.Setup(message, onConfirm, onCancel);
        //     return window;
        // }

        /// <summary>
        /// Shows a window that exists in the scene.
        /// </summary>
        private void ShowSceneWindow(BaseWindow window, bool silent)
        {
            if (window == null)
            {
                Debug.LogError("Cannot show window: window reference is null. Did you assign it in the Inspector?");
                return;
            }

            if (!window.gameObject.activeSelf)
            {
                window.gameObject.SetActive(true);
            }

            RegisterWindow(window, silent);
        }

        #endregion

        #region Window Management

        /// <summary>
        /// Registers a scene window with the manager.
        /// Called internally when showing a window.
        /// </summary>
        private void RegisterWindow(BaseWindow window, bool silent)
        {
            if (window == null)
                return;

            if (_activeWindows.Contains(window))
                return;

            window.Initialize();
            _activeWindows.Add(window);

            // Subscribe to events
            window.OnWindowShown += OnWindowShownHandler;
            window.OnWindowHidden += OnWindowHiddenHandler;
            window.OnWindowClosed += OnWindowClosedHandler;

            // Set initial sort order
            UpdateWindowSortOrder(window);

            window.Show(silent);

            OnWindowOpened?.Invoke(window);
        }

        /// <summary>
        /// Unregisters a window from the manager.
        /// </summary>
        private void UnregisterWindow(BaseWindow window)
        {
            if (window == null)
                return;

            _activeWindows.Remove(window);

            // Unsubscribe from events
            window.OnWindowShown -= OnWindowShownHandler;
            window.OnWindowHidden -= OnWindowHiddenHandler;
            window.OnWindowClosed -= OnWindowClosedHandler;
        }

        /// <summary>
        /// Closes a specific window.
        /// </summary>
        public void CloseWindow(BaseWindow window)
        {
            if (window == null)
                return;

            window.Close();
        }

        /// <summary>
        /// Closes all windows of a specific type.
        /// </summary>
        public void CloseAllWindows<T>() where T : BaseWindow
        {
            var windows = _activeWindows.OfType<T>().ToList();
            foreach (var window in windows)
            {
                window.Close();
            }
        }

        /// <summary>
        /// Closes all open windows.
        /// </summary>
        public void CloseAllWindows()
        {
            var windows = _activeWindows.ToList(); // Copy to avoid modification during iteration
            foreach (var window in windows)
            {
                window.Close();
            }
        }

        /// <summary>
        /// Tries to get an open window of a specific type.
        /// </summary>
        public bool TryGetOpenWindow<T>(out T window) where T : BaseWindow
        {
            window = _activeWindows.OfType<T>().FirstOrDefault(w => w.IsShown);
            return window != null;
        }

        /// <summary>
        /// Gets all open windows of a specific type.
        /// </summary>
        public List<T> GetOpenWindows<T>() where T : BaseWindow
        {
            return _activeWindows.OfType<T>().Where(w => w.IsShown).ToList();
        }

        #endregion

        #region Z-Ordering

        /// <summary>
        /// Brings a window to the front.
        /// </summary>
        public void BringToFront(BaseWindow window)
        {
            if (window == null || !_activeWindows.Contains(window))
                return;

            // Move to end of list (topmost)
            _activeWindows.Remove(window);
            _activeWindows.Add(window);

            // Update all sort orders
            RefreshSortOrders();
        }

        /// <summary>
        /// Sends a window to the back.
        /// </summary>
        public void SendToBack(BaseWindow window)
        {
            if (window == null || !_activeWindows.Contains(window) || window.AlwaysOnTop)
                return;

            // Move to start of list (bottommost)
            _activeWindows.Remove(window);
            _activeWindows.Insert(0, window);

            // Update all sort orders
            RefreshSortOrders();
        }

        /// <summary>
        /// Updates sort order for a specific window.
        /// </summary>
        private void UpdateWindowSortOrder(BaseWindow window)
        {
            if (window.Canvas == null)
                return;

            int sortOrder;
            if (window.AlwaysOnTop)
            {
                sortOrder = _alwaysOnTopSortOrder + _activeWindows.IndexOf(window) * _sortOrderIncrement;
            }
            else
            {
                sortOrder = _baseWindowSortOrder + _activeWindows.IndexOf(window) * _sortOrderIncrement;
            }

            window.Canvas.sortingOrder = sortOrder;
        }

        /// <summary>
        /// Refreshes sort orders for all windows.
        /// </summary>
        private void RefreshSortOrders()
        {
            // Sort windows: regular windows first, then always-on-top windows
            var regularWindows = _activeWindows.Where(w => !w.AlwaysOnTop).ToList();
            var alwaysOnTopWindows = _activeWindows.Where(w => w.AlwaysOnTop).ToList();

            _activeWindows.Clear();
            _activeWindows.AddRange(regularWindows);
            _activeWindows.AddRange(alwaysOnTopWindows);

            // Update sort orders
            for (int i = 0; i < _activeWindows.Count; i++)
            {
                UpdateWindowSortOrder(_activeWindows[i]);
            }
        }

        #endregion

        #region Event Handlers

        private void OnWindowShownHandler(BaseWindow window)
        {
            BringToFront(window);

            // If this window blocks interaction, pause the game
            if (window.BlockInteractionBehind)
            {
                _blockingWindowsCount++;
            }
        }

        private void OnWindowHiddenHandler(BaseWindow window)
        {
            // If this window was blocking interaction, resume game if no more blocking windows
            if (window.BlockInteractionBehind)
            {
                _blockingWindowsCount--;
            }
        }

        private void OnWindowClosedHandler(BaseWindow window)
        {
            if (window.BlockInteractionBehind)
            {
                _blockingWindowsCount--;
            }

            UnregisterWindow(window);
            OnWindowClosed?.Invoke(window);
        }

        #endregion

        #region Utility

        /// <summary>
        /// Checks if any window is currently open.
        /// </summary>
        public bool HasOpenWindows()
        {
            // Asked every frame (the follower portraits, the world's "is the interface open"): no LINQ.
            for (int i = 0; i < _activeWindows.Count; i++)
                if (_activeWindows[i].IsShown) return true;
            return false;
        }


        /// <summary>
        /// Checks if a specific type of window is open.
        /// </summary>
        public bool IsWindowOpen<T>() where T : BaseWindow
        {
            for (int i = 0; i < _activeWindows.Count; i++)
                if (_activeWindows[i] is T window && window.IsShown) return true;
            return false;
        }

        /// <summary>
        /// Gets the topmost window.
        /// </summary>
        public BaseWindow GetTopmostWindow()
        {
            return _activeWindows.LastOrDefault(w => w.IsShown);
        }

        #endregion
    }
}
