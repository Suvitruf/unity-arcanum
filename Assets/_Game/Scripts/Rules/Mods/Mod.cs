using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace Arcanum.Runtime.Mods
{
    /// <summary>How a mod is laid over the game.</summary>
    public enum ModKind
    {
        /// <summary>Its files lie over those of the game and of the mods before it.</summary>
        Addition,

        /// <summary>It has all a game needs. Nothing that lies under it is used.</summary>
        WholeGame,

        /// <summary>A story of its own beside that of the game.</summary>
        Module,
    }

    /// <summary>A mod in the player's list (documentation_unity/mods.md).</summary>
    public sealed class Mod
    {
        [JsonProperty] public string Name;

        /// <summary>Its folder among the mods of the game, or the whole path of one that is read where it lies.</summary>
        [JsonProperty] public string Folder;

        [JsonProperty, JsonConverter(typeof(StringEnumConverter))] public ModKind Kind;
        [JsonProperty] public bool IsOn;

        /// <summary>The code page of its texts (<see cref="Formats.Text.CodePage"/>), if the player had to tell it.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? CodePage;

        /// <summary>The id of its description (<see cref="ModCatalog"/>), if the game has one.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string Known;

        /// <summary>The part the player chose, where the description has several.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string Variant;
    }
}
