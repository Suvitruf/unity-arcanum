using System;
using System.Collections.Generic;
using ApanasikDI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>One thing a tap on a world object can do, by the name the menu shows.</summary>
    public readonly struct TouchAction
    {
        public readonly string Name;
        public readonly Action Run;

        public TouchAction(string name, Action run)
        {
            Name = name;
            Run = run;
        }
    }

    /// <summary>
    /// The buttons a tap brings up over a creature when the player chose a menu as the touch screen's
    /// way to attack (<c>Controls.TouchSecondary.ActionMenu</c>, documentation_unity/controls.md; not in the original
    /// game): the creature's name and one button per action — talk and attack. The game stands still
    /// while they are up; a button does its action, a tap anywhere else puts them away. Built by
    /// <c>InterfaceHudBuilder</c>.
    /// </summary>
    public sealed class TouchActionMenu : MonoBehaviour
    {
        // How far the panel keeps from the edges of the screen, in the interface's units.
        private const float Margin = 4f;

        [Tooltip("Covers the screen under the buttons while they are up: a tap on it puts them away.")]
        [SerializeField] private Button Blocker;
        [Tooltip("The name and the row of buttons, moved over the thing that was tapped.")]
        [SerializeField] private RectTransform Panel;
        [SerializeField] private TMP_Text Title;
        [SerializeField] private Button[] Items;
        [SerializeField] private TMP_Text[] Labels;

        [Inject(true)] private WindowsManager _windows;

        private readonly List<TouchAction> _actions = new List<TouchAction>();
        private readonly Vector3[] _corners = new Vector3[4];
        private Canvas _canvas;
        private float _timeScale = 1f;

        public bool IsOpen { get; private set; }

        /// <summary>The menu as shown, for probes.</summary>
        public string Describe()
        {
            if (!IsOpen) return "closed";
            var text = new System.Text.StringBuilder($"'{Title.text}'");
            foreach (TouchAction action in _actions) text.Append(" [").Append(action.Name).Append(']');
            Panel.GetWorldCorners(_corners);
            return text.Append($" at {Mathf.RoundToInt(_corners[0].x)},{Mathf.RoundToInt(_corners[0].y)}"
                + $" {Mathf.RoundToInt(_corners[2].x - _corners[0].x)}x{Mathf.RoundToInt(_corners[2].y - _corners[0].y)}"
                + $" timescale={Time.timeScale}").ToString();
        }

        private void Awake()
        {
            _canvas = GetComponentInParent<Canvas>();
            for (int i = 0; i < Items.Length; i++)
            {
                int index = i;
                Items[i].onClick.AddListener(() => Choose(index));
            }
            Blocker.onClick.AddListener(Close);
            Blocker.gameObject.SetActive(false);
            Panel.gameObject.SetActive(false);
        }

        private void Update()
        {
            // A window that opens over the menu (the main menu on the back key) takes its place.
            if (IsOpen && _windows != null && _windows.HasOpenWindows()) Close();
        }

        private void OnDisable() => Close();

        /// <summary>Shows the actions over a point of the screen and stops the game. False when there
        /// is nothing to show.</summary>
        public bool Open(Vector2 screenPoint, string title, IReadOnlyList<TouchAction> actions)
        {
            if (actions == null || actions.Count == 0 || !isActiveAndEnabled) return false;
            _actions.Clear();
            for (int i = 0; i < actions.Count && i < Items.Length; i++) _actions.Add(actions[i]);
            for (int i = 0; i < Items.Length; i++)
            {
                bool used = i < _actions.Count;
                Items[i].gameObject.SetActive(used);
                if (used) Labels[i].text = _actions[i].Name;
            }
            Title.text = title ?? "";
            Title.gameObject.SetActive(!string.IsNullOrEmpty(title));
            Blocker.gameObject.SetActive(true);
            Panel.gameObject.SetActive(true);
            Place(screenPoint);
            if (!IsOpen) _timeScale = Time.timeScale;
            Time.timeScale = 0f;
            IsOpen = true;
            return true;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            Time.timeScale = _timeScale;
            _actions.Clear();
            if (Blocker) Blocker.gameObject.SetActive(false);
            if (Panel) Panel.gameObject.SetActive(false);
        }

        /// <summary>Presses a button of the menu by its name (probes). False when it has none such.</summary>
        public bool Choose(string name)
        {
            for (int i = 0; i < _actions.Count; i++)
            {
                if (!string.Equals(_actions[i].Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                Choose(i);
                return true;
            }
            return false;
        }

        private void Choose(int index)
        {
            if (!IsOpen || index >= _actions.Count) return;
            Action run = _actions[index].Run;
            Close(); // the game runs again before the action starts
            run?.Invoke();
        }

        // The panel's bottom edge sits on the point, centred on it, and stays inside the screen.
        private void Place(Vector2 screenPoint)
        {
            var area = (RectTransform)transform;
            Camera camera = _canvas && _canvas.renderMode != RenderMode.ScreenSpaceOverlay ? _canvas.worldCamera : null;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screenPoint, camera, out Vector2 local)) return;
            LayoutRebuilder.ForceRebuildLayoutImmediate(Panel);
            Rect bounds = area.rect;
            Vector2 size = Panel.rect.size;
            float halfWidth = size.x * 0.5f;
            local.x = Mathf.Clamp(local.x, bounds.xMin + Margin + halfWidth, Mathf.Max(bounds.xMin + Margin + halfWidth, bounds.xMax - Margin - halfWidth));
            local.y = Mathf.Clamp(local.y, bounds.yMin + Margin, Mathf.Max(bounds.yMin + Margin, bounds.yMax - Margin - size.y));
            Panel.localPosition = new Vector3(local.x, local.y, 0f);
        }
    }
}
