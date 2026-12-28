using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Arcanum.Formats.Database
{
    /// <summary>
    /// Mounts several <see cref="DatArchive"/>s — and optionally loose-file directories — as a single virtual
    /// filesystem, the way the original engine layers its repositories.
    ///
    /// <para><b>Precedence.</b> Loose-file directories (mods / patches) override the archives. Among archives the
    /// <b>first</b> mounted wins (search is front-to-back), so mount the highest-priority archive first (e.g. a
    /// module dat before <c>arcanum2.dat</c>). NOTE: this is the <i>inverse</i> of the original engine, which adds
    /// each repository to the head of its list so the <i>last</i>-added wins (tig <c>file.c:625</c>); callers here
    /// compensate by mounting in priority order. Loose files always override archives, matching the engine's
    /// loose-file overlay (tig <c>file.c:1784</c>) — the mechanism mods/patches use.</para>
    ///
    /// Dispose to close all mounted archives. (Loose directories hold no handles.)
    /// </summary>
    public sealed class DatVirtualFileSystem : IDisposable
    {
        private readonly List<DatArchive> _mounts = new List<DatArchive>();
        private readonly List<string> _looseRoots = new List<string>();

        private volatile Dictionary<DatFileEntry, byte[]> _resident;
        public int ResidentFileCount => _resident?.Count ?? 0;
        public int ResidentBytes { get; private set; }
        public long ResidentHits => System.Threading.Interlocked.Read(ref _residentHits);
        private long _residentHits;

        public int MountVersion { get; private set; }

        public IReadOnlyList<DatArchive> Mounts => _mounts;

        /// <summary>Loose-file directory roots that overlay the archives (later-added wins).</summary>
        public IReadOnlyList<string> LooseRoots => _looseRoots;

        /// <summary>Retail inserts the sorted game archives at the head of its search list.
        /// Module and custom overlays precede the numbered archives, with tig.dat last.
        /// Sort logical names before resolving them, since uploads can have arbitrary filenames.</summary>
        public int MountGameArchives(IEnumerable<string> names, Func<string, string> locate)
        {
            int before = _mounts.Count;
            foreach (string name in names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(ArchiveLayer)
                .ThenByDescending(n => ArchiveLayer(n) == 1 ? Path.GetFileName(n) : "", StringComparer.OrdinalIgnoreCase))
            {
                string path = locate(name);
                if (!string.IsNullOrEmpty(path)) MountFile(path);
            }
            return _mounts.Count - before;
        }

        private static int ArchiveLayer(string name)
        {
            string file = Path.GetFileName(name);
            if (file.Equals("tig.dat", StringComparison.OrdinalIgnoreCase)) return 2;
            return file.StartsWith("arcanum", StringComparison.OrdinalIgnoreCase) && file.Length > 7 && char.IsDigit(file[7]) ? 1 : 0;
        }

        /// <summary>Mounts an already-open archive (searched after existing archive mounts).</summary>
        public void Mount(DatArchive archive)
        {
            _mounts.Add(archive);
            MountVersion++;
        }

        /// <summary>Opens and mounts an archive from disk.</summary>
        public DatArchive MountFile(string path)
        {
            var archive = DatArchive.Open(path);
            Mount(archive);
            return archive;
        }

        private const int MaxPatches = 10; // GAMELIB_MAX_PATCH_COUNT

        /// <summary>Mounts a module's archive with its patches over it, <c>&lt;module&gt;.patch0</c> to
        /// <c>.patch9</c>, the last one on top (gamelib_mod_load, gamelib.c:1854-1875). They lie beside the
        /// archive, in whatever case; <paramref name="locate"/> finds one that does not (an upload).</summary>
        public void MountModule(string path, Func<string, string> locate = null)
        {
            string folder = Path.GetDirectoryName(path), module = Path.GetFileNameWithoutExtension(path);
            var beside = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                foreach (string file in Directory.EnumerateFiles(folder)) beside[Path.GetFileName(file)] = file;
            for (int i = MaxPatches - 1; i >= 0; i--)
            {
                string name = $"{module}.PATCH{i}";
                string patch = beside.TryGetValue(name, out string found) ? found : locate?.Invoke("modules/" + name);
                if (!string.IsNullOrEmpty(patch)) MountFile(patch);
            }
            MountFile(path);
        }

        /// <summary>
        /// Adds a loose-file directory whose contents override the archives: a file at
        /// <c>&lt;root&gt;/&lt;virtualPath&gt;</c> shadows that same path in any mounted archive. This is the
        /// modding / patch overlay. Later-added roots take precedence over earlier ones.
        /// </summary>
        public void MountDirectory(string root)
        {
            if (string.IsNullOrEmpty(root)) throw new ArgumentNullException(nameof(root));
            _looseRoots.Add(root);
            MountVersion++;
        }

        /// <summary>
        /// Locates a path in the mounted <b>archives</b>. Does NOT see loose-file overlays — use
        /// <see cref="Exists"/> / <see cref="ReadAllBytes"/> for the full, overlay-aware view.
        /// </summary>
        public bool TryGetEntry(string virtualPath, out DatArchive archive, out DatFileEntry entry)
        {
            string normalized = DatFileEntry.Normalize(virtualPath);
            foreach (var mount in _mounts)
            {
                if (mount.TryGetNormalizedEntry(normalized, out entry))
                {
                    archive = mount;
                    return true;
                }
            }

            archive = null;
            entry = null;
            return false;
        }

        public bool Exists(string virtualPath)
        {
            // Existence is a union. An archive hit is conclusive even if a loose file
            // shadows it. Reads still resolve overlays first. Never memoize loose misses.
            return TryGetEntry(virtualPath, out _, out _) || TryLooseFile(virtualPath, out _);
        }

        /// <summary>Every virtual path under <paramref name="prefix"/> across loose roots + all mounts (deduped).
        /// Recursive prefix match (not the engine's single-level glob), which is what our consumers want.</summary>
        public IEnumerable<string> EnumerateFiles(string prefix)
        {
            string norm = DatFileEntry.Normalize(prefix);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (string root in _looseRoots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    string rel = DatFileEntry.Normalize(file.Substring(root.Length));
                    if (rel.StartsWith(norm, StringComparison.Ordinal) && seen.Add(rel))
                        yield return rel;
                }
            }

            foreach (var mount in _mounts)
                foreach (var entry in mount.Entries)
                    if (entry.Path.StartsWith(norm, StringComparison.Ordinal) && seen.Add(entry.Path))
                        yield return entry.Path;
        }

        /// <summary>Capture immutable archive input for background preparation. The closure
        /// never touches the VFS or stream after dispatch, including on early shutdown.</summary>
        public Func<byte[]> ResidentReader(string virtualPath)
        {
            var resident = _resident;
            if (resident == null || !TryGetEntry(virtualPath, out _, out var entry)
                || !resident.TryGetValue(entry, out byte[] stored) || TryLooseFile(virtualPath, out _)) return null;
            return () =>
            {
                System.Threading.Interlocked.Increment(ref _residentHits);
                return DatArchive.Expand(entry, stored, shared: true);
            };
        }

        public byte[] ReadAllBytes(string virtualPath)
        {
            if (TryLooseFile(virtualPath, out string loosePath))
                return File.ReadAllBytes(loosePath);
            if (!TryGetEntry(virtualPath, out var archive, out var entry))
                throw new FileNotFoundException($"'{virtualPath}' not present in any mounted archive or loose directory");
            var resident = _resident;
            if (resident != null && resident.TryGetValue(entry, out byte[] stored))
            {
                System.Threading.Interlocked.Increment(ref _residentHits);
                return DatArchive.Expand(entry, stored, shared: true);
            }
            return archive.ReadAllBytes(entry);
        }

        /// <summary>A file to be read bit by bit: a loose one from the disk, so that a film of forty megabytes does not
        /// have to be held, and one of an archive from the memory. The caller closes it.</summary>
        public Stream OpenRead(string virtualPath)
            => TryLooseFile(virtualPath, out string loosePath) ? File.OpenRead(loosePath) : new MemoryStream(ReadAllBytes(virtualPath), false);

        /// <summary>Warm selected archive payloads in file order after mounting. Readers see
        /// one complete snapshot. A loose override is always checked first, even after warming.</summary>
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
                    if (TryGetEntry(entry.Path, out _, out var winner) && winner == entry) files.Add(entry);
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

        // Resolves a virtual path against the loose roots, later-added winning (so it overrides earlier roots).
        private bool TryLooseFile(string virtualPath, out string fullPath)
        {
            string norm = DatFileEntry.Normalize(virtualPath);
            for (int i = _looseRoots.Count - 1; i >= 0; i--)
            {
                string candidate = Path.Combine(_looseRoots[i], norm.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                {
                    fullPath = candidate;
                    return true;
                }
            }

            fullPath = null;
            return false;
        }

        public void Dispose()
        {
            foreach (var mount in _mounts) mount.Dispose();
            _resident = null;
            ResidentBytes = 0;
            _mounts.Clear();
            _looseRoots.Clear();
            MountVersion++;
        }
    }
}
