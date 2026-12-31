using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.Dialog
{
    /// <summary>
    /// Resolves a dialog number (from an NPC's <c>OBJ_F_SCRIPTS</c>) to its <c>.dlg</c> file in the VFS.
    /// The engine builds the name from the number; the files are <c>dlg/&lt;5-digit num&gt;&lt;name&gt;.dlg</c>,
    /// so a number-prefix match finds the file without needing the script-name table.
    /// </summary>
    public static class DialogLocator
    {
        // dialog_load keeps ten files. A mounted module owns its cache for the lifetime of the VFS.
        private const int Capacity = 10;
        private static readonly ConditionalWeakTable<DatVirtualFileSystem, Cache> Caches = new ConditionalWeakTable<DatVirtualFileSystem, Cache>();

        private sealed class Cache
        {
            internal int Version;
            internal Dictionary<int, string> Files; // by the number of the dialog
            internal readonly List<(int Number, DialogScript Script)> Recent = new List<(int, DialogScript)>(Capacity);
        }

        /// <summary>Loads and parses the dialog for a number (e.g. 19 → <c>dlg/00019*.dlg</c>), or null if absent.
        /// Its words are those of <paramref name="language"/>, which stays the same for a VFS.</summary>
        public static DialogScript Load(DatVirtualFileSystem vfs, int dialogNum, TextLanguage language = null)
        {
            if (vfs == null || dialogNum <= 0) return null;
            Cache cache = CacheOf(vfs);
            for (int i = 0; i < cache.Recent.Count; i++)
            {
                var hit = cache.Recent[i];
                if (hit.Number != dialogNum) continue;
                cache.Recent.RemoveAt(i);
                cache.Recent.Add(hit);
                return hit.Script;
            }

            string path = FindPath(vfs, dialogNum);
            if (path == null) return null;
            DialogScript script = RetailDialogCorrections.Read(dialogNum, vfs.ReadText(path));
            if (script.LineNumbers.Count == 0) return null;
            script.Number = dialogNum;
            language?.Apply(dialogNum, script);
            if (cache.Recent.Count == Capacity) cache.Recent.RemoveAt(0);
            cache.Recent.Add((dialogNum, script));
            return script;
        }

        /// <summary>The <c>.dlg</c> path whose filename begins with the 5-digit dialog number, or null.</summary>
        public static string FindPath(DatVirtualFileSystem vfs, int dialogNum)
        {
            if (vfs == null || dialogNum <= 0) return null;
            Cache cache = CacheOf(vfs);
            cache.Files ??= vfs.FilesByNumber("dlg/", ".dlg", Script.ScriptDatabase.NumberOf);
            return cache.Files.TryGetValue(dialogNum, out string path) ? path : null;
        }

        private static Cache CacheOf(DatVirtualFileSystem vfs)
        {
            Cache cache = Caches.GetOrCreateValue(vfs);
            if (cache.Version == vfs.MountVersion) return cache;
            cache.Recent.Clear();
            cache.Files = null;
            cache.Version = vfs.MountVersion;
            return cache;
        }
    }
}
