using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Text;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The player's choice of a language. The words of a language are text files of the project
    /// (<c>Languages/Resources</c>, see <see cref="Translation"/>). Until the player has chosen, the game speaks the
    /// language of the system when it has that one, and otherwise as the install does. The choice belongs to the player and
    /// not to a save, like <see cref="UiSkinSettings"/>, and is read once when the scene loads.
    /// </summary>
    public static class LanguageSettings
    {
        public const string PrefKey = "text.language";
        private const string Folder = "Languages/";

        /// <summary>The languages the game knows, by the names of their folders. The empty one is that of the install.
        /// The files of the others may be missing in a build, see <see cref="IsAvailable"/>.</summary>
        public static readonly string[] Known = { "", "ru" };

        // Each language in its own words.
        private static readonly string[] Names = { "As installed", "\u0420\u0443\u0441\u0441\u043A\u0438\u0439" };

        private static readonly Dictionary<SystemLanguage, string> OfSystems = new Dictionary<SystemLanguage, string>
        {
            { SystemLanguage.Russian, "ru" },
        };

        public static string Current
        {
            get => Choose(PlayerPrefs.HasKey(PrefKey) ? PlayerPrefs.GetString(PrefKey) : null, Application.systemLanguage, IsAvailable);
            set
            {
                PlayerPrefs.SetString(PrefKey, value);
                PlayerPrefs.Save();
            }
        }

        /// <summary>Whether the game can speak it: the install's always, another one when its files are in the build. No
        /// language goes without the texts of our own interface, so that file tells.</summary>
        public static bool IsAvailable(string code)
            => code.Length == 0 || (System.Array.IndexOf(Known, code) >= 0 && Read(code, "own") != null);

        /// <summary>What the player reads in the list for a language of <see cref="Known"/>.</summary>
        public static string NameOf(string code) => Names[System.Array.IndexOf(Known, code)];

        /// <summary>The language to speak. The one of the install, an empty name, is a choice too.</summary>
        /// <param name="chosen">What the player chose; null before there is a choice.</param>
        /// <param name="system">The language of the player's system.</param>
        /// <param name="isAvailable">Whether the game can speak a language.</param>
        internal static string Choose(string chosen, SystemLanguage system, System.Predicate<string> isAvailable)
        {
            if (chosen != null && isAvailable(chosen)) return chosen;
            return OfSystems.TryGetValue(system, out string code) && isAvailable(code) ? code : "";
        }

        /// <summary>A language to lay over the texts of the install and the mods.</summary>
        public static TextLanguage Open(string code) => new TextLanguage(Translation(code));

        private static Translation Translation(string code)
        {
            if (code.Length == 0) return null;
            var originals = Resources.Load<TextAsset>(Folder + "originals");
            return new Translation(originals.bytes, name => Read(code, name));
        }

        /// <summary>The letters the language needs and the fonts of the original lack; null when it brings none.</summary>
        public static FontLetters Letters(string code)
        {
            TextAsset file = code.Length > 0 ? Resources.Load<TextAsset>(Folder + code + "/letters") : null;
            return file ? new FontLetters(file.bytes) : null;
        }

        /// <summary>A file of a language; null when it has none of this name.</summary>
        public static string Read(string code, string name)
        {
            var file = Resources.Load<TextAsset>(Folder + code + "/" + name);
            if (!file) return null;
            string text = file.text;
            Resources.UnloadAsset(file);
            return text;
        }
    }
}
