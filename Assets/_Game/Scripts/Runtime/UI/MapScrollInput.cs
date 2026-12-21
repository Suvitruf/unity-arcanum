using Arcanum.Formats.World;
using Arcanum.Runtime.Controls;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The scrolling input the engine's map window has in its world and town modes (<c>wmap_ui.c</c>),
    /// polled once a frame by the window.
    /// <para><b>Arrow keys</b> scroll through three paths that add up in the engine: the window's own
    /// polling (<c>wmap_ui_handle_scroll</c> 0x563610, 20 px at most every 10 ms), the game loop's
    /// keyboard scrolling (<c>handle_keyboard_scroll</c> 0x402010 → <c>scroll_start</c> →
    /// <c>wmap_ui_scroll</c>, 40 px at most every 28 ms), and every arrow key message — press and
    /// release alike — for another 20 px (<c>wmap_ui_scroll_with_kb</c>).</para>
    /// <para><b>Screen edges</b> use the same <c>scroll_start</c> tick (40 px per 28 ms; the keys take
    /// the tick first). <b>The navigate button</b> (<c>wmap_ui_navigate</c> 0x562A20) scrolls 40 px when
    /// pressed outside its dead zone and again every 250 ms while held — the engine repeats a held mouse
    /// button's "down" message at that pace. <b>Home</b> returns to the party.</para>
    /// </summary>
    internal sealed class MapScrollInput
    {
        private const float KeyInterval = 0.01f;
        private const float ScrollTick = 0.028f;      // scroll_fps_set(35) at startup: one step per 1000/35 ms
        private const float NavigateInterval = 0.25f; // tig mouse.c: a held button repeats after 250 ms
        // The navigate button's dead zone, relative to the button's top-left corner: engine screen rect
        // {391,403,10,12} against the button at (375,388).
        private const int DeadZoneX = 16, DeadZoneY = 15, DeadZoneWidth = 10, DeadZoneHeight = 12;

        private float _nextKey, _nextEdge, _nextNavigate;
        private bool _navigateScrolled, _navigateWasHeld;

        /// <summary>The navigate button is held (engine <c>WMAP_UI_STATE_NAVIGATING</c>).</summary>
        public bool IsNavigating => _navigateWasHeld;

        /// <summary>Forgets a press in progress (the window was just shown).</summary>
        public void Reset()
        {
            _nextKey = _nextEdge = _nextNavigate = 0f;
            _navigateScrolled = _navigateWasHeld = false;
        }

        /// <summary>This frame's scroll in map pixels (x to the right, y down).
        /// <paramref name="center"/> is set when the view should return to the party: <c>Home</c>, or the
        /// navigate button released without having scrolled (a click in its dead zone).
        /// <paramref name="keys"/> false leaves the keyboard alone (a text is being typed).</summary>
        public Vector2Int Poll(UiPress navigate, bool keys, out bool center)
        {
            GameInput input = GameInput.Instance;
            float now = Time.unscaledTime;
            var scroll = Vector2Int.zero;
            // Home re-centres on the key's press AND its release (retail 0x562596 has no pressed test).
            center = keys && (input.KeyDown(KeyCode.Home) || input.KeyUp(KeyCode.Home));

            bool keyTick = false;
            if (keys)
            {
                bool left = input.KeyHeld(KeyCode.LeftArrow), right = input.KeyHeld(KeyCode.RightArrow);
                bool up = input.KeyHeld(KeyCode.UpArrow), down = input.KeyHeld(KeyCode.DownArrow);

                // The window's polling: opposite keys cancel out.
                int dx = (right ? 1 : 0) - (left ? 1 : 0), dy = (down ? 1 : 0) - (up ? 1 : 0);
                if (now >= _nextKey && (dx != 0 || dy != 0))
                {
                    _nextKey = now + KeyInterval;
                    scroll += new Vector2Int(dx, dy) * WmapView.KeyStep;
                }

                // Every arrow key message, down or up.
                scroll += new Vector2Int(KeyEdges(input, KeyCode.RightArrow) - KeyEdges(input, KeyCode.LeftArrow),
                    KeyEdges(input, KeyCode.DownArrow) - KeyEdges(input, KeyCode.UpArrow)) * WmapView.KeyStep;

                // The game loop's keyboard scrolling: up before down, left before right.
                int sx = left ? -1 : right ? 1 : 0, sy = up ? -1 : down ? 1 : 0;
                if (now >= _nextEdge && (sx != 0 || sy != 0))
                {
                    keyTick = true;
                    _nextEdge = now + ScrollTick;
                    scroll += new Vector2Int(sx, sy) * WmapView.EdgeStep;
                }
            }

            bool held = navigate && navigate.IsHeld;
            Vector2 mouse = input.PointerPosition;
            RectTransform button = navigate ? (RectTransform)navigate.transform : null;
            if (held)
            {
                if (!_navigateWasHeld) _nextNavigate = 0f; // the press itself is the first "down" message
                if (now >= _nextNavigate)
                {
                    _nextNavigate = now + NavigateInterval;
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(button, mouse, null, out Vector2 local))
                    {
                        int px = Mathf.FloorToInt(local.x - button.rect.xMin), py = Mathf.FloorToInt(button.rect.yMax - local.y);
                        bool dead = px >= DeadZoneX && px < DeadZoneX + DeadZoneWidth
                            && py >= DeadZoneY && py < DeadZoneY + DeadZoneHeight;
                        if (!dead)
                        {
                            // Outside the dead zone the press navigates — even on the zone's far border,
                            // where neither direction test moves the view.
                            _navigateScrolled = true;
                            scroll += new Vector2Int(WmapView.NavigateDirection(px, DeadZoneX, DeadZoneWidth),
                                WmapView.NavigateDirection(py, DeadZoneY, DeadZoneHeight)) * WmapView.EdgeStep;
                        }
                    }
                }
            }
            else if (!keyTick && now >= _nextEdge && input.PointerPresent && mouse.x >= 0 && mouse.y >= 0 && mouse.x < Screen.width && mouse.y < Screen.height)
            {
                // The engine tests the outermost pixel of its 800×600 screen (0x401F50).
                int dx = mouse.x <= 1 ? -1 : mouse.x >= Screen.width - 2 ? 1 : 0;
                int dy = mouse.y <= 1 ? 1 : mouse.y >= Screen.height - 2 ? -1 : 0;
                if (dx != 0 || dy != 0)
                {
                    _nextEdge = now + ScrollTick;
                    scroll += new Vector2Int(dx, dy) * WmapView.EdgeStep;
                }
            }

            // wmap_ui.c:2156-2162: released on the button without having navigated → back to the party.
            if (_navigateWasHeld && !held && !_navigateScrolled
                && RectTransformUtility.RectangleContainsScreenPoint(button, mouse))
                center = true;
            if (!held) _navigateScrolled = false;
            _navigateWasHeld = held;
            return scroll;
        }

        private static int KeyEdges(GameInput input, KeyCode key) => (input.KeyDown(key) ? 1 : 0) + (input.KeyUp(key) ? 1 : 0);
    }
}
