using System.Collections.Generic;
using System.Text;
using Arcanum.Runtime.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The Controls page of the Options (documentation_unity/controls.md, not in the original game): one row per action
    /// of <see cref="ControlNames.Listed"/> with the key it is bound to. A click on the key waits for the
    /// next key press and gives it to the action; Esc backs out, a key another action holds is refused
    /// with a line saying whose it is. "Defaults" restores every key. The bindings are the
    /// <see cref="InputMap"/>'s, kept in PlayerPrefs. The rows are made from a template the first time
    /// the page shows (see <c>MainMenuBuilder</c>). Over the list, a drop-down chooses what stands in
    /// for the secondary button on a touch screen (<see cref="TouchSettings"/>).
    /// </summary>
    public sealed class ControlsPage : MonoBehaviour
    {
        private const string Waiting = "press a key";

        // The rows of the touch drop-down, in the order shown.
        private static readonly TouchSecondary[] TouchChoices =
        {
            TouchSecondary.LongPress, TouchSecondary.CombatMode, TouchSecondary.ActionMenu, TouchSecondary.TwoFingerTap,
        };

        [Tooltip("The scrolled list the rows are put into.")]
        [SerializeField] private RectTransform Content;
        [Tooltip("An inactive row: a 'Name' text and a 'Key' button whose graphic is its text.")]
        [SerializeField] private GameObject RowTemplate;
        [SerializeField] private Button DefaultsButton;
        [Tooltip("The line under the list: what the page is waiting for, or why a key was refused.")]
        [SerializeField] private TMP_Text Status;
        [SerializeField] private float RowHeight = 22f;
        [Tooltip("What stands in for the secondary button on a touch screen (TouchSettings).")]
        [SerializeField] private TMP_Dropdown TouchSecondaryChoice;

        private readonly List<GameAction> _actions = new List<GameAction>();
        private readonly List<TMP_Text> _keyLabels = new List<TMP_Text>();
        private InputMap _map;
        private int _capturing = -1;    // the row waiting for a key
        private int _releaseFrame = -1; // the frame the capture ended in; polls stay muted through it
        private bool _built;

        /// <summary>The action waiting for a key, if any.</summary>
        public bool TryGetCapturing(out GameAction action)
        {
            action = _capturing >= 0 ? _actions[_capturing] : default;
            return _capturing >= 0;
        }

        public string StatusText => Status ? Status.text : "";

        /// <summary>How far the list is scrolled down, in pixels.</summary>
        public float ScrollOffset => Content ? Content.anchoredPosition.y : 0f;

        /// <summary>The touch screen's stand-in for the secondary button as the drop-down shows it.</summary>
        public string TouchSecondaryShown
            => TouchSecondaryChoice && TouchSecondaryChoice.options.Count > 0 ? TouchSecondaryChoice.options[TouchSecondaryChoice.value].text : "";

        /// <summary>Chooses the touch screen's stand-in for the secondary button — what picking a row
        /// of the drop-down does.</summary>
        public void ChooseTouchSecondary(TouchSecondary secondary)
        {
            TouchSettings.Secondary = secondary;
            Refresh();
        }

        private void OnEnable()
        {
            _map = InputMap.Instance;
            Build();
            Refresh();
            SetStatus("");
        }

        private void OnDisable()
        {
            _capturing = -1;
            _releaseFrame = -1;
            if (_map != null) _map.IsCapturing = false;
        }

        private void Update()
        {
            if (_releaseFrame >= 0 && Time.frameCount > _releaseFrame)
            {
                _releaseFrame = -1;
                if (_capturing < 0) _map.IsCapturing = false;
            }
            if (_capturing < 0 || !GameInput.Instance.TryGetKeyDown(out KeyCode key)) return;
            if (key == KeyCode.Escape)
            {
                EndCapture();
                SetStatus("");
                return;
            }
            if (ControlNames.IsBindable(key)) Assign(_actions[_capturing], key);
        }

        /// <summary>Starts waiting for the key of an action (a click on its row).</summary>
        public void BeginCapture(GameAction action)
        {
            int row = _actions.IndexOf(action);
            if (row < 0) return;
            _capturing = row;
            _releaseFrame = -1;
            _map.IsCapturing = true;
            Refresh();
            SetStatus($"Press a key for {ControlNames.ActionName(action)}. Esc cancels.");
        }

        /// <summary>Gives a key to an action — what a captured key press does. False when the key is
        /// refused; the status line then says why.</summary>
        public bool Assign(GameAction action, KeyCode key)
        {
            EndCapture();
            if (!ControlNames.IsBindable(key))
            {
                SetStatus($"{ControlNames.KeyName(key)} cannot be used.");
                return false;
            }
            if (!_map.Rebind(action, key))
            {
                string owner = _map.TryFindAction(key, out GameAction other) ? ControlNames.ActionName(other) : "another action";
                SetStatus($"{ControlNames.KeyName(key)} is already used for {owner}.");
                return false;
            }
            PlayerPrefs.Save();
            Refresh();
            SetStatus("");
            return true;
        }

        /// <summary>Restores every key to its default.</summary>
        public void RestoreDefaults()
        {
            EndCapture();
            _map.ResetBindings();
            TouchSettings.Secondary = TouchSecondary.LongPress; // saves the preferences
            Refresh();
            SetStatus("Default controls restored.");
        }

        /// <summary>The rows as shown, one "Action=Key" per line (probes).</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < _actions.Count; i++)
            {
                string shown = _keyLabels[i] ? _keyLabels[i].text : "";
                sb.Append(_actions[i]).Append('=').Append(_map.BindingOf(_actions[i])).Append(" [").Append(shown).Append("]\n");
            }
            return sb.ToString();
        }

        // The polls stay muted until the frame after, so the key just pressed (or the Esc that backed
        // out) is not also taken as a hotkey by something that updates later in this frame.
        private void EndCapture()
        {
            if (_capturing < 0) return;
            _capturing = -1;
            _releaseFrame = Time.frameCount;
            Refresh();
        }

        private void Build()
        {
            if (_built || !Content || !RowTemplate) return;
            _built = true;
            foreach (GameAction action in ControlNames.Listed)
            {
                GameObject row = Instantiate(RowTemplate, Content);
                row.name = action.ToString();
                var rt = (RectTransform)row.transform;
                rt.anchoredPosition = new Vector2(0f, -_actions.Count * RowHeight);
                Transform name = row.transform.Find("Name"), key = row.transform.Find("Key");
                if (name && name.TryGetComponent(out TMP_Text nameLabel)) nameLabel.text = ControlNames.ActionName(action);
                TMP_Text keyLabel = key ? key.GetComponent<TMP_Text>() : null;
                if (key && key.TryGetComponent(out Button button))
                {
                    GameAction captured = action;
                    button.onClick.AddListener(() => BeginCapture(captured));
                }
                _actions.Add(action);
                _keyLabels.Add(keyLabel);
                row.SetActive(true);
            }
            Content.sizeDelta = new Vector2(Content.sizeDelta.x, _actions.Count * RowHeight);
            if (DefaultsButton) DefaultsButton.onClick.AddListener(RestoreDefaults);
            if (!TouchSecondaryChoice) return;
            var names = new List<string>();
            foreach (TouchSecondary secondary in TouchChoices) names.Add(TouchSettings.Name(secondary));
            TouchSecondaryChoice.ClearOptions();
            TouchSecondaryChoice.AddOptions(names);
            TouchSecondaryChoice.onValueChanged.AddListener(row => ChooseTouchSecondary(TouchChoices[row]));
        }

        private void Refresh()
        {
            if (TouchSecondaryChoice)
                TouchSecondaryChoice.SetValueWithoutNotify(System.Array.IndexOf(TouchChoices, TouchSettings.Secondary));
            for (int i = 0; i < _actions.Count; i++)
                if (_keyLabels[i])
                    _keyLabels[i].text = i == _capturing ? Waiting : ControlNames.BindingName(_map, _actions[i]);
        }

        private void SetStatus(string text)
        {
            if (Status) Status.text = text;
        }
    }
}
