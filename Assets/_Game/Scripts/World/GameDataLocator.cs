using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Arcanum.Runtime
{
    /// <summary>
    /// Resolves original Arcanum data files (the <c>.dat</c> archives) by file name (e.g. <c>arcanum2.dat</c>)
    /// without hard-coding a machine path in code. The install location is configured in a
    /// <see cref="GameDataConfig"/> asset (in a <c>Resources</c> folder); the project-local <c>GameData/</c>
    /// drop folder is also searched as a convenience unless the config turns that off. No machine-specific
    /// install paths live in code. Lets components reference an archive by name without knowing where it lives.
    /// </summary>
    public static class GameDataLocator
    {
        /// <summary>Resources name of the <see cref="GameDataConfig"/> asset.</summary>
        private const string ConfigResourceName = "GameDataConfig";

        private static GameDataConfig _config;
        private static bool _configLoaded;

        private static GameDataConfig Config
        {
            get
            {
                if (!_configLoaded)
                {
                    _config = Resources.Load<GameDataConfig>(ConfigResourceName);
                    _configLoaded = true;
                }

                return _config;
            }
        }

        /// <summary>Candidate directories searched in order; first hit wins.</summary>
        private static IEnumerable<string> CandidateRoots()
        {
            GameDataConfig config = Config;

            // 1) Roots configured in the GameDataConfig asset (set this up for your install).
            if (config != null)
                foreach (string root in config.Roots)
                {
                    if (!string.IsNullOrWhiteSpace(root))
                    {
                        yield return Path.Combine(root, "Arcanum");
                        yield return root;
                    }
                }
            else
            {
                Debug.LogError("No root config found");
            }


            // 2) Built-in conveniences — the project-local drop folder + common install locations.
            if (config == null || config.AlsoSearchCommonLocations)
                foreach (string root in DefaultRoots())
                    yield return root;
        }

        // The only non-config location: a project-local drop folder. No machine-specific install paths in code —
        // point the GameDataConfig asset's Data Roots at your install instead.
        private static IEnumerable<string> DefaultRoots()
        {
            // Relative, never committed.
            yield return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "GameData"));
        }

        // Runtime overrides, primed by the data-boot flow (Arcanum.World.Data) BEFORE the game scene loads:
        // per-file mappings (a WebGL upload at /arcanum/<name>, a flat Android copy) win over everything;
        // user-chosen roots (a typed install path) are searched before the config/default roots.
        private static readonly Dictionary<string, string> FileOverrides =
            new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> RootOverrides = new List<string>();

        /// <summary>Map an archive name (e.g. <c>modules/Arcanum.dat</c>) directly to an absolute path —
        /// how the boot scene wires a browser upload or a loose file that doesn't sit in an install layout.</summary>
        public static void RegisterFileOverride(string fileName, string path) => FileOverrides[fileName] = path;

        /// <summary>Add a user-chosen data root (searched first) — the boot scene's "install folder" input.</summary>
        public static void AddRootOverride(string root)
        {
            if (!string.IsNullOrWhiteSpace(root) && !RootOverrides.Contains(root)) RootOverrides.Insert(0, root);
        }

        /// <summary>Returns the full path to <paramref name="fileName"/> if found, otherwise null.</summary>
        public static string Find(string fileName)
        {
            if (FileOverrides.TryGetValue(fileName, out string mapped) && File.Exists(mapped)) return mapped;

            foreach (string root in RootOverrides)
            {
                string candidate = Path.Combine(root, fileName);
                if (File.Exists(candidate)) return candidate;
                // A chosen folder may BE the Arcanum dir or its parent (steam layout nests Arcanum/Arcanum).
                candidate = Path.Combine(root, "Arcanum", fileName);
                if (File.Exists(candidate)) return candidate;
            }

            foreach (string root in CandidateRoots())
            {
                if (string.IsNullOrEmpty(root)) continue;
                string candidate = Path.Combine(root, fileName);
                if (File.Exists(candidate)) return candidate;
            }

            return null;
        }
    }
}
