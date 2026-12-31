using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Arcanum.Formats.Database
{
    /// <summary>
    /// Mounts an installation of the original, or a folder laid out like one, as a mod is. From the top, as the original
    /// searches it: the folder of the module, the patches of the module from the last to the first, its archive, the folder
    /// <c>data</c>, the archives <c>arcanum*.dat</c> from the last name to the first, <c>tig.dat</c>
    /// (gamelib.c:1825-1891, each repository goes to the head of the list).
    /// </summary>
    public static class InstallLayers
    {
        private const string GameArchives = "arcanum", Archive = ".dat", ToolkitArchive = "tig.dat";

        // What lies in the archives, and so in "data" and in the folder of a module.
        private static readonly HashSet<string> LooseFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "art", "dlg", "maps", "mes", "movies", "oemes", "players", "portrait", "proto", "rules", "scr", "semes", "slide", "sound",
            "terrain", "townmap", "worldmap",
        };

        /// <summary>Whether files of the game lie in a folder of this name.</summary>
        public static bool IsLooseFolder(string name) => LooseFolders.Contains(name);

        /// <summary>The names of the modules in an installation or a mod, as the original lists them: every archive in
        /// <c>modules</c> and every folder there that has files of the game (gamelib.c:569). A module that is given away alone
        /// is an archive without that folder.</summary>
        public static IReadOnlyList<string> ModulesOf(string root)
        {
            string modules = Find(root, "modules", isFolder: true);
            IEnumerable<string> names = Entries(modules ?? root, isFolder: false).Select(Path.GetFileName)
                .Where(name => name.EndsWith(Archive, StringComparison.OrdinalIgnoreCase) && (modules != null || !IsOfGame(name)))
                .Select(Path.GetFileNameWithoutExtension);
            if (modules != null)
                names = names.Concat(Entries(modules, isFolder: true).Where(folder => Entries(folder, isFolder: true).Any(inside => Path.GetFileName(inside).Equals("maps", StringComparison.OrdinalIgnoreCase))).Select(Path.GetFileName));
            return names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // "arcanum1.dat" and "tig.dat", not the module "Arcanum.dat".
        private static bool IsOfGame(string name)
            => name.Equals(ToolkitArchive, StringComparison.OrdinalIgnoreCase) || name.StartsWith(GameArchives, StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(Archive, StringComparison.OrdinalIgnoreCase) && name.Length > GameArchives.Length + Archive.Length;

        /// <summary>Puts a mod under what is mounted. It is laid out like an installation, or has the inside of <c>data</c>
        /// or of <c>modules</c> alone.</summary>
        public static void MountMod(DatVirtualFileSystem vfs, string root, string module, Action<string, Exception> onUnreadable)
        {
            if (Entries(root, isFolder: true).Any(path => IsLooseFolder(Path.GetFileName(path))))
                MountFolder(vfs, root, onUnreadable, path => IsLooseFolder(path.Substring(0, Math.Max(0, path.IndexOf('/')))));
            if (Find(root, "modules", isFolder: true) == null) vfs.MountModule(Path.Combine(root, module + Archive), null, onUnreadable);
            Mount(vfs, root, module, onUnreadable);
        }

        /// <summary>Puts what lies in <paramref name="root"/> under what is mounted.</summary>
        /// <param name="module">The name of the module that is played.</param>
        /// <param name="onUnreadable">Told of an archive or a folder that is left out: its path and what is wrong.</param>
        /// <param name="locate">Finds a file that lies elsewhere by its place in an installation, such as an upload.</param>
        /// <param name="known">Archives of the game to ask <paramref name="locate"/> for.</param>
        public static void Mount(DatVirtualFileSystem vfs, string root, string module, Action<string, Exception> onUnreadable,
            Func<string, string> locate = null, IEnumerable<string> known = null)
        {
            string modules = Find(root, "modules", isFolder: true);
            string modulePath = locate?.Invoke($"modules/{module}{Archive}") ?? (modules != null ? Path.Combine(modules, module + Archive) : null);
            if (modulePath != null)
            {
                MountFolder(vfs, Find(Path.GetDirectoryName(modulePath), module, isFolder: true), onUnreadable);
                vfs.MountModule(modulePath, locate, onUnreadable);
            }

            MountFolder(vfs, Find(root, "data", isFolder: true), onUnreadable);

            var archives = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in known ?? Enumerable.Empty<string>())
                if (locate?.Invoke(name) is string path) archives[name] = path;
            foreach (string path in Entries(root, isFolder: false))
            {
                string name = Path.GetFileName(path);
                if (IsOfGame(name)) archives.TryAdd(name, path); // a copy without folders has the module here as well
            }
            vfs.MountGameArchives(archives.Keys, name => archives[name], onUnreadable);
        }

        private static void MountFolder(DatVirtualFileSystem vfs, string folder, Action<string, Exception> onUnreadable, Func<string, bool> isListed = null)
        {
            if (folder == null) return;
            try { vfs.MountFolder(folder, isListed: isListed); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { onUnreadable(folder, e); }
        }

        // Mods are made on Windows, where the case of a name means nothing.
        private static string Find(string folder, string name, bool isFolder)
            => Entries(folder, isFolder).FirstOrDefault(path => Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase));

        private static string[] Entries(string folder, bool isFolder)
        {
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return Array.Empty<string>();
                return isFolder ? Directory.GetDirectories(folder) : Directory.GetFiles(folder);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return Array.Empty<string>(); // Android may open a file and not list its folder
            }
        }
    }
}
