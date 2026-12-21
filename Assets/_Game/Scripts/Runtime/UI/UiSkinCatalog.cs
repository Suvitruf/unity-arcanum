using System;
using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The UI prefabs of every skin: one folder per skin under <c>Assets/_Game/Prefabs/UI/</c>
    /// (<c>Classic/</c>, <c>Modern/</c>). The asset is generated — the editor's
    /// <c>UiSkinCatalogBuilder</c> rescans the folders whenever a prefab in them changes — so adding a
    /// window to a skin is just saving its prefab into that skin's folder.
    /// <para>
    /// A prefab is the HUD when its root carries an <see cref="InterfaceHud"/>, and a window when its
    /// root carries a <see cref="BaseWindow"/>; a window is identified by that component's TYPE, which
    /// is how a modern prefab replaces its classic counterpart (both share the window's logic).
    /// </para>
    /// </summary>
    [CreateAssetMenu(menuName = "Arcanum/UI Skin Catalog", fileName = "UiSkinCatalog")]
    public sealed class UiSkinCatalog : ScriptableObject
    {
        [Serializable]
        public sealed class SkinPrefabs
        {
            [Tooltip("The design space the skin's prefabs are laid out in; the canvas scales its height to the screen.")]
            public Vector2 ReferenceResolution = new Vector2(800f, 600f);

            [Tooltip("The prefab whose root carries the InterfaceHud. May be empty for an unfinished skin.")]
            public GameObject Hud;

            [Tooltip("The prefabs whose root carries a BaseWindow, one per window type.")]
            public List<GameObject> Windows = new List<GameObject>();
        }

        /// <summary>A prefab to instantiate, and the skin whose design space it is laid out in.</summary>
        public readonly struct Entry
        {
            public readonly GameObject Prefab;
            public readonly UiSkin Source;

            public Entry(GameObject prefab, UiSkin source)
            {
                Prefab = prefab;
                Source = source;
            }
        }

        [SerializeField] private SkinPrefabs Classic = new SkinPrefabs();
        [SerializeField] private SkinPrefabs Modern = new SkinPrefabs { ReferenceResolution = new Vector2(1920f, 1080f) };

        public SkinPrefabs Get(UiSkin skin) => skin == UiSkin.Modern ? Modern : Classic;

        /// <summary>The HUD to run under <paramref name="skin"/>: its own, else the classic one.</summary>
        public Entry ResolveHud(UiSkin skin)
        {
            if (skin != UiSkin.Classic && Get(skin).Hud) return new Entry(Get(skin).Hud, skin);
            return new Entry(Classic.Hud, UiSkin.Classic);
        }

        /// <summary>
        /// The windows to run under <paramref name="skin"/>, one per window type: the skin's own prefab
        /// where it has one, the classic prefab for every type it does not cover. The classic skin
        /// never borrows from another skin.
        /// </summary>
        public List<Entry> ResolveWindows(UiSkin skin)
        {
            var result = new List<Entry>();
            var covered = new HashSet<Type>();
            if (skin != UiSkin.Classic) Collect(Get(skin).Windows, skin, covered, result);
            Collect(Classic.Windows, UiSkin.Classic, covered, result);
            return result;
        }

        private static void Collect(List<GameObject> prefabs, UiSkin source, HashSet<Type> covered, List<Entry> result)
        {
            for (int i = 0; i < prefabs.Count; i++)
            {
                GameObject prefab = prefabs[i];
                if (!prefab) continue;
                BaseWindow window = prefab.GetComponent<BaseWindow>();
                if (!window || !covered.Add(window.GetType())) continue;
                result.Add(new Entry(prefab, source));
            }
        }
    }
}
