using System;
using System.Collections.Generic;
using System.Linq;
using Arcanum.Formats.Database;
using Arcanum.Runtime.World;
using Newtonsoft.Json;

namespace Arcanum.Runtime.Saves
{
    /// <summary>
    /// The files a game is played with, the one that is searched first on top. A save keeps them, because the state
    /// of a map says little about another version of it: what has no id is kept by its place in the sector
    /// (documentation_unity/saves.md). The original writes the module's name and compares nothing.
    /// </summary>
    public sealed class DataSet
    {
        private const int NamesTold = 2;

        [JsonProperty] public List<Part> Parts = new List<Part>();

        /// <summary>One archive or folder.</summary>
        public sealed class Part
        {
            [JsonProperty] public string Name;

            /// <summary>What tells two archives of one name apart (<see cref="DatArchive.Print"/>); null for a folder.</summary>
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string Print;

            /// <summary>The mod it belongs to; null for the game itself.</summary>
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string Mod;

            /// <summary>What the player knows it by.</summary>
            internal string Label => Mod ?? Name;
        }

        public static DataSet Of(DatVirtualFileSystem files) => new DataSet
        {
            Parts = files.Parts.Select(part => new Part { Name = part.Name, Print = part.Print, Mod = part.Owner }).ToList(),
        };

        /// <summary>How the files of a save differ from those of now, in words for the player. Null when they do not, and
        /// for a save from before they were kept.</summary>
        public static string Difference(DataSet saved, DataSet now, GameTexts texts)
        {
            if (saved == null || now == null) return null;
            List<string> missing = Labels(saved.Parts.Where(part => !now.Has(part)));
            List<string> added = Labels(now.Parts.Where(part => !saved.Has(part)));
            List<string> changed = Labels(saved.Parts.Where(part => now.Parts.Any(other => IsSame(part, other) && other.Print != part.Print)));
            var told = new List<string>();
            if (missing.Count > 0) told.Add(texts.Own("Missing now: %1", Tell(missing, texts)));
            if (added.Count > 0) told.Add(texts.Own("New: %1", Tell(added, texts)));
            if (changed.Count > 0) told.Add(texts.Own("Changed: %1", Tell(changed, texts)));
            if (told.Count == 0 && !saved.Parts.Zip(now.Parts, IsSame).All(isSame => isSame))
                told.Add(texts.Own("They lie in another order"));
            return told.Count == 0 ? null : string.Join(". ", told) + ".";
        }

        private bool Has(Part wanted) => Parts.Any(part => IsSame(part, wanted));

        private static bool IsSame(Part one, Part other)
            => string.Equals(one.Name, other.Name, StringComparison.OrdinalIgnoreCase) && string.Equals(one.Mod, other.Mod, StringComparison.OrdinalIgnoreCase);

        // A mod is told once, however many archives it has.
        private static List<string> Labels(IEnumerable<Part> parts) => parts.Select(part => part.Label).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        private static string Tell(IReadOnlyCollection<string> names, GameTexts texts)
        {
            string told = string.Join(", ", names.Take(NamesTold));
            return names.Count > NamesTold ? texts.Own("%1 and %2 more", told, names.Count - NamesTold) : told;
        }
    }
}
