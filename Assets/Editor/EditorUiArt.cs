using System;
using System.Collections.Generic;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;   // MesReader/MesFile
using Arcanum.Runtime;       // GameDataLocator
using Arcanum.Runtime.UI;    // UiSpriteRef, UiSpriteProvider
using UnityEditor;
using UnityEngine;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// Wires <see cref="UiSpriteRef"/>'s edit-time preview to the installed game data. Lazily mounts the
    /// player's install and hands out <em>runtime</em> preview sprites (flagged <c>HideAndDontSave</c>),
    /// so nothing is extracted, committed, or serialized into prefabs — the same art the runtime binder
    /// loads, shown while authoring.
    /// </summary>
    [InitializeOnLoad]
    public static class EditorUiArt
    {
        private static DatVirtualFileSystem _vfs;
        private static UiSpriteProvider _provider;

        private static readonly HashSet<Sprite> PreviewSprites = new HashSet<Sprite>();
        private static readonly HashSet<Texture2D> PreviewTextures = new HashSet<Texture2D>();

        static EditorUiArt()
        {
            UiSpriteRef.EditorPreviewLoader = Load;
            AssemblyReloadEvents.beforeAssemblyReload += ReleasePreviews;
            EditorApplication.quitting += ReleasePreviews;
        }

        // HideAndDontSave keeps native previews alive after the managed provider is gone.
        // Release only pairs created by this provider, even if a sprite was destroyed earlier.
        private static void ReleasePreviews()
        {
            foreach (Sprite sprite in PreviewSprites)
                if (sprite) UnityEngine.Object.DestroyImmediate(sprite);
            PreviewSprites.Clear();
            foreach (Texture2D texture in PreviewTextures)
                if (texture) UnityEngine.Object.DestroyImmediate(texture);
            PreviewTextures.Clear();
            _provider = null;
            _vfs?.Dispose();
            _vfs = null;
        }

        /// <summary>A preview sprite (frame 0, no border) for the picker/inspector thumbnails.</summary>
        public static Sprite Preview(string artPath) => Load(artPath, 0, default);

        private static MesFile _interfaceMes;
        private static Dictionary<string, int> _interfaceByName; // art name (no ext) → interface number

        private static void EnsureInterfaceMes()
        {
            if (_interfaceMes != null) return;
            Provider();
            if (_vfs != null && _vfs.Exists("art/interface/interface.mes"))
                _interfaceMes = MesReader.Read(_vfs.ReadAllBytes("art/interface/interface.mes"));
            _interfaceByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (_interfaceMes != null)
                foreach (KeyValuePair<int, string> kv in _interfaceMes.Entries)
                    _interfaceByName[StripExt(kv.Value)] = kv.Key; // names are unique; last wins
        }

        private static string StripExt(string name)
        {
            int dot = name.LastIndexOf('.');
            return dot >= 0 ? name.Substring(0, dot) : name;
        }

        /// <summary>
        /// Resolves an interface art <em>number</em> (as used in the engine, e.g. 169) to its art path
        /// via <c>art/interface/interface.mes</c> (e.g. 169 → <c>art/interface/char_but</c>), or null.
        /// </summary>
        public static string InterfacePath(int num)
        {
            EnsureInterfaceMes();
            string name = _interfaceMes?.Get(num);
            return string.IsNullOrEmpty(name) ? null : "art/interface/" + StripExt(name).ToLowerInvariant();
        }

        /// <summary>The engine interface art <em>number</em> for an art path (reverse of <see cref="InterfacePath"/>),
        /// or -1 if the path isn't in <c>interface.mes</c>. Lets the picker show the id to paste into builder code.</summary>
        public static int InterfaceNumber(string path)
        {
            if (string.IsNullOrEmpty(path)) return -1;
            EnsureInterfaceMes();
            int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')); // DAT paths use '\'
            string name = StripExt(slash >= 0 ? path.Substring(slash + 1) : path);
            return _interfaceByName != null && _interfaceByName.TryGetValue(name, out int num) ? num : -1;
        }

        /// <summary>All <c>art/interface/*.art</c> paths in the install, sorted (for the picker).</summary>
        public static List<string> InterfaceArtPaths()
        {
            var list = new List<string>();
            if (Provider() == null || _vfs == null) return list;
            foreach (string p in _vfs.EnumerateFiles("art/interface/"))
                if (p.EndsWith(".art", StringComparison.OrdinalIgnoreCase)) list.Add(p);
            list.Sort();
            return list;
        }

        private static Sprite Load(string path, int frame, Vector4 border)
        {
            UiSpriteProvider provider = Provider();
            Sprite sprite = provider?.GetSprite(path, frame, border);
            if (sprite && PreviewSprites.Add(sprite))
            {
                sprite.hideFlags = HideFlags.HideAndDontSave;
                Texture2D texture = sprite.texture;
                if (texture && PreviewTextures.Add(texture)) texture.hideFlags = HideFlags.HideAndDontSave;
            }
            return sprite;
        }

        /// <summary>The mounted install VFS (audit tooling); null when no install was found.</summary>
        public static DatVirtualFileSystem Vfs()
        {
            Provider();
            return _vfs;
        }

        private static UiSpriteProvider Provider()
        {
            if (_provider != null) return _provider;
            try
            {
                _vfs = new DatVirtualFileSystem();
                // Mount whatever's present — UI art (art/interface) may live in arcanum2/tig; the rest are harmless.
                _vfs.MountGameArchives(new[] { "arcanum2.dat", "tig.dat", "arcanum1.dat", "arcanum3.dat", "arcanum4.dat", "modules/Arcanum.dat" }, GameDataLocator.Find);
                _provider = new UiSpriteProvider(_vfs);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"EditorUiArt: could not mount the install for UI preview: {ex.Message}");
            }
            return _provider;
        }
    }
}
