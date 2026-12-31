using System;
using System.Collections.Generic;
using System.IO;
using Arcanum.Runtime.UI;
using Arcanum.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.Boot
{
    /// <summary>
    /// A folder chooser for the data gate, built in code (<see cref="PlainUi"/>): the folder being looked
    /// at, how many of the game's archives it holds, its sub-folders to step into, and "up", "choose"
    /// and "cancel". It starts from the platform's roots — the drives of a desktop, the shared storage
    /// and the cards of an Android device — and never goes above them. The system's own folder dialog
    /// is not used: on Android it hands out document links, not the file paths everything that reads
    /// the game's data works with.
    /// </summary>
    internal sealed class FolderBrowser
    {
        private const int MaxRows = 400; // a folder with more sub-folders than this is not where a game lies

        private readonly IReadOnlyList<string> _roots;
        private readonly Action<string> _chosen;
        private readonly Action _cancelled;
        private readonly Func<string, string> _tell;
        private readonly string _ending;
        private readonly World.GameTexts _texts;
        private readonly float _rowHeight;
        private readonly GameObject _panel;
        private readonly TMP_Text _path, _hint;
        private readonly RectTransform _list;
        private readonly Button _choose, _up;
        private string _current; // null: the list of roots
        private int _rows, _archives;

        /// <param name="panel">An empty column to fill; shown while the browser is open.</param>
        /// <param name="tell">What is said of a folder; without it, how many archives of the game it holds.</param>
        /// <param name="ending">The files that can be chosen as well, by the end of their names.</param>
        /// <param name="texts">The words of the game; the page that looks for its files has none yet and speaks English.</param>
        public FolderBrowser(RectTransform panel, IReadOnlyList<string> roots, float rowHeight, Action<string> chosen, Action cancelled,
            Func<string, string> tell = null, string ending = null, World.GameTexts texts = null)
        {
            _texts = texts;
            _tell = tell;
            _ending = ending;
            _roots = roots;
            _rowHeight = rowHeight;
            _chosen = chosen;
            _cancelled = cancelled;
            _panel = panel.gameObject;

            _path = PlainUi.Label(panel, "", 16f);
            _path.fontStyle = FontStyles.Bold;
            _hint = PlainUi.Label(panel, "");
            ScrollRect scroll = PlainUi.Scroll("Folders", panel, out _list);
            PlainUi.Size(scroll, flexibleHeight: 1f);
            RectTransform buttons = PlainUi.Row("Buttons", panel, 8f);
            _up = PlainUi.Button(buttons, Own("Up"), GoUp, height: rowHeight);
            _up.name = "Up";
            PlainUi.Size(_up, flexibleWidth: 1f);
            _choose = PlainUi.Button(buttons, Own("Choose this folder"), Choose, height: rowHeight);
            _choose.name = "Choose";
            PlainUi.Size(_choose, flexibleWidth: 2f);
            Button cancel = PlainUi.Button(buttons, Own("Cancel"), Cancel, height: rowHeight);
            cancel.name = "Cancel";
            PlainUi.Size(cancel, flexibleWidth: 1f);
            _panel.SetActive(false);
        }

        private string Own(string english) => _texts?.Own(english) ?? english;

        public bool IsOpen => _panel.activeSelf;

        /// <summary>The browser as shown, for probes.</summary>
        public string Describe() => $"open={IsOpen} folder='{_current}' rows={_rows} archives={_archives}";

        /// <summary>Opens on <paramref name="start"/> when it is a folder under one of the roots, else
        /// on the roots (straight into the root when there is one).</summary>
        public void Open(string start)
        {
            _panel.SetActive(true);
            if (!string.IsNullOrWhiteSpace(start) && RootOf(start) != null && Directory.Exists(start)) Show(start);
            else Show(_roots.Count == 1 ? _roots[0] : null);
        }

        public void Close() => _panel.SetActive(false);

        private void Show(string folder)
        {
            _current = folder;
            PlainUi.Clear(_list);
            _list.anchoredPosition = Vector2.zero; // back to the top of the list
            _rows = 0;
            _archives = folder != null && _tell == null ? GameDataManifest.CountIn(folder) : 0;
            _up.interactable = folder != null && _roots.Count > 0 && !(IsRoot(folder) && _roots.Count == 1);
            _choose.interactable = folder != null;

            if (folder == null)
            {
                _path.text = Own("Choose where to look");
                _hint.text = "";
                foreach (string root in _roots) AddRow(root, root);
                return;
            }

            _path.text = folder;
            string[] folders = null, files = Array.Empty<string>();
            try
            {
                folders = Directory.GetDirectories(folder);
                if (_ending != null) files = Array.FindAll(Directory.GetFiles(folder), file => file.EndsWith(_ending, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception)
            {
                // not readable: said below
            }
            if (folders == null)
            {
                _hint.text = $"<color=#FF7C6C>{Own("The game cannot read this folder.")}</color>";
                return;
            }
            _hint.text = _tell != null ? _tell(folder) : _archives == 0 ? "No Arcanum archives in this folder."
                : $"<color=#7CFC7C>This folder holds {_archives} of the {GameDataManifest.Count} Arcanum archives.</color>";
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (string path in files) AddRow(Path.GetFileName(path), path, () => Choose(path));
            Array.Sort(folders, StringComparer.OrdinalIgnoreCase);
            foreach (string path in folders)
            {
                string name = Path.GetFileName(path);
                if (name.Length == 0 || name[0] == '.') continue; // hidden folders
                if (_rows == MaxRows) break;
                AddRow(name, path);
            }
        }

        private void AddRow(string caption, string path, Action clicked = null)
        {
            Button row = PlainUi.Button(_list, caption, clicked ?? (() => Show(path)), height: _rowHeight);
            row.name = caption;
            PlainUi.Caption(row).alignment = TextAlignmentOptions.MidlineLeft;
            _rows++;
        }

        private void GoUp()
        {
            if (_current == null) return;
            if (IsRoot(_current))
            {
                Show(null);
                return;
            }
            string parent = Path.GetDirectoryName(_current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            Show(string.IsNullOrEmpty(parent) || RootOf(parent) == null ? null : parent);
        }

        private void Choose()
        {
            if (_current != null) Choose(_current);
        }

        private void Choose(string path)
        {
            Close();
            _chosen(path);
        }

        private void Cancel()
        {
            Close();
            _cancelled();
        }

        private bool IsRoot(string folder) => RootOf(folder) is string root && Same(root, folder);

        // The root a folder lies under, or null: the browser does not leave its roots.
        private string RootOf(string folder)
        {
            string full = Trim(folder);
            foreach (string root in _roots)
            {
                string start = Trim(root);
                if (full.Length == start.Length ? Same(full, start)
                    : full.StartsWith(start, StringComparison.OrdinalIgnoreCase) && IsSeparator(full[start.Length]))
                    return root;
            }
            return null;
        }

        private static bool Same(string a, string b) => string.Equals(Trim(a), Trim(b), StringComparison.OrdinalIgnoreCase);

        private static string Trim(string folder) => folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        private static bool IsSeparator(char ch) => ch == Path.DirectorySeparatorChar || ch == Path.AltDirectorySeparatorChar;
    }
}
