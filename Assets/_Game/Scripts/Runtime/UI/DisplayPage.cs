using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The Display page of the Options (not in the original game): a drop-down of the window sizes the
    /// screen offers and a fullscreen box, both kept by <see cref="DisplaySettings"/>. See <c>MainMenuBuilder</c>.
    /// </summary>
    public sealed class DisplayPage : MonoBehaviour
    {
        [SerializeField] private TMP_Dropdown ResolutionChoice;
        [SerializeField] private Toggle FullscreenToggle;

        private List<Vector2Int> _sizes = new List<Vector2Int>();

        private void Awake()
        {
            if (ResolutionChoice) ResolutionChoice.onValueChanged.AddListener(_ => Apply());
            if (FullscreenToggle) FullscreenToggle.onValueChanged.AddListener(_ => Apply());
        }

        private void OnEnable()
        {
            if (!ResolutionChoice) return;
            var current = new Vector2Int(Screen.width, Screen.height);
            _sizes = DisplaySettings.Choices(Screen.resolutions, current);
            var names = new List<string>();
            foreach (Vector2Int size in _sizes) names.Add(DisplaySettings.Label(size));
            ResolutionChoice.ClearOptions();
            ResolutionChoice.AddOptions(names);
            ResolutionChoice.SetValueWithoutNotify(_sizes.IndexOf(current));
            if (FullscreenToggle) FullscreenToggle.SetIsOnWithoutNotify(Screen.fullScreen);
        }

        private void Apply()
        {
            if (!ResolutionChoice || ResolutionChoice.value < 0 || ResolutionChoice.value >= _sizes.Count) return;
            Vector2Int size = _sizes[ResolutionChoice.value];
            DisplaySettings.Apply(size.x, size.y, FullscreenToggle && FullscreenToggle.isOn);
        }
    }
}
