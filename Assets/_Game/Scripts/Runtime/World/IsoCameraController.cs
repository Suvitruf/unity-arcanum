using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Pan/zoom for the orthographic isometric camera so you can view the map at
    /// gameplay scale (~1:1, where the pixel art is crisp) and roam it, instead of
    /// squashing the whole sector into the viewport.
    /// <list type="bullet">
    /// <item>Scroll wheel, trackpad scroll, = and - — zoom in/out one whole level</item>
    /// <item>Middle- or right-mouse drag — pan</item>
    /// <item>WASD / arrow keys — pan</item>
    /// </list>
    /// Uses the legacy Input API (project's active input handler is "Both").
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class IsoCameraController : MonoBehaviour
    {
        public float KeyboardPanSpeed = 0.4f; // gentle — a tap nudges a couple of tiles, not a screenful
        public float MinOrthoSize = 3f;
        public float MaxOrthoSize = 40f;
        public float PixelsPerUnit = 100f;    // must match the sprites' PPU for pixel-perfect snapping

        private const float ScrollIdleSeconds = 0.15f;
        private const float ZoomPauseSeconds = 0.2f;

        [Header("Follow (the map loader points this at the player)")]
        [Tooltip("Camera smoothly tracks this transform. Manual pan (drag / WASD) detaches it; press Re-centre Key to re-attach.")]
        public Transform FollowTarget;
        public bool Follow = true;
        [Tooltip("Higher = snappier Follow. Frame-rate independent.")]
        public float FollowLerp = 10f;

        [Header("Bounds (set by the map loader; keeps the camera over the map)")]
        public bool ConstrainToBounds;
        public Vector2 BoundsMin;
        public Vector2 BoundsMax;

        /// <summary>Set while a window that takes the same input (the map: drag, wheel, arrow keys) is
        /// open, so the camera stays put behind it. The follow / bounds logic keeps running.</summary>
        [System.NonSerialized] public bool IsInputLocked;

        private float _scrollSum;
        private float _lastScrollTime = float.NegativeInfinity;
        private float _nextZoomTime;

        private Camera _cam;
        private Vector3 _lastMouse;

        private void Awake() => _cam = GetComponent<Camera>();

        /// <summary>Lets the map loader leash the camera to the loaded area.</summary>
        public void SetBounds(Vector2 min, Vector2 max)
        {
            BoundsMin = min; BoundsMax = max; ConstrainToBounds = true;
        }

        /// <summary>Immediately centre on the follow target (no lerp) — used after a map transition warps the
        /// player, so the view is already correct behind the loading cover before it lifts.</summary>
        public void SnapToTarget()
        {
            if (!FollowTarget) return;
            Follow = true;
            Vector3 p = transform.position;
            p.x = FollowTarget.position.x; p.y = FollowTarget.position.y;
            transform.position = p;
            ClampToBounds();
            EnforcePixelPerfect();
        }

        private void Update()
        {
            if (_cam == null || !_cam.orthographic) return;

            Controls.GameInput input = Controls.GameInput.Instance;
            if (IsInputLocked)
            {
                _lastMouse = input.PointerPosition; // a drag still held when the lock lifts must not jump
            }
            else
            {
                int zoom = ScrollZoom(input.Scroll);
                if (zoom == 0 && Controls.InputMap.Instance.Down(Controls.GameAction.ZoomIn)) zoom = 1;
                else if (zoom == 0 && Controls.InputMap.Instance.Down(Controls.GameAction.ZoomOut)) zoom = -1;
                if (zoom != 0) StepZoom(zoom);

                if (Controls.InputMap.Instance.Down(Controls.GameAction.RecenterCamera)) Follow = true; // re-attach to the player

                Vector2 pan = input.Pan;
                float h = pan.x, v = pan.y;
                if (h != 0f || v != 0f)
                {
                    Follow = false; // manual pan = free-look; detach until re-centred
                    transform.position += new Vector3(h, v, 0f) * (KeyboardPanSpeed * _cam.orthographicSize * Time.deltaTime);
                }

                // Drag-pan: keep the world point under the cursor fixed.
                bool dragDown = input.Down(Controls.PointerButton.Tertiary) || input.Down(Controls.PointerButton.Secondary);
                bool dragHeld = input.Held(Controls.PointerButton.Tertiary) || input.Held(Controls.PointerButton.Secondary);
                if (dragDown)
                {
                    _lastMouse = input.PointerPosition;
                }
                else if (dragHeld)
                {
                    Follow = false;
                    Vector3 delta = _cam.ScreenToWorldPoint(_lastMouse) - _cam.ScreenToWorldPoint(input.PointerPosition);
                    transform.position += new Vector3(delta.x, delta.y, 0f);
                    _lastMouse = input.PointerPosition;
                }
            }

            // Smoothly track the player (frame-rate independent), unless free-looking.
            if (Follow && FollowTarget != null)
            {
                float k = 1f - Mathf.Exp(-FollowLerp * Time.deltaTime);
                Vector3 p = transform.position;
                p.x = Mathf.Lerp(p.x, FollowTarget.position.x, k);
                p.y = Mathf.Lerp(p.y, FollowTarget.position.y, k);
                transform.position = p;
            }

            ClampToBounds();
            EnforcePixelPerfect();
        }

        // Keep the camera centre over the map so panning can't fly off into the void. Deliberately
        // simple — just clamps the centre to the map's bounds, never repositions on zoom — so zoom
        // stays purely centre-anchored and never snaps.
        private void ClampToBounds()
        {
            if (!ConstrainToBounds) return;
            Vector3 p = transform.position;
            p.x = Mathf.Clamp(p.x, BoundsMin.x, BoundsMax.x);
            p.y = Mathf.Clamp(p.y, BoundsMin.y, BoundsMax.y);
            transform.position = p;
        }

        // Wheel notches and trackpad swipes pile up until they add to a full notch, then move one zoom
        // level; the pause after a step keeps a swipe's long tail from running through every level.
        private int ScrollZoom(float scroll)
        {
            if (Time.unscaledTime > _lastScrollTime + ScrollIdleSeconds) _scrollSum = 0f;
            if (Mathf.Abs(scroll) > 0.001f)
            {
                _lastScrollTime = Time.unscaledTime;
                _scrollSum += scroll;
            }
            if (Mathf.Abs(_scrollSum) < 1f || Time.unscaledTime < _nextZoomTime) return 0;
            int direction = _scrollSum > 0f ? 1 : -1;
            _scrollSum = 0f;
            _nextZoomTime = Time.unscaledTime + ZoomPauseSeconds;
            return direction;
        }

        // One whole zoom level in or out, centred on the screen. Pixel-perfect rounding keeps the result whole.
        private void StepZoom(int direction)
        {
            float h = Screen.height;
            if (h <= 0f || PixelsPerUnit <= 0f) return;
            float scale = PixelPerfectZoom.Step(h / (2f * _cam.orthographicSize * PixelsPerUnit), direction);
            _cam.orthographicSize = Mathf.Clamp(h / (2f * scale * PixelsPerUnit), MinOrthoSize, MaxOrthoSize);
        }

        // Pixel-perfect rendering needs BOTH:
        //  1. an integer scale (whole screen-pixels per texel) — otherwise every sprite is
        //     fractionally resampled and the map "crawls"/changes as the camera moves, even by
        //     a whole pixel. So we snap the zoom to integer up-scales (1×,2×,3×) or 1/integer
        //     down-scales (1/2,1/3) — zoom becomes stepped, but always exact.
        //  2. a whole-pixel camera position — so panning shifts the scene by whole pixels.
        private void EnforcePixelPerfect()
        {
            float h = Screen.height;
            if (h <= 0f || PixelsPerUnit <= 0f) return;

            // scale = screen pixels per sprite texel at the current zoom.
            float scale = PixelPerfectZoom.Snap(h / (2f * _cam.orthographicSize * PixelsPerUnit));
            _cam.orthographicSize = h / (2f * scale * PixelsPerUnit);

            float worldPerPixel = 1f / (scale * PixelsPerUnit);
            Vector3 p = transform.position;
            p.x = Mathf.Round(p.x / worldPerPixel) * worldPerPixel;
            p.y = Mathf.Round(p.y / worldPerPixel) * worldPerPixel;
            transform.position = p;
        }
    }
}
