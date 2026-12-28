using System.Collections.Generic;
using System.Text;
using ApanasikDI;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.UI;
using Arcanum.World;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Arcanum.Runtime.Boot
{
    /// <summary>
    /// The data-boot scene driver: before any game scene runs, the player supplies their own legitimate
    /// Arcanum archives. Shows the manifest checklist (required + optional .dat files), drives the
    /// platform's <see cref="IGameDataProvider"/> (desktop: install auto-locate + folder path; Android:
    /// a folder the player chooses, read in place; WebGL: browser upload), and loads <see cref="GameSceneName"/> once every
    /// required archive resolves. Builds its own UGUI screen in code (<see cref="PlainUi"/> — none of the
    /// game's art can be read yet) on an otherwise empty scene (put a Camera in it); created by the
    /// <c>Arcanum/Scenes/Create Data Boot Scene</c> editor menu. Where the platform has folders, the
    /// screen offers a folder browser (<see cref="FolderBrowser"/>); where reading them takes a
    /// permission (Android), a button asks for it and the screen notices when it is given.
    /// </summary>
    public sealed class DataGateController : MonoBehaviour
    {
        [Inject] private GameInput _input;

        private const float PanelWidth = 760f, Margin = 20f;
        private const float AutoEnterDelay = 1.5f, RescanInterval = 1f;

        private const string LockedNoAccessText =
            "<color=#FF7C6C>The files are there, but the game may not open them yet. Press \"Allow file access\" and switch the permission on.</color>";
        private const string LockedText =
            "<color=#FF7C6C>The files are there, but they cannot be opened. They may still be being copied, or another program holds them.</color>";

        // A hand-held screen is a fraction of a monitor's size: the same screen is drawn in fewer, larger
        // units there, and its rows are taller still — they are pressed with a finger.
        private const float DesktopHeight = 720f, HandheldHeight = 420f;
        private const float DesktopRow = 30f, HandheldRow = 40f;

        [Tooltip("Scene loaded once all required archives are available.")]
        public string GameSceneName = "ArcanumSector";

        [Tooltip("Enter the game automatically when everything is already found at startup (desktop installs).")]
        public bool AutoContinue = true;

        [Tooltip("Lay the screen out as on a phone or a tablet (fewer, larger units; rows a finger can press) — to try it in the editor.")]
        public bool HandheldLayout;

        private readonly StringBuilder _text = new StringBuilder();
        private IGameDataProvider _provider;
        private string _pathInput = "";
        private string _status = "";
        private bool _busy;      // a pick is in flight (WebGL upload)
        private bool _loading;   // scene load started
        private float _autoAt = -1f;
        private float _rescanAt;
        private bool _hadAccess = true;
        private float _rowHeight;
        private GameObject _main, _accessRow;
        private TMP_Text _checklist, _statusLabel, _autoLabel, _enterCaption;
        private TMP_InputField _pathField;
        private Button _pickButton, _enterButton;
        private FolderBrowser _browser;
        private ScrollRect _view;

        /// <summary>The screen as shown, for probes: the checklist, the status line, and whether the game
        /// can be entered or is about to be.</summary>
        public string Describe() =>
            $"enter={_enterButton && _enterButton.interactable} auto={_autoAt > 0f} busy={_busy} access={_provider.HasAccess}"
            + $" status='{_status}' browser[{(_browser != null ? _browser.Describe() : "none")}]\n{_checklist.text}";

        private void Start()
        {
            GameDataProviders.ApplySavedRoot();
            _provider = GameDataProviders.ForCurrentPlatform(this);
            _pathInput = PlayerPrefs.GetString(GameDataProviders.ChosenRootPref, "");
            // Everything already present (configured install / saved folder) → enter after a beat, leaving
            // a moment to read the checklist or click to stay instead.
            if (AutoContinue && GameDataManifest.AllRequiredReadable) _autoAt = Time.time + AutoEnterDelay;
            Build();
            Refresh();
        }

        private void Update()
        {
            // Any click or key keeps the player on this screen.
            if (_autoAt > 0f && (_input.AnyDown || _input.Down(PointerButton.Primary))) CancelAutoEnter();
            if (_autoAt > 0f && Time.time >= _autoAt && !_loading) EnterGame();

            // The files can arrive behind the game's back (copied into the folder on Android).
            if (Time.unscaledTime < _rescanAt) return;
            _rescanAt = Time.unscaledTime + RescanInterval;
            Refresh();
        }

        private void EnterGame()
        {
            if (_loading || !GameDataManifest.AllRequiredReadable) return;
            _loading = true;
            Refresh();
            SceneManager.LoadScene(GameSceneName);
        }

        private void CancelAutoEnter()
        {
            _autoAt = -1f;
            Refresh();
        }

        private void Pick()
        {
            if (_busy) return;
            _busy = true;
            _status = "";
            _autoAt = -1f; // the player is interacting — don't auto-enter under them
            Refresh();
            _provider.Pick(_pathInput,
                changed: () =>
                {
                    _busy = false;
                    _status = "Data updated.";
                    Refresh();
                    ShowEnd();
                },
                error: reason =>
                {
                    _busy = false;
                    _status = reason;
                    Refresh();
                });
        }

        // ── the screen ─────────────────────────────────────────────────────────────────────────────────

        private void Build()
        {
            bool handheld = HandheldLayout || Application.isMobilePlatform;
            float height = handheld ? HandheldHeight : DesktopHeight;
            _rowHeight = handheld ? HandheldRow : DesktopRow;
            float width = Mathf.Min(PanelWidth, height * Screen.width / Mathf.Max(Screen.height, 1) - 2f * Margin);
            Canvas canvas = PlainUi.Canvas("DataGateScreen", transform, height: height);

            // The screen scrolls if it is taller than the display (a phone held sideways).
            ScrollRect view = PlainUi.Scroll("Panel", canvas.transform, out RectTransform panel);
            Place((RectTransform)view.transform, width);
            view.GetComponent<Image>().color = PlainUi.PanelColor;
            _view = view;
            var layout = panel.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 8f;
            layout.padding = new RectOffset(16, 16, 16, 16);
            _main = view.gameObject;

            PlainUi.Label(panel, "<b>ARCANUM - game data</b>", 22f);
            PlainUi.Label(panel, "This project reads the original game's data files from your own copy of "
                + "Arcanum: Of Steamworks and Magick Obscura. Nothing is bundled.");
            PlainUi.Label(panel, _provider.Instructions);

            if (_provider.AccessLabel != null)
            {
                RectTransform access = PlainUi.Row("Access", panel, 8f);
                PlainUi.Size(PlainUi.Label(access, "<color=#FF7C6C>The game cannot read your folders yet.</color>"), flexibleWidth: 1f);
                PlainUi.Button(access, _provider.AccessLabel, RequestAccess, 180f, _rowHeight).name = "Allow";
                _accessRow = access.gameObject;
            }

            _checklist = PlainUi.Label(panel, "");

            IReadOnlyList<string> roots = _provider.BrowseRoots;
            if (_provider.UsesPathInput)
            {
                RectTransform row = PlainUi.Row("Folder", panel, 6f);
                PlainUi.Size(PlainUi.Label(row, "Folder:", wrap: false), width: 52f);
                _pathField = PlainUi.Field(row, _pathInput, OnPathEdited);
                PlainUi.Size(_pathField, height: _rowHeight, flexibleWidth: 1f);
                if (roots.Count > 0) PlainUi.Button(row, "Browse...", Browse, 100f, _rowHeight).name = "Browse";
            }

            RectTransform buttons = PlainUi.Row("Buttons", panel, 8f);
            if (_provider.PickLabel != null)
            {
                _pickButton = PlainUi.Button(buttons, _provider.PickLabel, Pick, height: _rowHeight);
                PlainUi.Size(_pickButton, flexibleWidth: 1f);
            }
            _enterButton = PlainUi.Button(buttons, "Enter the game", EnterGame, height: _rowHeight);
            _enterButton.name = "Enter";
            PlainUi.Size(_enterButton, flexibleWidth: 1f);
            _enterCaption = PlainUi.Caption(_enterButton);

            _statusLabel = PlainUi.Label(panel, "");
            _autoLabel = PlainUi.Label(panel, "All data found - entering the game... (click anywhere to stay)");

            if (roots.Count == 0 || !_provider.UsesPathInput) return;
            RectTransform browser = PlainUi.Column("Browser", canvas.transform, spacing: 8f, padding: 16);
            Place(browser, width);
            _browser = new FolderBrowser(browser, roots, _rowHeight, OnFolderChosen, () => _main.SetActive(true));
        }

        // Both panels: centred, as wide as asked, from the top margin to the bottom one.
        private static void Place(RectTransform panel, float width)
        {
            panel.anchorMin = new Vector2(0.5f, 0f);
            panel.anchorMax = new Vector2(0.5f, 1f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(width, -2f * Margin);
            panel.anchoredPosition = Vector2.zero;
        }

        // The list of files grows by a line per file found, which on a small screen pushes the buttons
        // and the outcome under the edge: bring them back into view.
        private void ShowEnd()
        {
            Canvas.ForceUpdateCanvases();
            _view.verticalNormalizedPosition = 0f;
        }

        private void Browse()
        {
            CancelAutoEnter();
            _main.SetActive(false);
            _browser.Open(_pathInput);
        }

        private void OnFolderChosen(string folder)
        {
            _main.SetActive(true);
            _pathInput = folder;
            _pathField.SetTextWithoutNotify(folder);
            Pick();
        }

        private void RequestAccess()
        {
            _autoAt = -1f;
            _status = "";
            _provider.RequestAccess();
            Refresh();
        }

        private void OnPathEdited(string path)
        {
            _pathInput = path;
            if (_autoAt > 0f) CancelAutoEnter();
        }

        // Brings the screen in line with the files and the state; text is only set when it changed.
        private void Refresh()
        {
            if (!_checklist) return;

            // The answer to "may the game read your folders" is given on another screen: when it turns
            // to yes, the folder chosen before becomes readable.
            bool access = _provider.HasAccess;
            if (access && !_hadAccess)
            {
                GameDataProviders.ApplySavedRoot();
                _status = "File access granted.";
            }
            _hadAccess = access;
            if (_accessRow && _accessRow.activeSelf == access) _accessRow.SetActive(!access);

            // A file can be there and still not open: without the permission Android shows the game
            // that the file exists and refuses to hand it over.
            _text.Clear();
            bool allReadable = true, anyLocked = false;
            foreach ((string name, bool required, string path, bool readable) in GameDataManifest.Status())
            {
                string mark = path == null ? (required ? "<color=#FF7C6C>MISSING</color>" : "<color=#AAAA66>not found</color>")
                    : readable ? "<color=#7CFC7C>found</color>"
                    : "<color=#FF7C6C>found, but the game is not allowed to open it</color>";
                if (_text.Length > 0) _text.Append('\n');
                _text.Append(name).Append(required ? "" : "  <color=#888888>(optional)</color>").Append("  ").Append(mark);
                if (path != null) _text.Append("\n<size=11><color=#777777>    ").Append(path).Append("</color></size>");
                allReadable &= readable || !required;
                anyLocked |= path != null && !readable;
            }
            SetText(_checklist, _text.ToString());
            if (!allReadable && _autoAt > 0f) _autoAt = -1f;

            if (_pickButton) _pickButton.interactable = !_busy;
            _enterButton.interactable = allReadable && !_loading;
            SetText(_enterCaption, _loading ? "Loading..." : "Enter the game");
            string status = _busy ? "Working..."
                : anyLocked ? (access ? LockedText : LockedNoAccessText)
                : _status ?? "";
            SetText(_statusLabel, status);
            Show(_statusLabel, status.Length > 0);
            Show(_autoLabel, _autoAt > 0f && !_loading);
        }

        private static void SetText(TMP_Text label, string text)
        {
            if (label.text != text) label.text = text;
        }

        private static void Show(TMP_Text label, bool shown)
        {
            if (label.gameObject.activeSelf != shown) label.gameObject.SetActive(shown);
        }
    }
}
