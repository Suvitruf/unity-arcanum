using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Arcanum.Formats.Database;

namespace Arcanum.Runtime.Mods
{
    /// <summary>
    /// What the player chose to add: a folder or a .zip. Authors pack a mod in many ways, laid out like the game, the inside
    /// of <c>data</c> alone, a folder or two deeper, several parts side by side. The parts are found by what lies in them.
    /// </summary>
    public sealed class ModSource
    {
        private const int MaxFiles = 200000, MaxDepth = 16; // the home folder of a player is no mod
        private const int CopyBuffer = 1 << 20;

        private static readonly string[] Programs = { ".exe", ".dll", ".bat", ".cmd", ".com", ".msi", ".asi", ".vbs", ".ps1", ".sh", ".lnk" };
        private static readonly string[] PlainNames = { "data", "modules", "arcanum", "files", "inst" };
        private static readonly Regex GameArchive = new Regex(@"^(arcanum(?!\.dat$).*|tig)\.dat$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ModulePatch = new Regex(@"^arcanum\.patch\d$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Readable = new Regex(@"\.(txt|md|rtf)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>One mod in it.</summary>
        public sealed class Part
        {
            /// <summary>Its folder inside the source, empty for the source itself.</summary>
            public string Place;

            public string Name;

            /// <summary>The files that belong to it, from the source on, with their size.</summary>
            public readonly List<(string Path, long Size)> Files = new List<(string, long)>();

            public long Size => Files.Sum(file => file.Size);
        }

        /// <summary>How far the copying is, read by another thread.</summary>
        public sealed class Progress
        {
            public long Done, Total;
        }

        public string Path { get; private set; }
        public bool IsZip { get; private set; }
        public IReadOnlyList<Part> Parts { get; private set; } = Array.Empty<Part>();

        /// <summary>The folders beside the parts that the game has no use for.</summary>
        public IReadOnlyList<string> LeftOut { get; private set; } = Array.Empty<string>();

        private const string TooMuch = "Too many files lie here. Choose the folder of the mod itself.";
        private const string NoGame = "No files of Arcanum were found here. An installer (.exe) has to be unpacked first.";
        private const string NoAccess = "Cannot be read: %1";
        private const string NoFolder = "only a folder or a .zip can be added";

        /// <summary>Why nothing can be added, in words for the player, with <see cref="Reason"/> in the place <c>%1</c>.</summary>
        public string Problem { get; private set; }

        public string Reason { get; private set; }

        /// <param name="catalog">Tells of folders that belong to a known mod and that nothing else shows.</param>
        public static ModSource Look(string path, ModCatalog catalog, CancellationToken cancel)
        {
            var source = new ModSource
            {
                Path = path,
                IsZip = !Directory.Exists(path),
            };
            try
            {
                List<(string Path, long Size)> files = source.IsZip ? FilesOfZip(path) : FilesOfFolder(path, cancel);
                if (files.Count >= MaxFiles) source.Problem = TooMuch;
                else source.FindParts(files, catalog);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            {
                source.Problem = NoAccess;
                source.Reason = e.Message;
            }
            if (source.Problem == null && source.Parts.Count == 0) source.Problem = NoGame;
            return source;
        }

        private void FindParts(List<(string Path, long Size)> files, ModCatalog catalog)
        {
            var places = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach ((string path, long _) in files)
                if (PlaceOf(path.Split('/')) is string place) places.Add(place);
            if (places.Count == 0) // a module alone is an archive of any name
                foreach ((string path, long _) in files)
                    if (path.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)) places.Add(FolderOf(path));

            // What lies inside a part is a matter of that part: GPS_SYSTEM/RusLang of Multiverse Edition.
            List<string> tops = places.Where(place => !places.Any(other => other.Length < place.Length && IsInside(place, other)))
                .OrderBy(place => place, StringComparer.OrdinalIgnoreCase).ToList();
            string name = NameOf(Path);
            var parts = new List<Part>();
            foreach (string top in tops)
            {
                var part = new Part
                {
                    Place = top,
                    Name = tops.Count == 1 || top.Length == 0 ? name : NameOf(top),
                };
                List<(string Path, long Size)> inside = files.Where(file => IsInside(file.Path, top)).ToList();
                string[] known = catalog.Fitting(inside.Select(file => Inside(file.Path, top)))
                    .SelectMany(one => one.Variants).SelectMany(variant => variant.Folders).ToArray();
                part.Files.AddRange(inside.Where(file => IsUsed(Inside(file.Path, top), known)));
                if (part.Files.Count > 0) parts.Add(part);
            }

            Parts = parts;
            var used = new HashSet<string>(parts.SelectMany(part => part.Files).Select(file => TopOf(file.Path)));
            LeftOut = files.Select(file => TopOf(file.Path)).Where(top => top != null && !used.Contains(top)).Distinct().ToList();
        }

        // The folder that a file shows to be the root of a mod: the outermost one that has something in its place.
        private static string PlaceOf(string[] path)
        {
            for (int i = 0; i < path.Length; i++)
            {
                bool isFile = i == path.Length - 1;
                string name = path[i];
                bool isInPlace = isFile ? GameArchive.IsMatch(name) || ModulePatch.IsMatch(name)
                    : InstallLayers.IsLooseFolder(name)
                    || name.Equals("data", StringComparison.OrdinalIgnoreCase) && i + 2 < path.Length && InstallLayers.IsLooseFolder(path[i + 1])
                    || name.Equals("modules", StringComparison.OrdinalIgnoreCase) && IsOfModule(path, i + 1);
                if (isInPlace) return string.Join("/", path, 0, i);
            }
            return null;
        }

        private static bool IsOfModule(string[] path, int at)
            => at == path.Length - 1 ? path[at].EndsWith(".dat", StringComparison.OrdinalIgnoreCase) || ModulePatch.IsMatch(path[at])
                : at + 2 < path.Length && InstallLayers.IsLooseFolder(path[at + 1]);

        // Programs are never taken along: the game has no use for them.
        private static bool IsUsed(string path, string[] knownFolders)
        {
            if (Programs.Any(ending => path.EndsWith(ending, StringComparison.OrdinalIgnoreCase))) return false;
            string known = knownFolders.FirstOrDefault(folder => IsInside(path, folder));
            if (known != null) return IsUsed(Inside(path, known), Array.Empty<string>());
            string top = TopOf(path);
            if (top == null) return path.EndsWith(".dat", StringComparison.OrdinalIgnoreCase) || ModulePatch.IsMatch(path) || Readable.IsMatch(path);
            return InstallLayers.IsLooseFolder(top) || top.Equals("data", StringComparison.OrdinalIgnoreCase) || top.Equals("modules", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Copies a part into <paramref name="folder"/>, whole or not at all.</summary>
        public void Copy(Part part, string folder, Progress progress, CancellationToken cancel)
        {
            string parent = System.IO.Path.GetDirectoryName(folder);
            string making = System.IO.Path.Combine(parent, ModLibrary.HiddenMark + System.IO.Path.GetFileName(folder));
            if (Directory.Exists(making)) Directory.Delete(making, recursive: true); // left by a copying that was cut off
            Directory.CreateDirectory(making);
            try
            {
                using ZipArchive zip = IsZip ? ZipFile.OpenRead(Path) : null;
                Dictionary<string, ZipArchiveEntry> entries = zip?.Entries.GroupBy(entry => entry.FullName.Replace('\\', '/')).ToDictionary(same => same.Key, same => same.Last());
                var buffer = new byte[CopyBuffer];
                foreach ((string path, long _) in part.Files)
                {
                    string target = TargetOf(making, Inside(path, part.Place));
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target));
                    using Stream from = zip != null ? entries[path].Open() : File.OpenRead(System.IO.Path.Combine(Path, path));
                    using var to = new FileStream(target, FileMode.Create, FileAccess.Write);
                    for (int read = from.Read(buffer, 0, buffer.Length); read > 0; read = from.Read(buffer, 0, buffer.Length))
                    {
                        cancel.ThrowIfCancellationRequested();
                        to.Write(buffer, 0, read);
                        Interlocked.Add(ref progress.Done, read);
                    }
                }
                Directory.Move(making, folder);
            }
            catch
            {
                Directory.Delete(making, recursive: true);
                throw;
            }
        }

        // A name in a .zip may point out of the folder it is unpacked to.
        private static string TargetOf(string folder, string inside)
        {
            string root = System.IO.Path.GetFullPath(folder) + System.IO.Path.DirectorySeparatorChar;
            string target = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, inside));
            if (!target.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException($"'{inside}' leads out of the folder of the mod");
            return target;
        }

        private static List<(string, long)> FilesOfZip(string path)
        {
            if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(NoFolder);
            using ZipArchive zip = ZipFile.OpenRead(path);
            return zip.Entries.Where(entry => entry.Name.Length > 0).Select(entry => (entry.FullName.Replace('\\', '/'), entry.Length)).ToList();
        }

        private static List<(string, long)> FilesOfFolder(string root, CancellationToken cancel)
        {
            var files = new List<(string, long)>();
            void Walk(DirectoryInfo folder, string place, int depth)
            {
                cancel.ThrowIfCancellationRequested();
                foreach (FileSystemInfo entry in folder.EnumerateFileSystemInfos())
                {
                    if (files.Count >= MaxFiles) return;
                    if (entry.Name.StartsWith(ModLibrary.HiddenMark, StringComparison.Ordinal) || (entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (entry is FileInfo file) files.Add((place + file.Name, file.Length));
                    else if (depth < MaxDepth) Walk((DirectoryInfo)entry, place + entry.Name + "/", depth + 1);
                }
            }
            Walk(new DirectoryInfo(root), "", 0);
            return files;
        }

        // "UAP/Arcanum/data" is called UAP.
        private static string NameOf(string path)
        {
            string[] names = path.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            string name = names.LastOrDefault(part => !PlainNames.Contains(part, StringComparer.OrdinalIgnoreCase)) ?? names.LastOrDefault() ?? "Mod";
            return name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
        }

        private static string FolderOf(string path) => path.Contains('/') ? path.Substring(0, path.LastIndexOf('/')) : "";

        private static string TopOf(string path) => path.Contains('/') ? path.Substring(0, path.IndexOf('/')) : null;

        private static bool IsInside(string path, string folder) => folder.Length == 0 || path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase);

        private static string Inside(string path, string folder) => folder.Length == 0 ? path : path.Substring(folder.Length + 1);
    }
}
