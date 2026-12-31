using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Runtime.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>The Display page of the Options: the resolution and whether the game fills the screen
    /// (<see cref="ScreenModes"/>), below them the choices about the light, which are the window's, and the
    /// language and the font of the texts, which change with the next load. The others are applied at once. Where the screen
    /// has one mode only (a phone, a browser), the page has just the light and the texts. Built by <c>MainMenuBuilder</c>.</summary>
    public sealed class DisplayPage : MonoBehaviour
    {
        [SerializeField] private TMP_Dropdown ResolutionChoice;
        [SerializeField] private Toggle FullScreenToggle;
        [SerializeField] private TMP_Dropdown LanguageChoice;
        [SerializeField] private Toggle OriginalFontsToggle;
        [Tooltip("What is hidden where the screen has only one mode.")]
        [SerializeField] private GameObject[] ScreenModeParts;

        [Inject] private ScreenModes _modes;
        [Inject] private GameTexts _texts;
        [Inject] private ClientSettings _settings;

        private List<Vector2Int> _choices = new List<Vector2Int>();
        private Vector2Int _shown;
        private bool _isShownFull;

        /// <summary>The page as shown, for probes: the resolutions, the chosen one in brackets, and the switch.</summary>
        public string Describe()
        {
            var names = new List<string>();
            for (int i = 0; i < ResolutionChoice.options.Count; i++)
                names.Add(i == ResolutionChoice.value ? $"[{ResolutionChoice.options[i].text}]" : ResolutionChoice.options[i].text);
            return $"full={FullScreenToggle.isOn} switching={_modes.IsSwitching} {string.Join(", ", names)}";
        }

        private void Awake()
        {
            foreach (GameObject part in ScreenModeParts) part.SetActive(ScreenModes.IsSupported);
            ResolutionChoice.onValueChanged.AddListener(row => _modes.Apply(_choices[row], FullScreenToggle.isOn));
            FullScreenToggle.onValueChanged.AddListener(isOn => _modes.Apply(_choices[ResolutionChoice.value], isOn));

            string[] languages = System.Array.FindAll(LanguageSettings.Known, LanguageSettings.IsAvailable);
            LanguageChoice.ClearOptions();
            LanguageChoice.AddOptions(new List<string>(System.Array.ConvertAll(languages, code => _texts.Own(LanguageSettings.NameOf(code)))));
            LanguageChoice.SetValueWithoutNotify(System.Array.IndexOf(languages, LanguageSettings.Current));
            LanguageChoice.onValueChanged.AddListener(row => LanguageSettings.Current = languages[row]);
            OriginalFontsToggle.SetIsOnWithoutNotify(_settings.OriginalFonts);
            OriginalFontsToggle.onValueChanged.AddListener(isOn => _settings.OriginalFonts = isOn);
        }

        private void OnEnable()
        {
            if (ScreenModes.IsSupported) Refresh();
        }

        // The screen can change from outside as well: the green button of a Mac's window, Alt+Enter on Windows.
        private void Update()
        {
            if (!ScreenModes.IsSupported || _modes.IsSwitching) return;
            if (Screen.width != _shown.x || Screen.height != _shown.y || Screen.fullScreen != _isShownFull) Refresh();
        }

        private void Refresh()
        {
            _shown = new Vector2Int(Screen.width, Screen.height);
            _isShownFull = Screen.fullScreen;
            _choices = ScreenModes.Available();
            Vector2Int native = ScreenModes.Native(_choices);
            ResolutionChoice.ClearOptions();
            ResolutionChoice.AddOptions(_choices.ConvertAll(size => $"{size.x} x {size.y}{(size == native ? " (full)" : "")}"));
            ResolutionChoice.SetValueWithoutNotify(_choices.IndexOf(_shown));
            ResolutionChoice.RefreshShownValue();
            FullScreenToggle.SetIsOnWithoutNotify(_isShownFull);
        }
    }
}
