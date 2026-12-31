using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.Database
{
    /// <summary>
    /// Mounts archives and folders as a single virtual filesystem, the way the original engine layers its
    /// repositories: one list, searched from the top, and the first layer that has a path gives the file whole.
    ///
    /// <para><b>Order.</b> <see cref="Mount"/>, <see cref="MountFile"/> and <see cref="MountFolder"/> put a layer
    /// <b>under</b> what is there, so mount from the top down: the last mod, the module, the archives of the game. The
    /// original does the inverse, it adds each repository to the head of its list (tig <c>file.c:625</c>).
    /// <see cref="MountDirectory"/> puts a folder <b>over</b> everything.</para>
    ///
    /// Dispose to close all mounted archives. (Folders hold no handles.)
    /// </summary>
    public sealed class DatVirtualFileSystem : IDisposable
    {
        // An archive, or a folder. The files of a folder are listed when it is mounted, by their lower-case path, unless
        // it is a live one, which is looked into again at every read.
        private sealed class Layer
        {
            public DatArchive Archive;
            public string Root;
            public Dictionary<string, string> Files;
            public string Owner;
            public CodePage CodePage = CodePage.Western;
            public bool IsLive => Archive == null && Files == null;
        }

        private readonly List<Layer> _layers = new List<Layer>(); // the first is searched first
        private readonly List<DatArchive> _mounts = new List<DatArchive>();
        private readonly List<string> _looseRoots = new List<string>();

        private volatile Dictionary<DatFileEntry, byte[]> _resident;
        public int ResidentFileCount => _resident?.Count ?? 0;
        public int ResidentBytes { get; private set; }
        public long ResidentHits => System.Threading.Interlocked.Read(ref _residentHits);
        private long _residentHits;

        public int MountVersion { get; private set; }

        /// <summary>The archives, the one searched first in front.</summary>
        public IReadOnlyList<DatArchive> Mounts => _mounts;

        /// <summary>The folders whose files may come and go while the game runs.</summary>
        public IReadOnlyList<string> LooseRoots => _looseRoots;

        /// <summary>The mod whose layers are being mounted, null for the game itself.</summary>
        public string Owner { get; set; }

        /// <summary>Everything that is searched, the first on top, each with what tells it apart from another of the same
        /// name (a folder has nothing) and with its mod.</summary>
        public IEnumerable<(string Name, string Print, string Owner)> Parts
            => _layers.Select(layer => (Path.GetFileName((layer.Archive?.FilePath ?? layer.Root).TrimEnd('/', '\\')), layer.Archive?.Print, layer.Owner));

        /// <summary>Retail inserts the sorted game archives at the head of its search list.
        /// Module and custom overlays precede the numbered archives, with tig.dat last.
        /// Sort logical names before resolving them, since uploads can have arbitrary filenames.
        /// One that cannot be read is told to <paramref name="onUnreadable"/> and left out, or thrown without it.</summary>
        public int MountGameArchives(IEnumerable<string> names, Func<string, string> locate, Action<string, Exception> onUnreadable = null)
        {
            int before = _mounts.Count;
            foreach (string name in names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(ArchiveLayer)
                .ThenByDescending(n => ArchiveLayer(n) == 1 ? Path.GetFileName(n) : "", StringComparer.OrdinalIgnoreCase))
            {
                string path = locate(name);
                if (!string.IsNullOrEmpty(path)) TryMountFile(path, onUnreadable);
            }
            return _mounts.Count - before;
        }

        private static int ArchiveLayer(string name)
        {
            string file = Path.GetFileName(name);
            if (file.Equals("tig.dat", StringComparison.OrdinalIgnoreCase)) return 2;
            return file.StartsWith("arcanum", StringComparison.OrdinalIgnoreCase) && !file.Equals("Arcanum.dat", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

        /// <summary>Mounts an already-open archive (searched after existing archive mounts).</summary>
        public void Mount(DatArchive archive)
        {
            _mounts.Add(archive);
            _layers.Add(new Layer { Archive = archive, Owner = Owner });
            MountVersion++;
        }

        /// <summary>Opens and mounts an archive from disk.</summary>
        public DatArchive MountFile(string path)
        {
            var archive = DatArchive.Open(path);
            Mount(archive);
            return archive;
        }

        private void TryMountFile(string path, Action<string, Exception> onUnreadable)
        {
            try { MountFile(path); }
            catch (Exception e) when (onUnreadable != null && (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException || e is DatFormatException))
            {
                onUnreadable(path, e);
            }
        }

        private const int MaxPatches = 10; // GAMELIB_MAX_PATCH_COUNT

        /// <summary>Mounts a module's archive with its patches over it, <c>&lt;module&gt;.patch0</c> to
        /// <c>.patch9</c>, the last one on top (gamelib_mod_load, gamelib.c:1854-1875). They lie beside the
        /// archive, in whatever case; <paramref name="locate"/> finds one that does not (an upload). The archive itself
        /// may be missing: a mod often has a patch alone.</summary>
        public void MountModule(string path, Func<string, string> locate = null, Action<string, Exception> onUnreadable = null)
        {
            string folder = Path.GetDirectoryName(path), module = Path.GetFileNameWithoutExtension(path);
            var beside = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                foreach (string file in Directory.EnumerateFiles(folder)) beside[Path.GetFileName(file)] = file;
            for (int i = MaxPatches - 1; i >= 0; i--)
            {
                string name = $"{module}.PATCH{i}";
                string patch = beside.TryGetValue(name, out string found) ? found : locate?.Invoke("modules/" + name);
                if (!string.IsNullOrEmpty(patch)) TryMountFile(patch, onUnreadable);
            }
            if (beside.TryGetValue(Path.GetFileName(path), out string archive)) TryMountFile(archive, onUnreadable);
        }

        /// <summary>
        /// Puts a folder over everything that is mounted: a file at <c>&lt;root&gt;/&lt;virtualPath&gt;</c> shadows
        /// that path everywhere else, also one that appears later. A later one lies over an earlier one.
        /// </summary>
        public void MountDirectory(string root)
        {
            if (string.IsNullOrEmpty(root)) throw new ArgumentNullException(nameof(root));
            _looseRoots.Insert(0, root);
            _layers.Insert(0, new Layer { Root = root });
            MountVersion++;
        }

        /// <summary>Puts a folder under what is mounted. Its files are listed now and found in any case of letters.
        /// One whose files come and go is asked for each file anew (<paramref name="isLive"/>).</summary>
        /// <param name="isListed">Whether a file by its lower-case path belongs to the game; all do without it.</param>
        public void MountFolder(string root, bool isLive = false, Func<string, bool> isListed = null)
        {
            if (string.IsNullOrEmpty(root)) throw new ArgumentNullException(nameof(root));
            if (isLive) _looseRoots.Add(root);
            _layers.Add(new Layer { Root = root, Files = isLive ? null : FilesOf(root, isListed), Owner = Owner });
            MountVersion++;
        }

        private static Dictionary<string, string> FilesOf(string root, Func<string, bool> isListed = null)
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string path = DatFileEntry.Normalize(file.Substring(root.Length));
                if (isListed == null || isListed(path)) files[path] = file;
            }
            return files;
        }

        // The layer that gives a file: an entry of its archive, or a file on the disk.
        private Layer Find(string virtualPath, out DatFileEntry entry, out string file)
        {
            string normalized = DatFileEntry.Normalize(virtualPath);
            foreach (Layer layer in _layers)
            {
                entry = null;
                file = null;
                if (layer.Archive != null ? layer.Archive.TryGetNormalizedEntry(normalized, out entry)
                    : layer.IsLive ? TryLive(layer.Root, normalized, out file) : layer.Files.TryGetValue(normalized, out file)) return layer;
            }

            entry = null;
            file = null;
            return null;
        }

        /// <summary>A file of words, in the letters of whoever brings it.</summary>
        public string ReadText(string virtualPath) => CodePageOf(virtualPath).Decode(ReadAllBytes(virtualPath));

        /// <summary>The code page of the layer that gives a file.</summary>
        public CodePage CodePageOf(string virtualPath) => Find(virtualPath, out _, out _)?.CodePage ?? CodePage.Western;

        /// <summary>Says in which letters the texts of a mod are written, or those of the game itself (null).</summary>
        public void SetCodePage(string owner, CodePage page)
        {
            foreach (Layer layer in _layers)
                if (layer.Owner == owner) layer.CodePage = page;
        }

        /// <summary>Some of the messages and talks a mod brings, or the game itself (null), to tell their letters by.</summary>
        public IEnumerable<byte[]> SampleTexts(string owner, int count)
        {
            foreach (string folder in new[] { "mes/", "dlg/" })
                foreach (Layer layer in _layers.Where(layer => layer.Owner == owner))
                    foreach (string path in PathsOf(layer, folder).Take(count))
                        yield return layer.Archive != null ? layer.Archive.ReadAllBytes(path) : File.ReadAllBytes(layer.Files != null ? layer.Files[path] : Path.Combine(layer.Root, path));
        }

        /// <summary>The mod that gives a file; null for the game itself and for a file nobody has.</summary>
        public string OwnerOf(string virtualPath) => Find(virtualPath, out _, out _)?.Owner;

        private static bool TryLive(string root, string normalized, out string file)
        {
            file = Path.Combine(root, normalized.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(file);
        }

        public bool Exists(string virtualPath)
        {
            // Any layer will do. The live folders are asked last, for they ask the disk, and a miss is never kept.
            string normalized = DatFileEntry.Normalize(virtualPath);
            foreach (Layer layer in _layers)
                if (layer.Archive != null ? layer.Archive.TryGetNormalizedEntry(normalized, out _) : layer.Files?.ContainsKey(normalized) == true) return true;
            foreach (string root in _looseRoots)
                if (TryLive(root, normalized, out _)) return true;
            return false;
        }

        /// <summary>The file on the disk that <paramref name="virtualPath"/> is, or null when it lies in an archive or
        /// nowhere.</summary>
        public string FileOnDisk(string virtualPath) => Find(virtualPath, out _, out string file) != null ? file : null;

        /// <summary>Every virtual path under <paramref name="prefix"/> in all layers, each once.
        /// Recursive prefix match (not the engine's single-level glob), which is what our consumers want.</summary>
        public IEnumerable<string> EnumerateFiles(string prefix)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Layer layer in _layers)
                foreach (string path in PathsOf(layer, DatFileEntry.Normalize(prefix)))
                    if (seen.Add(path)) yield return path;
        }

        /// <summary>The files under <paramref name="prefix"/> that are known by their number, as prototypes, scripts and
        /// dialogs are: two files of one number are the same thing, whatever else their names say. The upper layer
        /// gives it, and within a layer the last name, as in the original (idxtable.c:207).</summary>
        public Dictionary<int, string> FilesByNumber(string prefix, string extension, Func<string, int> numberOf)
        {
            var files = new Dictionary<int, string>();
            foreach (Layer layer in _layers)
            {
                var own = new Dictionary<int, string>();
                foreach (string path in PathsOf(layer, DatFileEntry.Normalize(prefix)))
                {
                    if (!path.EndsWith(extension, StringComparison.Ordinal)) continue;
                    int number = numberOf(path.Substring(path.LastIndexOf('/') + 1));
                    if (number <= 0 || files.ContainsKey(number)) continue;
                    if (!own.TryGetValue(number, out string other) || string.CompareOrdinal(path, other) > 0) own[number] = path;
                }
                foreach (KeyValuePair<int, string> file in own) files.Add(file.Key, file.Value);
            }
            return files;
        }

        private static IEnumerable<string> PathsOf(Layer layer, string normalizedPrefix)
        {
            IEnumerable<string> paths = layer.Archive != null ? layer.Archive.Entries.Where(entry => !entry.IsDirectory).Select(entry => entry.Path)
                : layer.Files != null ? layer.Files.Keys
                : Directory.Exists(layer.Root) ? FilesOf(layer.Root).Keys : Enumerable.Empty<string>();
            return paths.Where(path => path.StartsWith(normalizedPrefix, StringComparison.Ordinal));
        }

        /// <summary>Capture immutable archive input for background preparation. The closure
        /// never touches the VFS or stream after dispatch, including on early shutdown.</summary>
        public Func<byte[]> ResidentReader(string virtualPath)
        {
            var resident = _resident;
            if (resident == null || Find(virtualPath, out DatFileEntry entry, out _) == null || entry == null
                || !resident.TryGetValue(entry, out byte[] stored)) return null;
            return () =>
            {
                System.Threading.Interlocked.Increment(ref _residentHits);
                return DatArchive.Expand(entry, stored, shared: true);
            };
        }

        public byte[] ReadAllBytes(string virtualPath)
        {
            Layer layer = Find(virtualPath, out DatFileEntry entry, out string file);
            if (layer == null)
                throw new FileNotFoundException($"'{virtualPath}' not present in any mounted archive or loose directory");
            if (file != null) return File.ReadAllBytes(file);
            var resident = _resident;
            if (resident != null && resident.TryGetValue(entry, out byte[] stored))
            {
                System.Threading.Interlocked.Increment(ref _residentHits);
                return DatArchive.Expand(entry, stored, shared: true);
            }
            return layer.Archive.ReadAllBytes(entry);
        }

        /// <summary>A file to be read bit by bit: a loose one from the disk, so that a film of forty megabytes does not
        /// have to be held, and one of an archive from the memory. The caller closes it.</summary>
        public Stream OpenRead(string virtualPath)
            => FileOnDisk(virtualPath) is string file ? File.OpenRead(file) : new MemoryStream(ReadAllBytes(virtualPath), false);

        /// <summary>Warm selected archive payloads in file order after mounting. Readers see
        /// one complete snapshot. A live folder is always asked first, even after warming.</summary>
        public void Preload(Func<string, bool> include, int byteLimit)
        {
            if (byteLimit < 0) throw new ArgumentOutOfRangeException(nameof(byteLimit));
            var next = new Dictionary<DatFileEntry, byte[]>();
            int used = 0;
            foreach (DatArchive archive in _mounts)
            {
                var files = new List<DatFileEntry>();
                foreach (DatFileEntry entry in archive.Entries)
                {
                    if (entry.IsDirectory || entry.CompressedSize <= 0 || !include(entry.Path)) continue;
                    if (GivesListed(entry)) files.Add(entry);
                }

                files.Sort((a, b) => a.DataOffset.CompareTo(b.DataOffset));
                foreach (DatFileEntry entry in files)
                {
                    if (entry.CompressedSize > byteLimit - used) continue;
                    next.Add(entry, archive.ReadStored(entry));
                    used += entry.CompressedSize;
                }
            }

            ResidentBytes = used;
            _resident = next;
        }

        // Whether this entry is the one that is read, live folders aside.
        private bool GivesListed(DatFileEntry wanted)
        {
            foreach (Layer layer in _layers)
            {
                if (layer.Files?.ContainsKey(wanted.Path) == true) return false;
                if (layer.Archive != null && layer.Archive.TryGetNormalizedEntry(wanted.Path, out DatFileEntry entry)) return entry == wanted;
            }
            return false;
        }

        public void Dispose()
        {
            foreach (var mount in _mounts) mount.Dispose();
            _resident = null;
            ResidentBytes = 0;
            _mounts.Clear();
            _looseRoots.Clear();
            _layers.Clear();
            MountVersion++;
        }
    }
}
