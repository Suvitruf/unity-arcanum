using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ApanasikDI;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Runtime.Boot;
using Arcanum.Runtime.Mods;
using Arcanum.World;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The page "Mods" of the title (documentation_unity/mods.md): the game on top of the list and under it the mods in the order in which
    /// they are laid over it. Every change is kept at once. The files are read anew when the player leaves the page.
    /// Built by <c>MainMenuBuilder</c>.
    /// </summary>
    public sealed class ModsPage : MonoBehaviour
    {
        private const int SharedTold = 3;
        private const float BrowserRow = 26f;
        private const long Megabyte = 1 << 20;

        private static readonly Color Chosen = new Color(1f, 0.84f, 0.4f), On = Color.white, Off = new Color(0.55f, 0.5f, 0.42f);

        [SerializeField] private Button[] Rows;
        [SerializeField] private TMP_Text[] RowNames;
        [SerializeField] private Button ScrollUp;
        [SerializeField] private Button ScrollDown;
        [SerializeField] private TMP_Text Details;
        [SerializeField] private TMP_Text Message;
        [SerializeField] private Button Back;
        [SerializeField] private Button Remove;
        [Tooltip("What can be done with the list.")]
        [SerializeField] private GameObject Actions;
        [SerializeField] private Button Switch;
        [SerializeField] private TMP_Text SwitchLabel;
        [SerializeField] private Button Sooner;
        [SerializeField] private Button Later;
        [SerializeField] private Button Kind;
        [SerializeField] private TMP_Text KindLabel;
        [SerializeField] private Button Letters;
        [SerializeField] private Button Add;
        [Tooltip("The two answers and the way out while something is asked or done.")]
        [SerializeField] private GameObject Answers;
        [SerializeField] private Button First;
        [SerializeField] private TMP_Text FirstLabel;
        [SerializeField] private Button Second;
        [SerializeField] private TMP_Text SecondLabel;
        [SerializeField] private Button Cancel;
        [Tooltip("Where the folders are chosen.")]
        [SerializeField] private RectTransform BrowserPanel;

        [Inject] private Controls.GameInput _input;
        [Inject] private GameFiles _files;

        private readonly Dictionary<string, ModContents> _contents = new Dictionary<string, ModContents>(); // by the folder of the mod
        private ModLibrary _library;
        private FolderBrowser _browser;
        private Action _close;
        private int _top, _selected; // 0: the game itself
        private string _lastFolder;

        // The work under way, off the main thread, and what comes after it.
        private Task _task;
        private Action _whenDone;
        private Func<string> _progress;
        private CancellationTokenSource _cancel;
        private Action _firstAnswer, _secondAnswer;

        private Mod Selected => _selected > 0 && _selected <= _library.Mods.Count ? _library.Mods[_selected - 1] : null;
        private bool IsAsking => _firstAnswer != null;
        private bool IsBusy => _task != null;

        /// <summary>The page as shown, for probes.</summary>
        public string Describe()
            => $"busy={IsBusy} asking={IsAsking} browsing={_browser?.IsOpen == true} selected={_selected} "
                + string.Join(" | ", _library.Mods.Select(mod => $"{(mod.IsOn ? "+" : "-")}{mod.Name}:{mod.Kind}"));

        private void Awake()
        {
            for (int i = 0; i < Rows.Length; i++)
            {
                int row = i;
                Rows[i].onClick.AddListener(() => Select(_top + row));
            }
            ScrollUp.onClick.AddListener(() => Scroll(-1));
            ScrollDown.onClick.AddListener(() => Scroll(1));
            Back.onClick.AddListener(GoBack);
            Switch.onClick.AddListener(() => Change(Turn));
            Kind.onClick.AddListener(() =>
            {
                if (Selected != null) Change(ChangeKind);
                else ChangeStory();
            });
            Letters.onClick.AddListener(ChangeLetters);
            Sooner.onClick.AddListener(() => Shift(-1));
            Later.onClick.AddListener(() => Shift(1));
            Add.onClick.AddListener(() => Browse(_lastFolder));
            Remove.onClick.AddListener(AskToRemove);
            First.onClick.AddListener(() => Answer(_firstAnswer));
            Second.onClick.AddListener(() => Answer(_secondAnswer));
            Cancel.onClick.AddListener(Stop);
        }

        /// <summary>Shows the list. <paramref name="close"/> is called when the player leaves the page.</summary>
        public void Open(Action close)
        {
            _close = close;
            gameObject.SetActive(true);
            _library = _files.OpenLibrary();
            _top = 0;
            Message.text = "";
            Add.interactable = _library != null;
            if (_library == null)
            {
                RefreshRows();
                Details.text = "Mods cannot be used here.";
                return;
            }
            Select(0);
            bool isFound = false;
            Do("Looking for mods...", () => isFound = _library.Discover(_files.Catalog), () =>
            {
                if (isFound) Write();
                ReadContents();
            });
        }

        private void OnDisable()
        {
            _cancel?.Cancel();
            _contents.Clear();
        }

        /// <summary>One step back: out of the folders, out of a question, out of the page.</summary>
        public void GoBack()
        {
            if (_browser?.IsOpen == true) _browser.Close();
            else if (IsBusy || IsAsking) Stop();
            else
            {
                gameObject.SetActive(false);
                _close();
            }
        }

        /// <summary>Whether the game has to begin anew for the list as it is now.</summary>
        public bool IsChanged => _library != null && !_files.IsSuspended && _files.IsChanged(_library);

        private void Update()
        {
            if (IsBusy)
            {
                if (!_task.IsCompleted)
                {
                    if (_progress != null) Message.text = _progress();
                    return;
                }
                Finish();
            }
            if (_browser?.IsOpen == true || _library == null) return;
            int steps = _input.ScrollSteps;
            if (steps != 0) Scroll(-steps * Controls.ScrollNotches.ListRows);
        }

        private void Do(string saying, Action work, Action whenDone, Func<string> progress = null)
        {
            _cancel = new CancellationTokenSource();
            _progress = progress;
            _whenDone = whenDone;
            if (saying != null) Message.text = saying;
            _task = Task.Run(work);
            ShowButtons();
        }

        private void Finish()
        {
            Task done = _task;
            Action next = _whenDone;
            _task = null;
            _progress = null;
            Exception error = done.Exception?.InnerException;
            Message.text = done.IsCanceled || error is OperationCanceledException ? "Nothing was added." : error != null ? "It did not work: " + error.Message : "";
            if (error != null && !(error is OperationCanceledException)) Debug.LogException(error, this);
            if (error == null && !done.IsCanceled) next?.Invoke();
            Refresh();
        }

        private void Stop()
        {
            _cancel?.Cancel();
            _firstAnswer = _secondAnswer = null;
            if (!IsBusy) Message.text = "";
            Refresh();
        }

        // What the mods bring is read once. A game that knows more mods than the one before finds them again here.
        private void ReadContents()
        {
            var unread = new Dictionary<string, IReadOnlyList<string>>();
            foreach (Mod mod in _library.Mods)
                if (!_contents.ContainsKey(KeyOf(mod)) && Directory.Exists(_library.RootOf(mod))) unread[KeyOf(mod)] = _files.Catalog.FoldersOf(mod, _library.RootOf(mod));
            if (unread.Count == 0) return;
            var read = new Dictionary<string, ModContents>();
            Do(null, () =>
            {
                foreach (KeyValuePair<string, IReadOnlyList<string>> one in unread) read.Add(one.Key, ModContents.Read(one.Value, _files.Catalog));
            }, () =>
            {
                foreach (KeyValuePair<string, ModContents> one in read) _contents[one.Key] = one.Value;
                bool isNews = false;
                foreach (Mod mod in _library.Mods)
                {
                    if (!_contents.TryGetValue(KeyOf(mod), out ModContents contents) || contents.Known?.Id == mod.Known) continue;
                    mod.Known = contents.Known?.Id;
                    isNews = true;
                }
                if (isNews) Write();
            });
        }

        private string KeyOf(Mod mod) => string.Join("|", _files.Catalog.FoldersOf(mod, _library.RootOf(mod)));

        private ModContents ContentsOf(Mod mod) => _contents.TryGetValue(KeyOf(mod), out ModContents contents) ? contents : null;

        // A module is turned on to be played, and turned off the game's own story is back.
        private void Turn(Mod mod)
        {
            mod.IsOn = !mod.IsOn;
            if (mod.Kind != ModKind.Module) return;
            IReadOnlyList<string> own = InstallLayers.ModulesOf(_library.RootOf(mod));
            if (mod.IsOn) _library.Story = own.FirstOrDefault();
            else if (own.Contains(_library.Story, StringComparer.OrdinalIgnoreCase)) _library.Story = null;
        }

        private void ChangeStory()
        {
            List<string> stories = _files.StoriesOf(_library).ToList();
            if (stories.Count == 0) return;
            int next = (stories.IndexOf(_files.StoryOf(_library) ?? ModContents.MainModule) + 1) % stories.Count;
            _library.Story = next == 0 ? null : stories[next];
            Keep();
        }

        // A known mod has its kind. One with several parts shows the next of them instead.
        private void ChangeKind(Mod mod)
        {
            ModDescription known = _files.Catalog.Find(mod.Known);
            if (known == null)
            {
                mod.Kind = (ModKind)(((int)mod.Kind + 1) % 3);
                return;
            }
            if (known.Variants.Length == 0) return;
            int next = Array.IndexOf(known.Variants, _files.Catalog.VariantOf(mod)) + 1;
            mod.Variant = known.Variants[next % known.Variants.Length].Name;
            ReadContents();
        }

        // ── The list ─────────────────────────────────────────────────────────────────────────────────────────────

        private void Select(int index)
        {
            if (IsBusy || IsAsking) return;
            _selected = Mathf.Clamp(index, 0, _library?.Mods.Count ?? 0);
            Message.text = "";
            Refresh();
        }

        private void Scroll(int delta)
        {
            _top = Mathf.Clamp(_top + delta, 0, Mathf.Max(0, (_library?.Mods.Count ?? 0) + 1 - Rows.Length));
            RefreshRows();
        }

        private void Shift(int step)
        {
            Mod mod = Selected;
            if (mod == null || !_library.Move(mod, step)) return;
            _selected += step;
            if (_selected < _top) _top = _selected;
            if (_selected >= _top + Rows.Length) _top = _selected - Rows.Length + 1;
            Keep();
        }

        private void Change(Action<Mod> change)
        {
            if (Selected == null) return;
            change(Selected);
            Keep();
        }

        // From what the texts tell through all pages and back.
        private void ChangeLetters()
        {
            int? now = Selected != null ? Selected.CodePage : _library.CodePage;
            int next = now.HasValue ? CodePage.All.ToList().FindIndex(page => page.Number == now) + 1 : 0;
            int? chosen = next < CodePage.All.Count ? CodePage.All[next].Number : (int?)null;
            if (Selected != null) Selected.CodePage = chosen;
            else _library.CodePage = chosen;
            Keep();
        }

        private static string TellLetters(int? chosen, CodePage found)
            => chosen.HasValue ? $"\nLetters of its texts: {CodePage.Find(chosen.Value)?.Name}, as you chose." : found == null || found == CodePage.Western ? "" : $"\nLetters of its texts: {found.Name}.";

        // The list goes to the disk with every change, and a changed one is tried again.
        private void Keep()
        {
            Message.text = "";
            Write();
            _files.Resume();
            Refresh();
        }

        private void Write()
        {
            try { _library.Save(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Message.text = "The list cannot be kept: " + e.Message; }
        }

        private void Refresh()
        {
            RefreshRows();
            ShowButtons();
            Details.text = Selected == null ? TellGame() : Tell(Selected);
        }

        private void RefreshRows()
        {
            int count = _library == null ? 0 : _library.Mods.Count + 1;
            var active = new HashSet<Mod>(_library?.Active ?? Enumerable.Empty<Mod>());
            bool isGameUsed = !active.Any(mod => mod.Kind == ModKind.WholeGame);
            for (int row = 0; row < Rows.Length; row++)
            {
                int index = _top + row;
                Rows[row].gameObject.SetActive(index < count);
                if (index >= count) continue;
                Mod mod = index == 0 ? null : _library.Mods[index - 1];
                RowNames[row].text = mod == null ? _files.StoryOf(_library) is string story ? $"Arcanum: {story}" : "Arcanum" : $"{index}. {mod.Name}{(mod.IsOn && Troubles(mod).Any() ? " (!)" : "")}";
                RowNames[row].color = index == _selected ? Chosen : (mod == null ? isGameUsed : active.Contains(mod)) ? On : Off;
            }
            ScrollUp.interactable = _top > 0;
            ScrollDown.interactable = _top + Rows.Length < count;
        }

        private void ShowButtons()
        {
            Mod mod = Selected;
            Actions.SetActive(!IsBusy && !IsAsking);
            Answers.SetActive(IsBusy && _progress != null || IsAsking);
            First.gameObject.SetActive(IsAsking);
            Second.gameObject.SetActive(_secondAnswer != null);
            Back.interactable = !IsBusy;
            Remove.interactable = mod != null && !IsBusy && !IsAsking;
            ModDescription known = _files.Catalog.Find(mod?.Known);
            Letters.interactable = _library != null;
            Switch.interactable = mod != null;
            Kind.interactable = _library != null && (mod == null ? _files.StoriesOf(_library).Count > 1 : known == null || known.Variants.Length > 1);
            KindLabel.text = mod == null ? "Story" : known != null && known.Variants.Length > 1 ? "Language" : "Kind";
            SwitchLabel.text = mod?.IsOn == true ? "Turn off" : "Turn on";
            Sooner.interactable = _selected > 1;
            Later.interactable = mod != null && _selected < _library.Mods.Count;
        }

        // ── What is told of a mod ────────────────────────────────────────────────────────────────────────────────

        private string TellGame()
        {
            const string Order = "The mods are laid over the game from the top of the list to its end: a later one covers those before it. Your files of Arcanum are never changed.";
            if (_library == null) return "";
            if (_files.IsSuspended) return $"The game did not start with these mods and runs without them. Change the list to try again.\n\n{Order}";
            string text = _library.Mods.Count == 0
                ? $"No mods yet. Press Add and choose the folder of a mod or its .zip. An installer (.exe) has to be unpacked first.\n\n{Order}" : Order;
            string story = _files.StoryOf(_library);
            string played = story == null ? "" : $"\n\nThe story that is played: {story}. It has saves of its own.";
            return $"{text}{played}\n\nA mod can also be laid into\n{_library.Folder}\n{TellLetters(_library.CodePage, _files.Letters)}";
        }

        private string Tell(Mod mod)
        {
            string root = _library.RootOf(mod);
            string text = mod.Name + "\n" + (mod.Kind switch
            {
                ModKind.WholeGame => "A whole game: what stands before it in the list is not used.",
                ModKind.Module => mod.IsOn && InstallLayers.ModulesOf(_library.RootOf(mod)).Contains(_files.StoryOf(_library), StringComparer.OrdinalIgnoreCase)
                    ? "A story of its own. It is the one that is played." : "A story of its own beside that of Arcanum. Turn it on to play it.",
                _ => "An addition to the game.",
            });
            ModDescription known = _files.Catalog.Find(mod.Known);
            if (known != null)
            {
                if (known.Name != mod.Name) text = $"{mod.Name}: {known.Name}{text.Substring(mod.Name.Length)}";
                if (known.Variants.Length > 1) text += $"\nLanguage: {_files.Catalog.VariantOf(mod).Name}.";
                if (known.WantsNewGame) text += "\nBegin a new game with it. Saves made without it can break.";
                if (known.Note != null) text += "\n" + known.Note;
            }
            foreach (string trouble in Troubles(mod)) text += "\n(!) " + trouble;
            if (!Directory.Exists(root)) return $"{text}\nIts folder is gone: {root}";
            if (!ModLibrary.IsOwn(mod)) text += $"\nRead from {root}";
            ModContents contents = ContentsOf(mod);
            if (contents == null) return text + "\nReading...";
            text += $"\n{contents.FileCount} {(contents.FileCount == 1 ? "file" : "files")}: {string.Join(", ", contents.Layers.Take(SharedTold))}{(contents.Layers.Count > SharedTold ? $" and {contents.Layers.Count - SharedTold} more" : "")}";
            if (contents.Unreadable.Count > 0) text += $"\nCannot be read: {string.Join(", ", contents.Unreadable)}";
            text += TellLetters(mod.CodePage, contents.CodePage);
            if (contents.Kind != mod.Kind) text += $"\nIt looks like {(contents.Kind == ModKind.WholeGame ? "a whole game" : contents.Kind == ModKind.Module ? "a story of its own" : "an addition")}.";
            return mod.IsOn ? text + TellShared(mod, contents) : text;
        }

        // What the description asks for and the list has not.
        private IEnumerable<string> Troubles(Mod mod)
        {
            ModDescription known = _files.Catalog.Find(mod.Known);
            if (known == null) yield break;
            List<Mod> under = _library.Mods.TakeWhile(other => other != mod).Where(other => other.IsOn).ToList();
            foreach (string id in known.Needs)
                if (under.All(other => other.Known != id)) yield return $"It needs {_files.Catalog.Find(id).Name} turned on before it in the list.";
            foreach (string id in known.Excludes)
                if (_library.Mods.Any(other => other != mod && other.IsOn && other.Known == id)) yield return $"It does not go with {_files.Catalog.Find(id).Name}.";
        }

        // Two mods that bring one file cannot both have it: the player is told which one counts.
        private string TellShared(Mod mod, ModContents contents)
        {
            var shared = new List<string>();
            int own = _library.Mods.ToList().IndexOf(mod);
            for (int i = 0; i < _library.Mods.Count; i++)
            {
                Mod other = _library.Mods[i];
                if (other == mod || !other.IsOn || !(ContentsOf(other) is ModContents others)) continue;
                List<string> files = contents.SharedWith(others).ToList();
                if (files.Count == 0) continue;
                string number = files.Count == 1 ? files[0] : $"{files.Count} files";
                shared.Add(i < own ? $"Covers {number} of {other.Name}." : $"{other.Name} covers {number} of it.");
            }
            string rest = shared.Count > SharedTold ? $"\nAnd so with {shared.Count - SharedTold} more." : "";
            return shared.Count == 0 ? "" : "\n" + string.Join("\n", shared.Take(SharedTold)) + rest;
        }

        // ── Adding and taking away ───────────────────────────────────────────────────────────────────────────────

        private void Browse(string start)
        {
            if (_browser == null)
            {
                IReadOnlyList<string> roots = GameDataProviders.ForCurrentPlatform(this).BrowseRoots;
                _browser = new FolderBrowser(BrowserPanel, roots, BrowserRow, Look, () => { }, _ => "Step into the folder of the mod and choose it, or choose a .zip.", ".zip");
            }
            _browser.Open(start);
        }

        /// <summary>Looks at a folder or a .zip and offers to add what is in it (the folder browser, probes).</summary>
        public void Look(string path)
        {
            if (IsBusy || _library == null) return;
            _lastFolder = Path.GetDirectoryName(path);
            ModSource source = null;
            Do("Looking into it...", () => source = ModSource.Look(path, _files.Catalog, _cancel.Token), () => Offer(source));
        }

        private void Offer(ModSource source)
        {
            if (source.Problem != null)
            {
                Message.text = source.Problem;
                return;
            }
            if (GameDataLocator.Find("arcanum2.dat") is string own && Path.GetFullPath(source.Path).Equals(Path.GetDirectoryName(Path.GetFullPath(own)), StringComparison.OrdinalIgnoreCase))
            {
                Message.text = "These are the files of your game itself.";
                return;
            }
            long size = source.Parts.Sum(part => part.Size);
            string what = source.Parts.Count == 1 ? $"\"{source.Parts[0].Name}\"" : $"{source.Parts.Count} mods of \"{Path.GetFileName(source.Path)}\"";
            if (source.IsZip) Install(source, isCopied: true);
            else Ask($"{what}, {Megabytes(size)}. A copy stays when the folder goes. A large mod can be read where it lies.", "Copy", () => Install(source, isCopied: true), "Read there", () => Install(source, isCopied: false));
        }

        private void Install(ModSource source, bool isCopied)
        {
            var added = new List<Mod>();
            var progress = new ModSource.Progress { Total = source.Parts.Sum(part => part.Size) };
            string home = _library.Folder;
            Do(null, () =>
            {
                foreach (ModSource.Part part in source.Parts)
                {
                    string from = Path.Combine(source.Path, part.Place), folder = from;
                    if (isCopied)
                    {
                        folder = ModLibrary.Unique(FolderNameOf(part.Name), name => Directory.Exists(Path.Combine(home, name)));
                        source.Copy(part, Path.Combine(home, folder), progress, _cancel.Token);
                    }
                    var mod = new Mod
                    {
                        Name = part.Name,
                        Folder = folder,
                    };
                    _library.Describe(mod, _files.Catalog);
                    lock (added) added.Add(mod);
                }
            }, () =>
            {
                foreach (Mod mod in added)
                {
                    _library.Add(mod);
                    if (added.Count == 1) Turn(mod);
                }
                _selected = _library.Mods.Count - added.Count + 1;
                _top = Mathf.Max(0, _selected - Rows.Length + 1);
                Keep();
                string left = source.LeftOut.Count > 0 ? $" The game has no use for {string.Join(", ", source.LeftOut.Take(SharedTold))}." : "";
                Message.text = (added.Count == 1 ? "Added." : $"Added {added.Count} mods. Turn on those you want.") + left;
                ReadContents();
            }, () => $"{(isCopied ? "Copying" : "Reading")}: {Megabytes(Interlocked.Read(ref progress.Done))} of {Megabytes(progress.Total)}");
        }

        private static string FolderNameOf(string name)
            => new string(name.Select(sign => Path.GetInvalidFileNameChars().Contains(sign) || sign == '/' || sign == '\\' || sign == ':' ? '_' : sign).ToArray()).Trim('.', ' ') is { Length: > 0 } clean ? clean : "Mod";

        private static string Megabytes(long bytes) => bytes < Megabyte ? "under 1 MB" : $"{bytes / Megabyte} MB";

        private void AskToRemove()
        {
            Mod mod = Selected;
            if (mod == null || IsBusy) return;
            Ask(ModLibrary.IsOwn(mod) ? $"Delete \"{mod.Name}\" from the mods of the game?" : $"Take \"{mod.Name}\" out of the list? Its folder stays.",
                ModLibrary.IsOwn(mod) ? "Delete" : "Take out", () => Do("Deleting...", () => _library.Remove(mod), () =>
                {
                    _selected = Mathf.Min(_selected, _library.Mods.Count);
                    Keep();
                }));
        }

        private void Ask(string question, string first, Action onFirst, string second = null, Action onSecond = null)
        {
            Message.text = question;
            FirstLabel.text = first;
            _firstAnswer = onFirst;
            SecondLabel.text = second ?? "";
            _secondAnswer = onSecond;
            ShowButtons();
        }

        private void Answer(Action answer)
        {
            _firstAnswer = _secondAnswer = null;
            Message.text = "";
            answer();
        }
    }
}
