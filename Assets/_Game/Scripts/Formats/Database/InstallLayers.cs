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
                bool isOfGame = name.StartsWith(GameArchives, StringComparison.OrdinalIgnoreCase) && name.EndsWith(Archive, StringComparison.OrdinalIgnoreCase)
                    && !name.Equals(module + Archive, StringComparison.OrdinalIgnoreCase); // a copy without folders has the module here
                if (isOfGame || name.Equals(ToolkitArchive, StringComparison.OrdinalIgnoreCase)) archives.TryAdd(name, path);
            }
            vfs.MountGameArchives(archives.Keys, name => archives[name], onUnreadable);
        }

        private static void MountFolder(DatVirtualFileSystem vfs, string folder, Action<string, Exception> onUnreadable)
        {
            if (folder == null) return;
            try { vfs.MountFolder(folder); }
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
