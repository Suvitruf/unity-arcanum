using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Arcanum.Formats;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.World;
using UnityEngine;

namespace Arcanum.Runtime.Mods
{
    /// <summary>
    /// The files this run of the game is played with: the player's mods and the original under them. A start that fails with
    /// mods is made again without them. They stay out until the player changes the list (documentation_unity/mods.md). Who made it closes
    /// the <see cref="Vfs"/>.
    /// </summary>
    internal sealed class GameFiles
    {
        /// <summary>Optional folder of mods for one Editor session. A session that writes no saves or has a profile
        /// directory of its own has no mods without one. <see cref="NoFolder"/> asks for none.</summary>
        public const string FolderKey = "Arcanum.ModsFolder";

        private const string NoFolder = "none";
        private const string CatalogName = "known-mods"; // of Resources
        private const string StartingName = ".starting"; // beside the list while a start with mods is under way
        private static readonly string[] KnownArchives = { "arcanum1.dat", "arcanum2.dat", "arcanum3.dat", "arcanum4.dat", "tig.dat" };

        private readonly Dictionary<string, Exception> _unreadable = new Dictionary<string, Exception>();
        private readonly List<string> _mounted;
        private readonly string _folder = FolderOfMods(); // null where there are none
        private readonly string _root;
        private bool _isFailed;

        /// <param name="root">The folder of the original.</param>
        public GameFiles(string root)
        {
            _root = root;
            Catalog = ModCatalog.Parse(Resources.Load<TextAsset>(CatalogName).text);
            ModLibrary library = OpenLibrary();
            List<Mod> active = library?.Active.ToList() ?? new List<Mod>();
            string story = StoryOf(library);
            IsSuspended = (active.Count > 0 || story != null) && File.Exists(Marker);
            if (IsSuspended)
            {
                active.Clear();
                story = null;
            }
            Story = story;
            IsModded = active.Count > 0 || story != null;
            _mounted = IsSuspended ? new List<string>() : Signature(library);
            if (IsModded) Mark(true);
            foreach (Mod mod in active)
            {
                Vfs.Owner = mod.Name;
                foreach (string folder in Catalog.FoldersOf(mod, library.RootOf(mod)))
                    InstallLayers.MountMod(Vfs, folder, Module, LeaveOut);
            }
            Vfs.Owner = null;
            if (!active.Any(mod => mod.Kind == ModKind.WholeGame)) InstallLayers.Mount(Vfs, root, Module, LeaveOut, GameDataLocator.Find, KnownArchives);
            foreach (Mod mod in active) SetLetters(mod.Name, mod.CodePage);
            Letters = SetLetters(null, library?.CodePage);
        }

        private CodePage SetLetters(string owner, int? chosen)
        {
            CodePage page = (chosen.HasValue ? CodePage.Find(chosen.Value) : null) ?? ModContents.LettersOf(Vfs, owner);
            Vfs.SetCodePage(owner, page);
            return page;
        }

        public DatVirtualFileSystem Vfs { get; } = new DatVirtualFileSystem();

        /// <summary>The module that is played, null for the game's own story. It has saves of its own.</summary>
        public string Story { get; }

        private string Module => Story ?? ModContents.MainModule;

        /// <summary>The stories that can be played with a list: those of the mods in it that are on, and those of the original
        /// unless a mod takes its place. The game's own is in front.</summary>
        public IReadOnlyList<string> StoriesOf(ModLibrary library)
        {
            var roots = new List<string>();
            foreach (Mod mod in library.Active) roots.AddRange(Catalog.FoldersOf(mod, library.RootOf(mod)));
            if (library.Active.All(mod => mod.Kind != ModKind.WholeGame)) roots.Add(_root);
            return roots.SelectMany(InstallLayers.ModulesOf).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(name => name.Equals(ModContents.MainModule, StringComparison.OrdinalIgnoreCase))
                .ThenBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The story a list asks for, null for the game's own and for one that nobody has any more.</summary>
        public string StoryOf(ModLibrary library)
            => library?.Story == null || library.Story.Equals(ModContents.MainModule, StringComparison.OrdinalIgnoreCase) ? null
                : StoriesOf(library).FirstOrDefault(name => name.Equals(library.Story, StringComparison.OrdinalIgnoreCase));

        /// <summary>The letters of the original's own texts.</summary>
        public CodePage Letters { get; }

        /// <summary>What the game knows of the mods.</summary>
        public ModCatalog Catalog { get; }

        /// <summary>The archives and folders that could not be read, and why.</summary>
        public IReadOnlyDictionary<string, Exception> Unreadable => _unreadable;

        /// <summary>The mods are left out, because the game did not start with them.</summary>
        public bool IsSuspended { get; private set; }

        /// <summary>Whether the game stands on at least one mod.</summary>
        public bool IsModded { get; }

        private string Marker => Path.Combine(_folder, StartingName);

        // What was ordered holds for the whole play session, whose scenes come and go.
#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void TakeSessionOrders()
        {
            bool isIsolated = UnityEditor.SessionState.GetBool(Saves.SaveSystem.ReadOnlySessionKey, false)
                || UnityEditor.SessionState.GetString(Saves.SaveSystem.FixtureProfileKey, "").Length > 0;
            if (isIsolated && UnityEditor.SessionState.GetString(FolderKey, "").Length == 0) UnityEditor.SessionState.SetString(FolderKey, NoFolder);
            Application.quitting += ForgetSessionOrders;
        }

        private static void ForgetSessionOrders()
        {
            Application.quitting -= ForgetSessionOrders;
            UnityEditor.SessionState.EraseString(FolderKey);
        }
#endif

        private static string FolderOfMods()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return null; // a page has no folders and forgets its uploads
#else
            string folder = Path.Combine(Application.persistentDataPath, "Mods");
#if UNITY_EDITOR
            string ordered = UnityEditor.SessionState.GetString(FolderKey, "");
            if (ordered.Length > 0) folder = ordered == NoFolder ? null : ordered;
#endif
            return folder;
#endif
        }

        /// <summary>The player's list as it is on the disk; null where there are no mods.</summary>
        public ModLibrary OpenLibrary() => _folder == null ? null : ModLibrary.Load(_folder, World.ArcanumSectorDemo.ReportUnreadable);

        /// <summary>Whether the game would stand on other mods if it began anew.</summary>
        public bool IsChanged(ModLibrary library) => !Signature(library).SequenceEqual(_mounted);

        /// <summary>The game has come to its title or into its world.</summary>
        public void Started()
        {
            if (IsModded) Mark(false);
        }

        /// <summary>The next start is made without the mods.</summary>
        public void Suspend() => _isFailed = true;

        /// <summary>The next start tries the mods again.</summary>
        public void Resume()
        {
            if (!IsSuspended) return;
            IsSuspended = false;
            Mark(false);
        }

        /// <summary>Throws when something is missing that no game starts without. The game does without a patch. The original
        /// passes over a bad <c>arcanum*.dat</c> as well (gamelib.c:1828) and refuses a module for a bad patch
        /// (gamelib.c:1866).</summary>
        public void Require()
        {
            foreach (string name in GameDataManifest.Required)
            {
                string path = GameDataLocator.Find(name);
                if (path != null && _unreadable.TryGetValue(path, out Exception error))
                    throw new InvalidDataException($"{name} cannot be read. {(error is DatFormatException ? "It is damaged or no archive of Arcanum." : error.Message)}", error);
            }
            if (ModContents.MissingFrom(Vfs) is string missing) throw new InvalidDataException($"{missing} is in none of the archives");
        }

        /// <summary>The world goes. Who leaves while it loads has had no failed start.</summary>
        public void Leave()
        {
            if (!_isFailed) Started();
        }

        private void LeaveOut(string path, Exception error)
        {
            _unreadable[path] = error;
            World.ArcanumSectorDemo.ReportUnreadable(path, error);
        }

        private List<string> Signature(ModLibrary library)
            => library == null ? new List<string>()
                : library.Active.Select(mod => $"{library.RootOf(mod)}|{mod.Kind}|{Catalog.VariantOf(mod)?.Name}|{mod.CodePage}").Append($"{library.CodePage}|{StoryOf(library)}").ToList();

        private void Mark(bool isStarting)
        {
            try
            {
                if (isStarting) File.WriteAllText(Marker, "");
                else File.Delete(Marker);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.LogWarning($"[Mods] a start with mods cannot be marked: {e.Message}");
            }
        }
    }
}
