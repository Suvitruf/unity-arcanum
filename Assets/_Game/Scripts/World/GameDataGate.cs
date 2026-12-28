using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Arcanum.Runtime; // GameDataLocator's legacy namespace (it lives in this assembly)
using UnityEngine;

namespace Arcanum.World
{
    /// <summary>Which original-game archives the runtime needs, and whether they're resolvable right now.
    /// The boot scene shows this as a checklist; <see cref="AllRequiredReadable"/> gates entering the game.
    /// <para>Being there is not enough: on Android a file in the shared storage answers "exists" to an
    /// app that has not been given file access, and then refuses to be opened (the system's storage
    /// layer lets a path be looked up and checks the permission at the open). So every archive is
    /// also opened once (<see cref="CanRead"/>).</para></summary>
    public static class GameDataManifest
    {
        /// <summary>Without these the game cannot start: tiles/scenery/mes, sectors/mobiles, and the
        /// critter art with its tables (<c>art/monster/monster.mes</c> is in <c>arcanum1.dat</c> — the
        /// boot stops on it).</summary>
        public static readonly string[] Required = { "arcanum1.dat", "arcanum2.dat", "modules/Arcanum.dat" };

        /// <summary>Wanted for a complete game (the patch archives: portraits, descriptions, fixes, and the
        /// patch of the module: its objects and encounters) but bootable without.</summary>
        public static readonly string[] Optional = { "arcanum3.dat", "arcanum4.dat", "modules/Arcanum.PATCH0" };

        /// <summary>Every required archive is found and can be opened.</summary>
        public static bool AllRequiredReadable
        {
            get
            {
                foreach (string name in Required)
                    if (!CanRead(GameDataLocator.Find(name)))
                        return false;
                return true;
            }
        }

        /// <summary>Resolved path per archive (null = missing) and whether it can be opened — required
        /// first, then optional.</summary>
        public static IEnumerable<(string name, bool required, string path, bool readable)> Status()
        {
            foreach (string n in Required)
            {
                string path = GameDataLocator.Find(n);
                yield return (n, true, path, CanRead(path));
            }
            foreach (string n in Optional)
            {
                string path = GameDataLocator.Find(n);
                yield return (n, false, path, CanRead(path));
            }
        }

        /// <summary>Whether a file can be opened for reading, the way the archive reader opens it. False
        /// for no path, a missing file, and a file the system will not let the game open.</summary>
        public static bool CanRead(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }

        /// <summary>Maps a bare picked/copied file name to its manifest slot: the numbered archives keep
        /// their names; a flat <c>Arcanum.dat</c> (or <c>arcanum.dat</c>) is the module archive.</summary>
        public static string SlotFor(string bareName)
        {
            if (bareName.Equals("Arcanum.dat", StringComparison.OrdinalIgnoreCase)) return "modules/Arcanum.dat";
            foreach (string n in Required)
                if (Path.GetFileName(n).Equals(bareName, StringComparison.OrdinalIgnoreCase)) return n;
            foreach (string n in Optional)
                if (Path.GetFileName(n).Equals(bareName, StringComparison.OrdinalIgnoreCase)) return n;
            return null; // not an archive we use
        }

        /// <summary>How many of the manifest archives a folder holds (install layout or flat copies; the
        /// folder itself or an <c>Arcanum</c> folder inside it), without registering anything — what a
        /// folder browser shows before the player chooses.</summary>
        public static int CountIn(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return 0;
            int best = 0;
            foreach (string candidate in new[] { dir, Path.Combine(dir, "Arcanum") })
            {
                int found = 0;
                foreach (string name in Required) found += Holds(candidate, name) ? 1 : 0;
                foreach (string name in Optional) found += Holds(candidate, name) ? 1 : 0;
                best = Math.Max(best, found);
            }
            return best;
        }

        private static IEnumerable<string> AllNames()
        {
            foreach (string name in Required) yield return name;
            foreach (string name in Optional) yield return name;
        }

        /// <summary>The number of archives the manifest lists.</summary>
        public static int Count => Required.Length + Optional.Length;

        private static bool Holds(string dir, string name)
        {
            try
            {
                return File.Exists(Path.Combine(dir, name.Replace('/', Path.DirectorySeparatorChar)))
                    || File.Exists(Path.Combine(dir, Path.GetFileName(name)));
            }
            catch (Exception)
            {
                return false; // a folder the game may not read
            }
        }

        /// <summary>Scan a folder for the manifest archives — install layouts (<c>modules/</c> subdir) and
        /// flat copies both count — and register what's found as file overrides. Returns how many matched.</summary>
        public static int ScanFolder(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return 0;
            int found = 0;
            foreach (string name in AllNames())
            {
                string laidOut = Path.Combine(dir, name.Replace('/', Path.DirectorySeparatorChar));
                string flat = Path.Combine(dir, Path.GetFileName(name));
                string hit = File.Exists(laidOut) ? laidOut : File.Exists(flat) ? flat : null;
                if (hit != null) { GameDataLocator.RegisterFileOverride(name, hit); found++; }
            }
            return found;
        }
    }

    /// <summary>The platform-specific way of getting the player's own data files to the game. The boot
    /// scene (<c>DataGateController</c>) drives one of these; resolution always lands in
    /// <see cref="GameDataLocator"/> so the game scenes stay platform-agnostic.</summary>
    public interface IGameDataProvider
    {
        /// <summary>Platform how-to shown above the checklist.</summary>
        string Instructions { get; }

        /// <summary>Label for the action button (null = no button, e.g. nothing pickable).</summary>
        string PickLabel { get; }

        /// <summary>Whether the UI should offer a free-text folder path input.</summary>
        bool UsesPathInput { get; }

        /// <summary>Run the platform action — open the browser picker, apply/rescan a folder path.
        /// <paramref name="userInput"/> carries the path field's text where <see cref="UsesPathInput"/>.</summary>
        void Pick(string userInput, Action changed, Action<string> error);

        /// <summary>Where a folder browser starts from — drives, storage volumes. Empty: the platform has
        /// no folders to browse (a web page).</summary>
        IReadOnlyList<string> BrowseRoots => Array.Empty<string>();

        /// <summary>Label of the "let the game read my files" button; null where nothing has to be
        /// allowed.</summary>
        string AccessLabel => null;

        /// <summary>Whether the game may read the player's folders now.</summary>
        bool HasAccess => true;

        /// <summary>Asks the system for that access (it may answer on another screen; poll
        /// <see cref="HasAccess"/>).</summary>
        void RequestAccess() { }
    }

    /// <summary>Picks the provider for the running platform. <paramref name="host"/> owns any components
    /// the provider needs (the WebGL picker must live on a uniquely-named GameObject).</summary>
    public static class GameDataProviders
    {
        public const string ChosenRootPref = "arcanum.data.root"; // desktop/android persisted folder

        public static IGameDataProvider ForCurrentPlatform(MonoBehaviour host)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new WebGlGameDataProvider(host);
#elif UNITY_ANDROID && !UNITY_EDITOR
            return new AndroidGameDataProvider();
#else
            return new DesktopGameDataProvider();
#endif
        }

        /// <summary>Makes a folder the player chose the place the archives are read from, and remembers
        /// it for the next run. The folder may be the install itself or the folder that holds it (the
        /// Steam layout nests <c>Arcanum/Arcanum</c>). False, with the reason, when it is not a folder
        /// or holds no archive.</summary>
        public static bool UseFolder(string input, out string problem)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string dir = CleanPath(input, home, Path.DirectorySeparatorChar == '/');
            problem = null;
            if (!Directory.Exists(dir))
            {
                problem = $"Folder not found: {dir}";
                return false;
            }
            GameDataLocator.AddRootOverride(dir);
            int found = GameDataManifest.ScanFolder(dir) + GameDataManifest.ScanFolder(Path.Combine(dir, "Arcanum"));
            if (found == 0)
            {
                problem = "No Arcanum .dat archives found in that folder.";
                return false;
            }
            PlayerPrefs.SetString(ChosenRootPref, dir);
            PlayerPrefs.Save();
            return true;
        }

        /// <summary>The folder a player meant by what they typed or pasted: without the quotes around it,
        /// with <c>~</c> for the home folder, and, where a backslash is no separator
        /// (<paramref name="isUnix"/>), without the ones a terminal puts before spaces and brackets.</summary>
        public static string CleanPath(string input, string home, bool isUnix)
        {
            string path = (input ?? "").Trim();
            bool isQuoted = path.Length > 1 && path[0] == path[path.Length - 1] && (path[0] == '"' || path[0] == '\'');
            if (isQuoted) path = path.Substring(1, path.Length - 2);
            else path = path.Trim('"');
            if (!isUnix) return path;
            if (!isQuoted) path = Regex.Replace(path, @"\\(.)", "$1");
            bool isHome = path == "~" || path.StartsWith("~/", StringComparison.Ordinal);
            return isHome && !string.IsNullOrEmpty(home) ? home + path.Substring(1) : path;
        }

        /// <summary>Re-apply the persisted folder choice (call once at boot, before the first Find).</summary>
        public static void ApplySavedRoot()
        {
            // Android: what was copied into the app's own folder counts without any permission.
            if (Application.platform == RuntimePlatform.Android) GameDataManifest.ScanFolder(AndroidGameDataProvider.DataFolder);

            string saved = PlayerPrefs.GetString(ChosenRootPref, null);
            if (!string.IsNullOrEmpty(saved) && Directory.Exists(saved))
            {
                GameDataLocator.AddRootOverride(saved);
                GameDataManifest.ScanFolder(saved);
                GameDataManifest.ScanFolder(Path.Combine(saved, "Arcanum"));
            }
        }
    }

    /// <summary>Windows/Linux/macOS + editor: auto-locates via <see cref="GameDataLocator"/>'s config and
    /// common install paths; the user can type/paste their install folder, persisted for next runs.</summary>
    public sealed class DesktopGameDataProvider : IGameDataProvider
    {
        private static bool IsMac
            => Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.OSXEditor;

        public string Instructions =>
            "The game reads your own Arcanum install. If nothing was auto-detected, paste the path to the " +
            "folder that contains the .dat files (e.g. " +
            (IsMac ? "~/Games/Arcanum, copied from a Windows install" : "C:\\Games\\Arcanum or the Steam/GOG install dir") +
            ") and Apply.";

        public string PickLabel => "Apply folder";
        public bool UsesPathInput => true;

        public IReadOnlyList<string> BrowseRoots
        {
            get
            {
                var roots = new List<string>();
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(home)) roots.Add(home);
                try
                {
                    // On a Mac the "logical drives" are every mount of the system, /dev and the hidden
                    // parts of its disk among them; the disks a player knows are the ones in /Volumes.
                    roots.AddRange(IsMac ? Directory.GetDirectories("/Volumes") : Directory.GetLogicalDrives());
                }
                catch (Exception)
                {
                    // no drive list on this system: the home folder is enough to start from
                }
                return roots;
            }
        }

        public void Pick(string userInput, Action changed, Action<string> error)
        {
            if (string.IsNullOrWhiteSpace(userInput)) { error?.Invoke("Enter a folder path first."); return; }
            if (GameDataProviders.UseFolder(userInput, out string problem)) changed?.Invoke();
            else error?.Invoke(problem);
        }
    }

    /// <summary>Android: the player chooses the folder their Arcanum install was copied to — on the
    /// device or on its SD card — and the game reads the archives where they are. That needs the "all
    /// files access" permission (Android 11+; the storage permission before it), asked for on this
    /// screen. Without it the app's own data folder still works: files copied there over USB are found
    /// by a rescan.</summary>
    public sealed class AndroidGameDataProvider : IGameDataProvider
    {
        public static string DataFolder => Path.Combine(Application.persistentDataPath, "GameData");

        public string Instructions =>
            "Copy your Arcanum folder to this device or to its SD card, then choose it here. The game reads " +
            "the files where they are - nothing is copied. Android asks once to let the game read your files.\n" +
            "Without that permission, copy the .dat files over USB into:\n" + DataFolder;

        public string PickLabel => "Use this folder";
        public bool UsesPathInput => true;
        public IReadOnlyList<string> BrowseRoots => AndroidStorage.Volumes();
        public string AccessLabel => "Allow file access";
        public bool HasAccess => AndroidStorage.HasFileAccess();

        public void RequestAccess() => AndroidStorage.RequestFileAccess();

        public void Pick(string userInput, Action changed, Action<string> error)
        {
            Directory.CreateDirectory(DataFolder); // make the fallback folder visible over USB from the first run
            int own = GameDataManifest.ScanFolder(DataFolder);
            if (string.IsNullOrWhiteSpace(userInput))
            {
                if (own > 0) changed?.Invoke();
                else error?.Invoke("Choose the folder with your Arcanum files first.");
                return;
            }
            if (GameDataProviders.UseFolder(userInput, out string problem) || own > 0) changed?.Invoke();
            else error?.Invoke(HasAccess ? problem : problem + " The game has no file access yet.");
        }
    }

    /// <summary>WebGL: the browser can't see the host filesystem, so the player uploads their own .dat
    /// files via the native picker (<see cref="WebGLFilePicker"/> → emscripten MEMFS under /arcanum).
    /// Uploads accumulate across picks; they do NOT survive a page reload.</summary>
    public sealed class WebGlGameDataProvider : IGameDataProvider
    {
        private readonly WebGLFilePicker _picker;

        public WebGlGameDataProvider(MonoBehaviour host)
            => _picker = host.gameObject.GetComponent<WebGLFilePicker>() ?? host.gameObject.AddComponent<WebGLFilePicker>();

        public string Instructions =>
            "Select your own Arcanum .dat files (multi-select works; you can pick in several rounds). " +
            "The data never leaves your browser. Uploads last for this session only — re-select after a page reload.";

        public string PickLabel => "Select .dat files…";
        public bool UsesPathInput => false;

        public void Pick(string userInput, Action changed, Action<string> error)
        {
            _picker.Pick(names =>
            {
                int n = 0;
                foreach (string name in names)
                {
                    string slot = GameDataManifest.SlotFor(name);
                    if (slot == null) { Debug.Log($"[DataGate] '{name}' isn't an archive the game uses — ignored."); continue; }
                    GameDataLocator.RegisterFileOverride(slot, WebGLFilePicker.PathFor(name));
                    n++;
                }
                if (n == 0) error?.Invoke("None of the selected files are Arcanum archives (.dat).");
                else changed?.Invoke();
            }, reason => error?.Invoke(reason));
        }
    }
}
