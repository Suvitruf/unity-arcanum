using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace Arcanum.Runtime.Mods
{
    /// <summary>
    /// The mods the player has, in the order in which they are laid over the game: a later one covers an earlier one.
    /// Each lies in a folder of its own beside the list, or where the player has it. The files of the original are
    /// never touched.
    /// </summary>
    public sealed class ModLibrary
    {
        private const string ListName = "mods.json";

        /// <summary>A folder with this in front of its name is being made or taken away.</summary>
        internal const string HiddenMark = ".";

        // What stands in the file.
        private sealed class Choice
        {
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? CodePage;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string Story;
            [JsonProperty] public List<Mod> Mods = new List<Mod>();
        }

        private readonly Choice _choice;
        private readonly List<Mod> _mods;

        private ModLibrary(string folder, Choice choice)
        {
            Folder = folder;
            _choice = choice;
            _mods = choice.Mods;
        }

        /// <summary>The code page of the texts of the player's own game, if the player had to tell it.</summary>
        public int? CodePage
        {
            get => _choice.CodePage;
            set => _choice.CodePage = value;
        }

        /// <summary>The module that is played; null for the game's own story.</summary>
        public string Story
        {
            get => _choice.Story;
            set => _choice.Story = value;
        }

        /// <summary>Where the mods of the game lie.</summary>
        public string Folder { get; }

        /// <summary>From the one that is laid first to the one that covers all others.</summary>
        public IReadOnlyList<Mod> Mods => _mods;

        /// <summary>Those the game is played with, the one that covers the others in front. A whole game ends them.</summary>
        public IEnumerable<Mod> Active
        {
            get
            {
                for (int i = _mods.Count - 1; i >= 0; i--)
                {
                    Mod mod = _mods[i];
                    if (!mod.IsOn || !Directory.Exists(RootOf(mod))) continue;
                    yield return mod;
                    if (mod.Kind == ModKind.WholeGame) yield break;
                }
            }
        }

        public string RootOf(Mod mod) => IsOwn(mod) ? Path.Combine(Folder, mod.Folder) : mod.Folder;

        /// <summary>Whether the mod lies in the folder of the game, and is deleted with its line in the list.</summary>
        public static bool IsOwn(Mod mod) => !Path.IsPathRooted(mod.Folder);

        /// <summary>Reads the list. One that cannot be read is put aside, and the mods beside it are found again.</summary>
        public static ModLibrary Load(string folder, Action<string, Exception> onUnreadable)
        {
            Choice choice = null;
            string path = Path.Combine(folder, ListName);
            try
            {
                if (File.Exists(path)) choice = JsonConvert.DeserializeObject<Choice>(File.ReadAllText(path));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
            {
                onUnreadable(path, e);
                if (e is JsonException) File.Copy(path, path + ".damaged", overwrite: true);
            }

            choice ??= new Choice();
            choice.Mods = (choice.Mods ?? new List<Mod>()).Where(mod => mod != null && !string.IsNullOrEmpty(mod.Folder)).ToList();
            var library = new ModLibrary(folder, choice);
            foreach (Mod mod in library._mods) mod.Name ??= Path.GetFileName(mod.Folder);
            return library;
        }

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            string path = Path.Combine(Folder, ListName), written = path + ".new";
            File.WriteAllText(written, JsonConvert.SerializeObject(_choice, Formatting.Indented));
            if (File.Exists(path)) File.Replace(written, path, null);
            else File.Move(written, path);
        }

        /// <summary>Lays a mod over all others.</summary>
        public void Add(Mod mod)
        {
            mod.Name = Unique(mod.Name, name => _mods.Any(other => string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)));
            _mods.Add(mod);
        }

        /// <summary>Lays a mod sooner (-1) or later (1).</summary>
        public bool Move(Mod mod, int step)
        {
            int from = _mods.IndexOf(mod), to = from + step;
            if (from < 0 || to < 0 || to >= _mods.Count) return false;
            _mods.RemoveAt(from);
            _mods.Insert(to, mod);
            return true;
        }

        /// <summary>Takes a mod out of the list, and its folder away if it is one of the game's.</summary>
        public void Remove(Mod mod)
        {
            if (!_mods.Remove(mod) || !IsOwn(mod)) return;
            string root = Path.GetFullPath(RootOf(mod)), home = Path.GetFullPath(Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!root.StartsWith(home, StringComparison.Ordinal) || root.Length == home.Length || !Directory.Exists(root)) return;
            Directory.Delete(root, recursive: true);
        }

        /// <summary>Puts what the player laid into the folder by hand at the end of the list, switched off.</summary>
        public bool Discover(ModCatalog catalog)
        {
            if (!Directory.Exists(Folder)) return false;
            int before = _mods.Count;
            foreach (string path in Directory.GetDirectories(Folder).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(path);
                if (name.StartsWith(HiddenMark, StringComparison.Ordinal) || _mods.Any(mod => IsUnder(mod.Folder, name))) continue;
                ModSource source = ModSource.Look(path, catalog, default);
                foreach (ModSource.Part part in source.Parts)
                {
                    var mod = new Mod
                    {
                        Name = part.Name,
                        Folder = part.Place.Length == 0 ? name : name + "/" + part.Place,
                    };
                    Describe(mod, catalog);
                    Add(mod);
                }
            }
            return _mods.Count > before;
        }

        /// <summary>Finds out what a new mod is. A known one gets its own name in place of that of its folder.</summary>
        public void Describe(Mod mod, ModCatalog catalog)
        {
            ModContents contents = ModContents.Read(new[] { RootOf(mod) }, catalog);
            mod.Known = contents.Known?.Id;
            mod.Kind = contents.Kind;
            mod.Name = contents.Known?.Name ?? mod.Name;
        }

        /// <summary>A name nobody has: "UAP", "UAP 2".</summary>
        internal static string Unique(string name, Func<string, bool> isTaken)
        {
            string free = name;
            for (int i = 2; isTaken(free); i++) free = $"{name} {i}";
            return free;
        }

        private static bool IsUnder(string folder, string name)
            => folder.Equals(name, StringComparison.OrdinalIgnoreCase) || folder.StartsWith(name + "/", StringComparison.OrdinalIgnoreCase);
    }
}
