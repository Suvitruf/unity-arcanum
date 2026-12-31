using System;
using System.Collections.Generic;
using System.Linq;
using Arcanum.Formats.Database;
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
        }

        public static DataSet Of(DatVirtualFileSystem files) => new DataSet
        {
            Parts = files.Parts.Select(part => new Part { Name = part.Name, Print = part.Print }).ToList(),
        };

        /// <summary>How the files of a save differ from those of now, in words for the player. Null when they do not, and
        /// for a save from before they were kept.</summary>
        public static string Difference(DataSet saved, DataSet now)
        {
            if (saved == null || now == null) return null;
            var missing = saved.Parts.Where(part => !now.Has(part)).Select(part => part.Name).ToList();
            var added = now.Parts.Where(part => !saved.Has(part)).Select(part => part.Name).ToList();
            var changed = saved.Parts.Where(part => now.Parts.Any(other => IsSameName(part, other) && other.Print != part.Print))
                .Select(part => part.Name).ToList();
            var told = new List<string>();
            if (missing.Count > 0) told.Add("Missing now: " + Tell(missing));
            if (added.Count > 0) told.Add("New: " + Tell(added));
            if (changed.Count > 0) told.Add("Changed: " + Tell(changed));
            if (told.Count == 0 && !saved.Parts.Select(part => part.Name).SequenceEqual(now.Parts.Select(part => part.Name), StringComparer.OrdinalIgnoreCase))
                told.Add("They lie in another order");
            return told.Count == 0 ? null : string.Join(". ", told) + ".";
        }

        private bool Has(Part wanted) => Parts.Any(part => IsSameName(part, wanted));

        private static bool IsSameName(Part one, Part other) => string.Equals(one.Name, other.Name, StringComparison.OrdinalIgnoreCase);

        private static string Tell(IReadOnlyCollection<string> names)
            => string.Join(", ", names.Take(NamesTold)) + (names.Count > NamesTold ? $" and {names.Count - NamesTold} more" : "");
    }
}
