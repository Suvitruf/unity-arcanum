using Arcanum.Runtime.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Editor.UI
{
    /// <summary>
    /// The frame shared by the town-map and world-map prefabs — in the engine they are one window
    /// (<c>wmap_ui.c</c>) borrowed from the HUD's "big window" at screen {0,41,800,400}, so the top and
    /// bottom HUD bars stay visible and usable around it. Everything is placed at the engine's screen
    /// coordinates in the 800×600 design space:
    /// background art 138 (the wood desk with the compass rose, the waypoint ornament and the two black
    /// coordinate boxes painted in), the map viewport {150,52,501,365}, the PC lens {25,65,89,89} under
    /// cover art 198, the Map View / Continent View buttons (arts 811 / 812), the navigate button (art
    /// 139) under its brass cover (art 217), the travel button (art 813) and the two coordinate texts.
    /// There is no close button and no separate compass: the engine has neither.
    /// </summary>
    public static class MapWindowChrome
    {
        public struct Parts
        {
            public GameObject Root;
            public RectTransform Page;
            public RectTransform Viewport;
            public Button MapViewButton;
            public Button ContinentButton;
            public Button TravelButton;
            public Button LensButton;
            public UiPress NavigateButton;
            public TMP_Text CoordX;
            public TMP_Text CoordY;
        }

        /// <summary>Builds the frame. The caller fills <see cref="Parts.Viewport"/>, then calls
        /// <see cref="AddNavigation"/> so the brass cover lands on top of the map.</summary>
        public static Parts Build(string name)
        {
            var parts = new Parts();
            parts.Root = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            var rootRt = (RectTransform)parts.Root.transform;
            Stretch(rootRt);
            parts.Root.GetComponent<Canvas>().overrideSorting = true;

            parts.Page = (RectTransform)Child("Page", rootRt, typeof(RectTransform)).transform;
            parts.Page.anchorMin = parts.Page.anchorMax = parts.Page.pivot = new Vector2(0.5f, 0.5f);
            parts.Page.sizeDelta = new Vector2(800, 600);
            parts.Page.anchoredPosition = Vector2.zero;

            // mapmain.art, 800×400, blitted at the big window's origin (wmap_ui.c:1527-1555).
            GameObject wood = Child("Background", parts.Page, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)wood.transform, 0, 41, 800, 400);
            wood.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(138);

            GameObject viewport = Child("Viewport", parts.Page, typeof(Image), typeof(RectMask2D));
            parts.Viewport = (RectTransform)viewport.transform;
            Place(parts.Viewport, 150, 52, 501, 365);
            viewport.GetComponent<Image>().color = Color.black;

            // The PC lens: a live view of the player's surroundings under the round cover.
            GameObject lens = Child("Lens", parts.Page, typeof(RawImage), typeof(LocalMapView));
            Place((RectTransform)lens.transform, 25, 65, 89, 89);
            var lensView = lens.GetComponent<LocalMapView>();
            lensView.Target = lens.GetComponent<RawImage>();
            lensView.ZoomOut = 178f / 600f;
            lensView.Target.uvRect = new Rect(0.125f, 0f, 0.75f, 1f);
            lensView.Target.raycastTarget = false;
            parts.LensButton = AddButton("LensCover", parts.Page, 25, 65, 89, 89, 198);

            parts.MapViewButton = AddButton("MapViewButton", parts.Page, 20, 206, 111, 56, 811);
            parts.ContinentButton = AddButton("ContinentButton", parts.Page, 19, 308, 106, 56, 812);
            parts.TravelButton = AddButton("TravelButton", parts.Page, 698, 353, 57, 57, 813);

            // Engine boxes {707,200,60,18} and {707,232,60,18}: white text at the box's top-left.
            parts.CoordX = Coord("CoordX", parts.Page, 200);
            parts.CoordY = Coord("CoordY", parts.Page, 232);
            return parts;
        }

        /// <summary>Adds the brass cover (art 217 at 294,382) and the navigate button (art 139 at 375,388)
        /// — after the viewport's content, because the engine redraws them over the map.</summary>
        public static void AddNavigation(ref Parts parts)
        {
            GameObject cover = Child("NavigateCover", parts.Page, typeof(Image), typeof(UiSpriteRef));
            Place((RectTransform)cover.transform, 294, 382, 207, 35);
            cover.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(217);
            cover.GetComponent<Image>().raycastTarget = false;

            Button navigate = AddButton("NavigateButton", parts.Page, 375, 388, 45, 45, 139);
            parts.NavigateButton = navigate.gameObject.AddComponent<UiPress>();
        }

        private static TMP_Text Coord(string name, Transform parent, int y)
        {
            GameObject go = Child(name, parent, typeof(TextMeshProUGUI));
            Place((RectTransform)go.transform, 709, y, 60, 18);
            var text = go.GetComponent<TextMeshProUGUI>();
            text.fontSize = 14;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            return text;
        }

        public static Button AddButton(string name, Transform parent, int x, int y, int w, int h, int art)
        {
            GameObject go = Child(name, parent, typeof(Image), typeof(Button), typeof(UiSpriteRef));
            Place((RectTransform)go.transform, x, y, w, h);
            go.GetComponent<UiSpriteRef>().ArtPath = EditorUiArt.InterfacePath(art);
            var button = go.GetComponent<Button>();
            button.targetGraphic = go.GetComponent<Image>();
            return button;
        }

        public static void Place(RectTransform rt, int x, int y, int w, int h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, -y);
        }

        public static GameObject Child(string name, Transform parent, params System.Type[] components)
        {
            var go = new GameObject(name, components);
            go.transform.SetParent(parent, false);
            return go;
        }

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
