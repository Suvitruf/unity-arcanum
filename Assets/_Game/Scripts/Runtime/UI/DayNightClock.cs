using ApanasikDI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// HUD day/night indicator: a wide "time strip" (engine art 207, <c>clk_timestrip</c>) scrolled horizontally
    /// behind this element's mask by the game clock, so the lit/dark sky drifts across the window as time passes —
    /// mirroring the engine's <c>intgame_clock_refresh</c> (which blits a frame-width slice of the strip at a
    /// time-derived offset). Put this on the masked frame rect (a <see cref="RectMask2D"/> is required); two strip
    /// copies are created at runtime so the scroll wraps seamlessly. The pointer on it brings the hour and the date into
    /// the message window.
    /// </summary>
    [RequireComponent(typeof(RectMask2D))]
    public sealed class DayNightClock : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private const int TimeLine = 22, DateLine = 23; // intgame.mes: "Current Time", "Current Date"

        [Tooltip("Wide sky/time-strip art scrolled behind the mask (engine 207, clk_timestrip).")]
        public string StripArt = "art/interface/clk_timestrip";

        [Inject] private UiSpriteProvider _sprites;
        [Inject] private World.ArcanumSectorDemo _demo;
        [Inject] private World.GameTexts _texts;

        private World.TimeOfDay _time;
        private InterfaceHud _hud;
        private RectTransform _a, _b; // two side-by-side copies for a seamless wrap
        private float _stripWidth;

        private void Start()
        {
            _time = _demo.Clock;
            _hud = GetComponentInParent<InterfaceHud>();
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
            return rt;
        }

        // intgame.c:2221-2243, and :2641 as the pointer leaves.
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_time && _hud && _hud.TakesInput)
                _hud.ShowMessage(UiMessageKind.Feedback, $"{_texts.Interface(TimeLine)}: {_time.Calendar.FormatTime()}   {_texts.Interface(DateLine)}: {_time.Calendar.FormatDate()}");
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (_hud) _hud.ClearMessage();
        }

        private void Update()
        {
            if (!_time || !_a || _stripWidth <= 0f) return;
            float frameW = ((RectTransform)transform).rect.width;
            // Offset of the visible window into the strip: a full day maps to one strip width, centred like the
            // engine (− frameWidth/2), wrapped into the strip so it loops at midnight.
            float offset = Mathf.Repeat(_time.Hour / 24f * _stripWidth - frameW * 0.5f, _stripWidth);
            _a.anchoredPosition = new Vector2(-offset, 0f);
            _b.anchoredPosition = new Vector2(-offset + _stripWidth, 0f);
        }
    }
}
