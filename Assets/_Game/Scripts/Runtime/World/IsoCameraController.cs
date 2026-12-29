using ApanasikDI;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Pan/zoom for the orthographic isometric camera so you can view the map at
    /// gameplay scale (~1:1, where the pixel art is crisp) and roam it, instead of
    /// squashing the whole sector into the viewport.
    /// <list type="bullet">
    /// <item>Scroll wheel, = and - — zoom in/out by whole scales, as an option (<see cref="ViewZoom"/>)</item>
    /// <item>Middle- or right-mouse drag — pan</item>
    /// <item>WASD / arrow keys — pan</item>
    /// <item>Pointer against the edge of the screen — the engine's scrolling (<see cref="ViewScroll"/>)</item>
    /// </list>
    /// What the view is centred on stands over the middle of the screen, as in the engine (<see cref="ViewFrame"/>):
    /// the follow, the zoom and the limits go by <see cref="Middle"/>, not by the position of the camera.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class IsoCameraController : MonoBehaviour
    {
        [Inject] private Controls.GameInput _input;
        [Inject] private Controls.InputMap _keys;

        private const float SwipePause = 0.2f; // seconds

        public float KeyboardPanSpeed = 0.4f; // gentle — a tap nudges a couple of tiles, not a screenful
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

        /// <summary>The world shown; without one the edges of the screen do nothing.</summary>
        [System.NonSerialized] public ICameraWorld World;

        /// <summary>The direction the pointer pushes the view in at the edge of the screen, -1 for none.</summary>
        public int EdgeDirection { get; private set; } = -1;

        /// <summary>The view may go no farther that way.</summary>
        public bool IsEdgeBlocked { get; private set; }

        /// <summary>The view stands where the edge of the screen has moved it.</summary>
        public bool IsMovedByEdge => _isMovedByEdge && !Follow;

        /// <summary>The point of the world the view is centred on.</summary>
        public Vector3 Middle => transform.position + Vector3.up * ViewFrame.Rise(_cam.orthographicSize);

        private bool HasWorld => World != null && World.IsThere;

        private bool _isMovedByEdge, _isZoomed;
        private int _screenHeight; // the camera's size was set for
        private float _nextEdgeStep, _nextSwipeStep;

        private Camera _cam;
        private Vector3 _lastMouse;

        private void Awake() => _cam = GetComponent<Camera>();

        /// <summary>Lets the map loader leash the camera to the loaded area.</summary>
        public void SetBounds(Vector2 min, Vector2 max)
        {
            BoundsMin = min; BoundsMax = max; ConstrainToBounds = true;
        }

        /// <summary>The player took a step of a town-map route (engine animation flag 0x80000, set by the
        /// travel button — wmap_ui.c:2201, tested in anim.c:11592-11610): when the walker is more than
        /// 360 of the screen's 800 pixels to the side of the middle of the view, or 180 of its 600 above or
        /// below, the view comes back to it. The engine jumps there; this camera follows, so it is told to
        /// follow again. The same brings back a view that was scrolled at the edge of the screen: the
        /// engine's view never follows a walk, ours does, and a touch of the edge must not lose the character.</summary>
        internal void KeepInView(Transform walker)
        {
            Vector3 at = _cam.WorldToViewportPoint(walker.position);
            if (Mathf.Abs(at.x - 0.5f) > 360f / 800f || Mathf.Abs(at.y - ViewFrame.Middle) > 180f / 600f) Follow = true;
        }

        /// <summary>Immediately centre on the follow target (no lerp) — used after a map transition warps the
        /// player, so the view is already correct behind the loading cover before it lifts.</summary>
        public void SnapToTarget()
        {
            if (!FollowTarget) return;
            Follow = true;
            CentreOn(FollowTarget.position);
        }

        /// <summary>Puts a point of the world in the middle of the view.</summary>
        public void CentreOn(Vector3 point)
        {
            MoveMiddle(point);
            ClampToBounds();
            EnforcePixelPerfect();
        }

        private void MoveMiddle(Vector3 point)
            => transform.position = new Vector3(point.x, point.y - ViewFrame.Rise(_cam.orthographicSize), transform.position.z);

        // Another size leaves the middle of the view where it is, or the character would glide across the screen.
        private void SetSize(float size)
        {
            Vector3 middle = Middle;
            _cam.orthographicSize = size;
            MoveMiddle(middle);
        }

        private void Update()
        {
            if (_cam == null || !_cam.orthographic) return;
            KeepScale();

            if (IsInputLocked)
            {
                _lastMouse = _input.PointerPosition; // a drag still held when the lock lifts must not jump
            }
            else
            {
                int steps = _input.ScrollSteps;
                if (steps != 0 && Controls.PointerUi.IsOverUi(_input)) steps = 0; // there the wheel is for the interface
                if (steps != 0 && _input.IsSwipe) steps = StepOfSwipe(steps);
                if (_keys.Down(Controls.GameAction.ZoomIn)) steps++;
                if (_keys.Down(Controls.GameAction.ZoomOut)) steps--;
                if (steps != 0 && IsZoomEnabled) Zoom(steps);

                if (_keys.Down(Controls.GameAction.RecenterCamera)) Follow = true; // re-attach to the player

                Vector2 pan = _input.Pan;
                float h = pan.x, v = pan.y;
                if (h != 0f || v != 0f)
                {
                    Follow = _isMovedByEdge = false; // manual pan = free-look; detach until re-centred
                    transform.position += new Vector3(h, v, 0f) * (KeyboardPanSpeed * _cam.orthographicSize * Time.deltaTime);
                }

                // Drag-pan: keep the world point under the cursor fixed.
                bool dragDown = _input.Down(Controls.PointerButton.Tertiary) || _input.Down(Controls.PointerButton.Secondary);
                bool dragHeld = _input.Held(Controls.PointerButton.Tertiary) || _input.Held(Controls.PointerButton.Secondary);
                if (dragDown)
                {
                    _lastMouse = _input.PointerPosition;
                }
                else if (dragHeld)
                {
                    Follow = _isMovedByEdge = false;
                    Vector3 delta = _cam.ScreenToWorldPoint(_lastMouse) - _cam.ScreenToWorldPoint(_input.PointerPosition);
                    transform.position += new Vector3(delta.x, delta.y, 0f);
                    _lastMouse = _input.PointerPosition;
                }
                ScrollAtEdge(dragHeld ? Vector2Int.zero : Controls.ScreenEdge.UnderPointer(_input));
            }
            if (IsInputLocked) EdgeDirection = -1;
            if (_isZoomed && !IsZoomEnabled) ShowActualSize(); // the option was switched off

            // Smoothly track the player (frame-rate independent), unless free-looking.
            if (Follow && FollowTarget != null)
            {
                float k = 1f - Mathf.Exp(-FollowLerp * Time.deltaTime);
                MoveMiddle(Vector3.Lerp(Middle, FollowTarget.position, k));
            }

            ClampToBounds();
            EnforcePixelPerfect();
        }

        // A trackpad turns by fractions and goes on when the fingers have left it: a level, and a pause before the next.
        private int StepOfSwipe(int steps)
        {
            if (Time.unscaledTime < _nextSwipeStep) return 0;
            _nextSwipeStep = Time.unscaledTime + SwipePause;
            return steps > 0 ? 1 : -1;
        }

        private bool IsZoomEnabled => HasWorld && World.Gameplay.WorldViewZoom;

        // Anchored on the middle of the view, so that it cannot drift to a different area. (Zooming about the
        // cursor was unreliable in the editor — the Game view's fixed render resolution vs the smaller window
        // makes the cursor's world position drift.)
        private void Zoom(int steps)
        {
            int level = ViewZoom.LevelOf(ScaleOf(_cam.orthographicSize)), step = steps > 0 ? 1 : -1;
            for (int i = Mathf.Abs(steps); i > 0; i--)
            {
                float size = SizeAt(ViewZoom.Scale(level + step));
                if (step > 0 ? size < MinOrthoSize : IsTooWide(size)) break;
                level += step;
                SetSize(size);
                _isZoomed = true;
            }
        }

        // How many tiles away the farthest corner of the view would be, along an axis of the map: farther than
        // what is loaded around the character is the void.
        private bool IsTooWide(float size)
        {
            float halfWidth = size * _cam.aspect * PixelsPerUnit, below = (size + ViewFrame.Rise(size)) * PixelsPerUnit;
            float reach = (halfWidth / IsoProjection.HalfWidth + below / IsoProjection.HalfHeight) / 2f;
            return size > MaxOrthoSize || (HasWorld && reach > World.SectorRadius * SectorTerrain.Size);
        }

        // Another resolution shows more or less of the world, not a larger or smaller one: a pixel of the art
        // keeps its number of screen pixels, unless half the size would now show too much.
        private void KeepScale()
        {
            int height = Screen.height;
            if (height == _screenHeight || height <= 0) return;
            if (_screenHeight > 0) SetSize(_cam.orthographicSize * height / _screenHeight);
            _screenHeight = height;
            if (_isZoomed && ScaleOf(_cam.orthographicSize) < 0.99f && IsTooWide(_cam.orthographicSize)) ShowActualSize();
        }

        private void ShowActualSize()
        {
            _isZoomed = false;
            SetSize(SizeAt(1f));
        }

        // Screen pixels for one pixel of the art at a camera size, and the size for a scale.
        private float ScaleOf(float size) => Screen.height / (2f * size * PixelsPerUnit);

        private float SizeAt(float scale) => Screen.height / (2f * scale * PixelsPerUnit);

        // scroll_start (scroll.c, 0x40E0A0): steps on a clock of their own, no farther from the player's
        // character than its Perception allows; the pointer shows the way (documentation_unity/controls.md).
        private void ScrollAtEdge(Vector2Int edge)
        {
            if (edge == Vector2Int.zero || !HasWorld || !World.Player || !World.CanScrollAtEdge)
            {
                EdgeDirection = -1;
                return;
            }
            if (Time.unscaledTime < _nextEdgeStep) return;
            _nextEdgeStep = Time.unscaledTime + ViewScroll.Interval;

            Vector3 offset = (Middle - World.Player.transform.position) * PixelsPerUnit;
            ViewScroll.Step step = ViewScroll.Take(ViewScroll.DirectionOf(edge.x, edge.y),
                Mathf.RoundToInt(offset.x), Mathf.RoundToInt(-offset.y) - ViewFrame.ScrollRise, World.GetScrollDistance());
            EdgeDirection = step.Direction;
            IsEdgeBlocked = step.IsBlocked;
            if (step.IsBlocked) return;
            Follow = false;
            _isMovedByEdge = true;
            transform.position += IsoProjection.ScreenOffset(step.X, step.Y, PixelsPerUnit);
        }

        // Keep the middle of the view over the map so panning can't fly off into the void. Deliberately
        // simple — just clamps the middle to the map's bounds, never repositions on zoom — so zoom
        // stays anchored and never snaps.
        private void ClampToBounds()
        {
            if (!ConstrainToBounds) return;
            Vector3 middle = Middle;
            middle.x = Mathf.Clamp(middle.x, BoundsMin.x, BoundsMax.x);
            middle.y = Mathf.Clamp(middle.y, BoundsMin.y, BoundsMax.y);
            MoveMiddle(middle);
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
            float size = h / (2f * scale * PixelsPerUnit);
            if (size != _cam.orthographicSize) SetSize(size);

            float worldPerPixel = 1f / (scale * PixelsPerUnit);
            Vector3 p = transform.position;
            p.x = Mathf.Round(p.x / worldPerPixel) * worldPerPixel;
            p.y = Mathf.Round(p.y / worldPerPixel) * worldPerPixel;
            transform.position = p;
        }
    }
}
