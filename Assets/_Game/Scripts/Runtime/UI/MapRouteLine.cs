using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// A leg of a route on the map window, world or town (engine <c>sub_566A80</c>, retail 0x566A80): a
    /// one pixel line, dashed three pixels on and three off (<c>TIG_LINE_STYLE_DASHED</c>, counted along
    /// the line's longer axis — tig video.c:754-798), dark blue to the selected waypoint and red to the
    /// others.
    /// </summary>
    public static class MapRouteLine
    {
        private const int DashLength = 3;
        public static readonly Color32 Red = new Color32(160, 50, 50, 255);      // dword_65E974
        public static readonly Color32 Selected = new Color32(50, 50, 110, 255); // dword_64E034
        private static Texture2D _dash;

        /// <summary>A new, unplaced leg under <paramref name="parent"/> — anchored to the parent's
        /// top-left corner.</summary>
        public static RectTransform Create(Transform parent)
        {
            var go = new GameObject("RouteLine", typeof(RawImage));
            go.transform.SetParent(parent, false);
            var line = (RectTransform)go.transform;
            line.anchorMin = line.anchorMax = new Vector2(0f, 1f);
            line.pivot = new Vector2(0.5f, 0.5f);
            var image = go.GetComponent<RawImage>();
            image.texture = Dash;
            image.raycastTarget = false;
            return line;
        }

        /// <summary>Lays a leg between two points given as anchored positions (y up).</summary>
        public static void Place(RectTransform line, Vector2 from, Vector2 to, bool selected)
        {
            Vector2 d = to - from;
            line.sizeDelta = new Vector2(d.magnitude, 1f);
            line.anchoredPosition = (from + to) / 2f;
            line.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            var image = line.GetComponent<RawImage>();
            image.color = selected ? Selected : Red;
            image.uvRect = new Rect(0f, 0f, Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y)) / (DashLength * 2), 1f);
        }

        private static Texture2D Dash
        {
            get
            {
                if (_dash) return _dash;
                _dash = new Texture2D(DashLength * 2, 1, TextureFormat.RGBA32, false)
                {
                    name = "RouteDash",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Repeat,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                var pixels = new Color32[DashLength * 2];
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = i < DashLength ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
                _dash.SetPixels32(pixels);
                _dash.Apply(false, true);
                return _dash;
            }
        }
    }
}
