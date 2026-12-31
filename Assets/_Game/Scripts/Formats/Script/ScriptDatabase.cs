using System;
using System.Collections.Generic;
using Arcanum.Formats.Database;
using Arcanum.Formats.Objects;

namespace Arcanum.Formats.Script
{
    /// <summary>
    /// Every object script (<c>scr/*.scr</c>) parsed once and held in memory, keyed by script number — our
    /// equivalent of the engine's script cache (<c>script.c</c> <c>script_lock</c>), but **unbounded**: the
    /// whole corpus is ~2,400 tiny files (~2 MB resident), so we just preload them all at startup instead of
    /// the engine's 100-entry LRU. After this, running a script is a dictionary lookup — no disk read, no
    /// <c>scr/</c> directory rescan per call.
    /// </summary>
    public sealed class ScriptDatabase
    {
        private readonly Dictionary<int, ScriptFile> _byNum;
        private readonly RetailScriptCorrections _corrections;

        private ScriptDatabase(Dictionary<int, ScriptFile> byNum, int failed, RetailScriptCorrections corrections)
        {
            _byNum = byNum;
            _corrections = corrections;
            FailedCount = failed;
        }

        /// <summary>Scripts successfully parsed and cached.</summary>
        public int Count => _byNum.Count;
        /// <summary>Scripts found but skipped because they failed to parse.</summary>
        public int FailedCount { get; }

        /// <summary>The cached script for a number (from <c>OBJ_F_SCRIPTS</c>), or null if absent.</summary>
        public ScriptFile Get(int scriptNum) => _byNum.TryGetValue(scriptNum, out ScriptFile f) ? f : null;

        /// <summary>Enumerates <c>scr/</c>, parses every <c>.scr</c>, and caches it by its filename number.</summary>
        /// <param name="onUnreadable">Told of each script that is skipped: its file and what is wrong.</param>
        public static ScriptDatabase Load(DatVirtualFileSystem vfs, Action<string, Exception> onUnreadable = null)
        {
            var map = new Dictionary<int, ScriptFile>();
            int failed = 0;
            var corrections = new RetailScriptCorrections();
            if (vfs != null)
            {
                foreach (KeyValuePair<int, string> file in vfs.FilesByNumber("scr/", ".scr", NumberOf))
                {
                    try { map[file.Key] = corrections.Read(file.Key, vfs.ReadAllBytes(file.Value)); }
                    catch (Exception e)
                    {
                        failed++;
                        onUnreadable?.Invoke(file.Value, e);
                    }
                }
            }
            return new ScriptDatabase(map, failed, corrections);
        }

        public void ApplyPlacementCorrections(string path, byte[] bytes, ObjectInstance obj) => _corrections.ApplyPlacement(path, bytes, obj);

        /// <summary>The number of a script or a dialog by the name of its file, 0 without one: "01267bates mansion….scr" →
        /// 1267. Every shipped script uses a fixed 5-digit numeric prefix (verified: all 2,391 files, nums
        /// 997–30302), so the first five characters are the number.</summary>
        internal static int NumberOf(string name)
        {
            const int Digits = 5;
            if (name.Length < Digits) return 0;
            int n = 0;
            for (int i = 0; i < Digits; i++)
            {
                char ch = name[i];
                if (ch < '0' || ch > '9') return 0;
                n = n * 10 + (ch - '0');
            }
            return n;
        }
    }
}
