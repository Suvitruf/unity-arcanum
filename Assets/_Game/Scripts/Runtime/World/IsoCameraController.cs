using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Pan/zoom for the orthographic isometric camera so you can view the map at
    /// gameplay scale (~1:1, where the pixel art is crisp) and roam it, instead of
    /// squashing the whole sector into the viewport.
    /// <list type="bullet">
    /// <item>Scroll wheel — zoom in/out</item>
    /// <item>Middle- or right-mouse drag — pan</item>
    /// <item>WASD / arrow keys — pan</item>
    /// </list>
    /// Uses the legacy Input API (project's active input handler is "Both").
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class IsoCameraController : MonoBehaviour
    {
        public float KeyboardPanSpeed = 0.4f; // gentle — a tap nudges a couple of tiles, not a screenful
        public float ZoomStep = 0.1f;
        public float MinOrthoSize = 3f;
        public float MaxOrthoSize = 40f;
        public float PixelsPerUnit = 100f;    // must match the sprites' PPU for pixel-perfect snapping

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
                float scroll = input.Scroll;
                if (Mathf.Abs(scroll) > 0.001f)
                {
                    // Centre-anchored zoom: change ONLY the size, never the position. The screen
                    // centre stays locked on the same world point, so the view can never drift
                    // sideways to a different area as you zoom. (Cursor-anchored zoom was unreliable
                    // in the editor — the Game view's fixed render resolution vs the smaller window
                    // makes the cursor's world position drift, so the camera wandered.)
                    float step = Mathf.Clamp(scroll, -1f, 1f) * ZoomStep;
                    _cam.orthographicSize = Mathf.Clamp(_cam.orthographicSize * (1f - step), MinOrthoSize, MaxOrthoSize);
                }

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
            float scale = h / (2f * _cam.orthographicSize * PixelsPerUnit);
            scale = scale >= 1f
                ? Mathf.Round(scale)                          // integer up-scale
                : 1f / Mathf.Max(1f, Mathf.Round(1f / scale)); // integer down-scale
            _cam.orthographicSize = h / (2f * scale * PixelsPerUnit);

            float worldPerPixel = 1f / (scale * PixelsPerUnit);
            Vector3 p = transform.position;
            p.x = Mathf.Round(p.x / worldPerPixel) * worldPerPixel;
            p.y = Mathf.Round(p.y / worldPerPixel) * worldPerPixel;
            transform.position = p;
        }
    }
}
