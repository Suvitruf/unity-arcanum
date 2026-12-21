using ApanasikDI;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// HUD day/night indicator: a wide "time strip" (engine art 207, <c>clk_timestrip</c>) scrolled horizontally
    /// behind this element's mask by the game clock, so the lit/dark sky drifts across the window as time passes —
    /// mirroring the engine's <c>intgame_clock_refresh</c> (which blits a frame-width slice of the strip at a
    /// time-derived offset). Put this on the masked frame rect (a <see cref="RectMask2D"/> is required); two strip
    /// copies are created at runtime so the scroll wraps seamlessly.
    /// </summary>
    [RequireComponent(typeof(RectMask2D))]
    public sealed class DayNightClock : MonoBehaviour
    {
        [Tooltip("Wide sky/time-strip art scrolled behind the mask (engine 207, clk_timestrip).")]
        public string StripArt = "art/interface/clk_timestrip";

        [Inject(true)] private UiSpriteProvider _sprites;
        [Inject(true)] private World.ArcanumSectorDemo _demo;

        private World.TimeOfDay _time;
        private RectTransform _a, _b; // two side-by-side copies for a seamless wrap
        private float _stripWidth;

        private void Start()
        {
            _time = _demo != null ? _demo.Clock : Object.FindFirstObjectByType<World.TimeOfDay>();
            Sprite s = _sprites != null ? _sprites.GetSprite(StripArt, 0, default) : null;
            if (s == null) return;
            _stripWidth = s.rect.width;
            _a = MakeStrip("StripA", s);
            _b = MakeStrip("StripB", s);
        }

        private RectTransform MakeStrip(string name, Sprite s)
        {
            var rt = (RectTransform)new GameObject(name, typeof(RectTransform), typeof(Image)).transform;
            rt.SetParent(transform, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 0.5f); // left-anchored, vertically centred
            rt.sizeDelta = new Vector2(s.rect.width, s.rect.height);
            var img = rt.GetComponent<Image>();
            img.sprite = s;
            img.raycastTarget = false;
            return rt;
        }

        private void Update()
        {
            if (_time == null || _a == null || _stripWidth <= 0f) return;
            float frameW = ((RectTransform)transform).rect.width;
            // Offset of the visible window into the strip: a full day maps to one strip width, centred like the
            // engine (− frameWidth/2), wrapped into the strip so it loops at midnight.
            float offset = Mathf.Repeat(_time.Hour / 24f * _stripWidth - frameW * 0.5f, _stripWidth);
            _a.anchoredPosition = new Vector2(-offset, 0f);
            _b.anchoredPosition = new Vector2(-offset + _stripWidth, 0f);
        }
    }
}
