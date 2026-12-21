using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Builds the scene's interface from the prefabs of the chosen <see cref="UiSkin"/>. Sits on the
    /// root GUI canvas; the scene itself holds no HUD or window instances — they are instantiated here,
    /// in <c>Awake</c>, so everything that looks the interface up later (the window manager's
    /// registration, the injection sweep) finds it in place.
    /// <para>
    /// The canvas takes the chosen skin's design space. A prefab borrowed from another skin (a classic
    /// window under the modern skin) is parented to a "design space" rect that is scaled so its own
    /// reference height still fills the screen — the prefab keeps its layout and looks exactly as it
    /// does under its own skin.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public sealed class UiSkinHost : MonoBehaviour
    {
        [SerializeField] private UiSkinCatalog Catalog;
        [SerializeField] private CanvasScaler Scaler;
        [Tooltip("Parent of the windows — the object carrying the WindowsManager.")]
        [SerializeField] private RectTransform WindowsRoot;

        private readonly Dictionary<UiSkin, RectTransform> _hudSpaces = new Dictionary<UiSkin, RectTransform>();
        private readonly Dictionary<UiSkin, RectTransform> _windowSpaces = new Dictionary<UiSkin, RectTransform>();
        private readonly List<string> _report = new List<string>();

        /// <summary>The skin the interface was built with.</summary>
        public UiSkin Active { get; private set; }

        /// <summary>What was instantiated and from which skin — one line per prefab (diagnostics).</summary>
        public IReadOnlyList<string> Report => _report;

        private void Awake()
        {
            if (!Catalog || !Scaler || !WindowsRoot)
            {
                Debug.LogError($"{nameof(UiSkinHost)}: catalog, scaler and windows root must be assigned.", this);
                return;
            }
            Build(UiSkinSettings.Current);
        }

        private void Build(UiSkin skin)
        {
            Active = skin;
            Vector2 reference = Catalog.Get(skin).ReferenceResolution;
            Scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            Scaler.referenceResolution = reference;
            Scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            Scaler.matchWidthOrHeight = 1f; // height: every skin fills the screen's height with its design height

            UiSkinCatalog.Entry hud = Catalog.ResolveHud(skin);
            if (hud.Prefab)
            {
                Instantiate(hud.Prefab, Space(_hudSpaces, transform, hud.Source, reference, 0), false).name = hud.Prefab.name;
                _report.Add($"{hud.Prefab.name} | {hud.Source}");
            }
            else
            {
                Debug.LogError($"{nameof(UiSkinHost)}: the catalog has no HUD prefab.", this);
            }

            // Windows start inactive (the manager opens them): instantiate under an inactive holder so
            // no window wakes up before the injection sweep has run.
            var holder = new GameObject("UiSkinHolder");
            holder.SetActive(false);
            holder.transform.SetParent(transform, false);
            List<UiSkinCatalog.Entry> windows = Catalog.ResolveWindows(skin);
            for (int i = 0; i < windows.Count; i++)
            {
                GameObject window = Instantiate(windows[i].Prefab, holder.transform, false);
                window.name = windows[i].Prefab.name;
                window.SetActive(false);
                window.transform.SetParent(Space(_windowSpaces, WindowsRoot, windows[i].Source, reference, -1), false);
                _report.Add($"{window.name} | {windows[i].Source}");
            }
            Destroy(holder);
        }

        // The rect a skin's prefabs are parented to: the canvas itself in that skin's own design space.
        // Anchoring it to 1/scale of the parent around the centre and scaling it back up by `scale`
        // makes it cover the parent exactly while its local units stay the source skin's.
        private RectTransform Space(Dictionary<UiSkin, RectTransform> spaces, Transform parent, UiSkin source,
            Vector2 reference, int siblingIndex)
        {
            if (spaces.TryGetValue(source, out RectTransform space)) return space;

            var go = new GameObject(source + "Space", typeof(RectTransform));
            space = (RectTransform)go.transform;
            space.SetParent(parent, false);
            if (siblingIndex >= 0) space.SetSiblingIndex(siblingIndex);

            float scale = reference.y / Catalog.Get(source).ReferenceResolution.y;
            float half = 0.5f / scale;
            space.anchorMin = new Vector2(0.5f - half, 0.5f - half);
            space.anchorMax = new Vector2(0.5f + half, 0.5f + half);
            space.pivot = new Vector2(0.5f, 0.5f);
            space.offsetMin = Vector2.zero;
            space.offsetMax = Vector2.zero;
            space.localScale = new Vector3(scale, scale, 1f);

            spaces[source] = space;
            return space;
        }
    }
}
