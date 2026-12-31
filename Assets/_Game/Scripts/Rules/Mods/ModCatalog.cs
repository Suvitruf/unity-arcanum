using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace Arcanum.Runtime.Mods
{
    /// <summary>What is known of a mod beforehand. It stands in a file of the game, known-mods.json, and never in the code.</summary>
    public sealed class ModDescription
    {
        [JsonProperty] public string Id;
        [JsonProperty] public string Name;

        /// <summary>The files that tell it by their place in the mod. All have to be there.</summary>
        [JsonProperty] public string[] Files = Array.Empty<string>();

        /// <summary>Files that another mod with the same names has and this one has not.</summary>
        [JsonProperty] public string[] Without = Array.Empty<string>();

        /// <summary>A file that lies in its archives.</summary>
        [JsonProperty] public string Holds;

        /// <summary>The kind, when its files alone do not tell it.</summary>
        [JsonProperty, JsonConverter(typeof(StringEnumConverter))] public ModKind? Kind;

        /// <summary>The mods that have to lie under it, by their id.</summary>
        [JsonProperty] public string[] Needs = Array.Empty<string>();

        /// <summary>The mods it cannot be played with.</summary>
        [JsonProperty] public string[] Excludes = Array.Empty<string>();

        [JsonProperty] public bool WantsNewGame;

        /// <summary>What else the player should know.</summary>
        [JsonProperty] public string Note;

        /// <summary>Parts of which one is played, such as the languages of Multiverse Edition. The first is taken without a choice.</summary>
        [JsonProperty] public Variant[] Variants = Array.Empty<Variant>();

        public sealed class Variant
        {
            [JsonProperty] public string Name;

            /// <summary>Its folders in the mod, laid out like a mod. They lie over the rest, the first over the next.</summary>
            [JsonProperty] public string[] Folders = Array.Empty<string>();
        }

        internal bool IsToldBy(ICollection<string> files) => Files.Length > 0 && Files.All(files.Contains) && !Without.Any(files.Contains);
    }

    /// <summary>The descriptions of the mods the game knows.</summary>
    public sealed class ModCatalog
    {
        public static readonly ModCatalog Empty = new ModCatalog(Array.Empty<ModDescription>());

        private readonly IReadOnlyList<ModDescription> _known;

        private ModCatalog(IReadOnlyList<ModDescription> known) => _known = known;

        public static ModCatalog Parse(string json) => new ModCatalog(JsonConvert.DeserializeObject<List<ModDescription>>(json));

        public IReadOnlyList<ModDescription> Known => _known;

        public ModDescription Find(string id) => id == null ? null : _known.FirstOrDefault(one => one.Id == id);

        /// <summary>The descriptions that fit the files of a mod by their places; what lies in its archives may still tell another.</summary>
        internal IEnumerable<ModDescription> Fitting(IEnumerable<string> files)
        {
            var places = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            return _known.Where(one => one.IsToldBy(places));
        }

        /// <summary>The folders a mod is laid from, the one on top in front: those of the chosen part, then the mod itself.</summary>
        public IReadOnlyList<string> FoldersOf(Mod mod, string root)
        {
            ModDescription.Variant variant = VariantOf(mod);
            var folders = new List<string>();
            if (variant != null) folders.AddRange(variant.Folders.Select(folder => Path.Combine(root, folder)).Where(Directory.Exists));
            folders.Add(root);
            return folders;
        }

        /// <summary>The part of a mod that is played, null when it has none to choose from.</summary>
        public ModDescription.Variant VariantOf(Mod mod)
        {
            ModDescription.Variant[] variants = Find(mod.Known)?.Variants;
            return variants?.FirstOrDefault(one => one.Name == mod.Variant) ?? variants?.FirstOrDefault();
        }
    }
}
