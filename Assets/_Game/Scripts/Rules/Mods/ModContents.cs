using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;

namespace Arcanum.Runtime.Mods
{
    /// <summary>What a mod brings, read from its folder: the page of the mods tells it, and which files two of them share.</summary>
    public sealed class ModContents
    {
        /// <summary>The module of the game's own story.</summary>
        public const string MainModule = "Arcanum";

        // Files without which no game starts, one of each part of the original.
        private static readonly string[] Needed = { "art/monster/monster.mes", "art/tile/tilename.mes", "rules/maplist.mes" };

        // Known by the number in front of their names, so two names of one number are one thing.
        private static readonly string[] Numbered = { "scr/", "dlg/", "proto/" };

        private const int TextsRead = 40; // of each folder of texts, enough to know the letters

        private readonly HashSet<string> _files = new HashSet<string>(StringComparer.Ordinal);

        public ModKind Kind { get; private set; }

        /// <summary>What the game knows of this mod, or null.</summary>
        public ModDescription Known { get; private set; }

        /// <summary>The letters of its texts, as far as they tell.</summary>
        public CodePage CodePage { get; private set; }

        /// <summary>Its archives and folders, the one that is searched first in front.</summary>
        public IReadOnlyList<string> Layers { get; private set; }

        /// <summary>The archives that cannot be read.</summary>
        public IReadOnlyList<string> Unreadable { get; private set; }

        public int FileCount => _files.Count;

        /// <summary>The first of the files a game cannot do without that nobody has, or null.</summary>
        public static string MissingFrom(DatVirtualFileSystem files) => Needed.FirstOrDefault(file => !files.Exists(file));

        /// <param name="folders">Those the mod is laid from, the one on top in front and the mod itself at the end.</param>
        public static ModContents Read(IReadOnlyList<string> folders, ModCatalog catalog)
        {
            string root = folders[folders.Count - 1];
            var unreadable = new List<string>();
            using var files = new DatVirtualFileSystem();
            foreach (string folder in folders) InstallLayers.MountMod(files, folder, MainModule, (path, _) => unreadable.Add(Path.GetFileName(path)));
            var contents = new ModContents
            {
                Layers = files.Parts.Select(part => part.Name).ToList(),
                Unreadable = unreadable,
                CodePage = LettersOf(files, null),
            };
            contents.Known = catalog.Fitting(ArchivesOf(root)).FirstOrDefault(one => one.Holds == null || files.Exists(one.Holds));
            contents.Kind = contents.Known?.Kind ?? (contents.Layers.Count > 0 || unreadable.Count > 0
                ? MissingFrom(files) == null ? ModKind.WholeGame : ModKind.Addition
                : ModKind.Module);
            foreach (string path in files.EnumerateFiles("")) contents._files.Add(KeyOf(path));
            return contents;
        }

        /// <summary>The code page of the texts of a mod, or of the game itself (null), by what is written in them.</summary>
        public static CodePage LettersOf(DatVirtualFileSystem files, string owner) => CodePage.Guess(files.SampleTexts(owner, TextsRead));

        // The archives by their place, "Arcanum5.dat" and "Modules/Arcanum.PATCH1".
        private static IEnumerable<string> ArchivesOf(string root)
        {
            foreach (string file in Directory.GetFiles(root)) yield return Path.GetFileName(file);
            foreach (string modules in Directory.GetDirectories(root).Where(folder => Path.GetFileName(folder).Equals("modules", StringComparison.OrdinalIgnoreCase)))
                foreach (string file in Directory.GetFiles(modules)) yield return "modules/" + Path.GetFileName(file);
        }

        /// <summary>The files this one and another both bring.</summary>
        public IEnumerable<string> SharedWith(ModContents other) => _files.Where(other._files.Contains);

        private static string KeyOf(string path)
        {
            foreach (string folder in Numbered)
            {
                if (!path.StartsWith(folder, StringComparison.Ordinal)) continue;
                int end = folder.Length;
                while (end < path.Length && char.IsDigit(path[end])) end++;
                if (end > folder.Length) return path.Substring(0, end) + Path.GetExtension(path);
            }
            return path;
        }
    }
}
