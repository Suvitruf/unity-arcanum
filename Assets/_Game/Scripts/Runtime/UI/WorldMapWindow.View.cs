using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.World;
using Arcanum.Runtime.Controls;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The world map's two views and how they move (engine <c>wmap_ui.c</c>).
    /// <para><b>World</b> — the overland picture 1:1 in the canvas, scrolled in whole pixels and never
    /// past the picture: arrow keys, screen edges, the navigate button and <c>Home</c>
    /// (<see cref="MapScrollInput"/>), and the cursor near the canvas edge while a just-plotted waypoint
    /// is still held (<c>sub_562AF0</c>). The engine has no zoom; the mouse-wheel zoom here is the
    /// <c>GameplaySettings.WorldMapZoom</c> option (<see cref="WmapZoom"/>), and with it off — or at its
    /// level 0 — every number below is the engine's.</para>
    /// <para><b>Continent</b> — the 365×365 overview (<c>ZoomedName:</c> of <c>WorldMap/WorldMap.mes</c>)
    /// with a red dot per known place, a yellow one on the place learned last and a green one on the
    /// party (<c>sub_565230</c>). A click on it goes to the world view centred there — unless the party
    /// stands in a town, where the engine offers the town map and this picture only. With the zoom
    /// option the picture is the far end of the zoom: the wheel turned up over it opens the world view
    /// at its widest (from a town too, to look only), and turned down there comes back.</para>
    /// </summary>
    public sealed partial class WorldMapWindow
    {
        /// <summary>The engine's WMAP_UI_MODE_WORLD and WMAP_UI_MODE_CONTINENT.</summary>
        public enum MapMode
        {
            World,
            Continent,
        }

        private const float HoldRepeat = 0.25f; // a held button's "down" message repeats every 250 ms
        private static readonly Color32 NoteDot = new Color32(255, 0, 0, 255);     // 2×2, every note
        private static readonly Color32 NewPlaceDot = new Color32(255, 255, 0, 255); // 5×5, last area learned
        private static readonly Color32 PartyDot = new Color32(0, 255, 0, 255);     // 3×3

        [Tooltip("The 365×365 continent picture, inside the viewport at the engine's {218,52}.")]
        [SerializeField] private RawImage ContinentImage;

        private static readonly Vector3[] Corners = new Vector3[4];
        private readonly MapScrollInput _scroll = new MapScrollInput();
        private MapMode _mode;
        private Vector2Int _offset;            // the map pixel at the canvas's top-left corner
        private int _zoomLevel;                // the optional zoom; 0 = the engine's 1:1
        private float _zoom = 1f;
        private bool _holding;                 // WMAP_UI_STATE_1: the left button is still down on a waypoint
        private Vector2 _holdMouse;
        private float _nextHoldRepeat;
        private Canvas _mapCanvas;             // the window's canvas, for the drag's screen-to-canvas scale
        private bool _rightDragging;
        private Vector2 _rightDragLast, _dragRemainder;
        private Texture2D _continent;          // the overview with the dots painted in
        private Color32[] _continentPicture;   // the overview alone, rows bottom-up
        private Color32[] _continentPixels;
        private int _continentWidth, _continentHeight;
        private bool _continentMissing;

        public MapMode Mode => _mode;

        /// <summary>The map pixel at the canvas's top-left corner (engine <c>field_34</c> / <c>field_38</c>).</summary>
        public Vector2Int ScrollOffset => _offset;

        /// <summary>The optional zoom's level (0 = the engine's 1:1 view) and its scale.</summary>
        public int ZoomLevel => _zoomLevel;

        public float Zoom => _zoom;

        /// <summary>The map canvas on the screen, in pixels from the bottom-left corner (probes aim the
        /// pointer with it).</summary>
        public Rect CanvasScreenRect
        {
            get
            {
                Viewport.GetWorldCorners(Corners);
                return new Rect(Corners[0].x, Corners[0].y, Corners[2].x - Corners[0].x, Corners[2].y - Corners[0].y);
            }
        }

        private int ViewWidth => Mathf.RoundToInt(Viewport.rect.width);

        private int ViewHeight => Mathf.RoundToInt(Viewport.rect.height);

        // The canvas in map pixels: the canvas itself unless the view is zoomed.
        private int SpanWidth => WmapZoom.ViewSpan(ViewWidth, _zoom);

        private int SpanHeight => WmapZoom.ViewSpan(ViewHeight, _zoom);

        private bool ZoomEnabled => _demo && _demo.Gameplay.WorldMapZoom;

        // The level the zoom stops at on the way out: the map just covers the canvas.
        private int WidestLevel
            => _model == null ? 0 : WmapZoom.WidestLevel(ViewWidth, ViewHeight, _model.PixelWidth, _model.PixelHeight);

        // ── modes (wmap_ui_mode_set, 0x562B70) ─────────────────────────────────────────────────────────

        /// <summary>Switches the view (wmap_ui_mode_set, retail 0x562B70). The engine returns to its normal
        /// state first, so a view button calls a journey off — also the button of the view that is
        /// already up. The continent view needs its picture ("The World Map is not available."
        /// otherwise).</summary>
        public void SetMode(MapMode mode)
        {
            if (_model == null) return;
            LeaveJourney();
            SetQuill(false);
            _holding = false;
            if (_mode == mode) return;
            if (mode == MapMode.Continent && !LoadContinent())
            {
                SetFeedback(_townMaps?.Text?.Get(UnavailableLine));
                return;
            }
            _mode = mode;
            ApplyMode();
        }

        // wmap_ui.c:2137-2149: Map View is the world mode, or the town map when the party stands in one.
        private void OnMapViewPressed()
        {
            if (!InTown)
            {
                SetMode(MapMode.World);
                return;
            }
            if (_windows) _windows.SwitchWindow<LocalMapWindow>(this);
        }

        // The Z key (retail 0x562540-0x562591): to the continent view, and from it back to the map view —
        // the world mode, or the town map when the party stands in one (arcanum-ce drops the town case).
        // While travelling the key does nothing.
        private void ToggleContinent()
        {
            if (_moving) return;
            if (_mode != MapMode.Continent) SetMode(MapMode.Continent);
            else OnMapViewPressed();
        }

        private void ApplyMode()
        {
            bool world = _mode == MapMode.World;
            if (Content) Content.gameObject.SetActive(world);
            if (ContinentImage) ContinentImage.gameObject.SetActive(!world);
            // The travel button exists only where a route can be plotted (wmap_ui.c:2541-2567).
            if (TravelButton) TravelButton.gameObject.SetActive(world && CanPlot);
            if (QuillButton) QuillButton.gameObject.SetActive(world && NotesEnabled && _teleportPick == null);
            if (!world) DrawContinent();
            _hoverArea = -1;
            RefreshCoords();
        }

        // ── scrolling (wmap_ui_scroll_internal, 0x563790) ──────────────────────────────────────────────

        private void HandleScrolling(bool keys)
        {
            Vector2Int scroll = _scroll.Poll(_input, NavigateButton, keys, out bool center);
            if (center) CenterOnPlayer();
            if (scroll != Vector2Int.zero) ScrollBy(WmapZoom.ScrollStep(scroll.x, _zoom), WmapZoom.ScrollStep(scroll.y, _zoom));
            HandleRightDrag();
        }

        /// <summary>Scrolls the world view by whole map pixels (x to the right, y down).</summary>
        public void ScrollBy(int dx, int dy) => SetOffset(_offset + new Vector2Int(dx, dy));

        /// <summary>Centres the world view on the party (engine <c>sub_563590</c>; <c>Home</c>, a click on
        /// the navigate button, and every open).</summary>
        public void CenterOnPlayer() => CenterOn(PlayerMapPixel);

        private void CenterOn(Vector2Int pixel)
        {
            if (_model == null) return;
            SetOffset(new Vector2Int(pixel.x - SpanWidth / 2, pixel.y - SpanHeight / 2));
        }

        private void SetOffset(Vector2Int offset)
        {
            if (_model == null) return;
            _offset = new Vector2Int(WmapView.ClampOffset(offset.x, SpanWidth, _model.PixelWidth),
                WmapView.ClampOffset(offset.y, SpanHeight, _model.PixelHeight));
            Content.anchoredPosition = new Vector2(-_offset.x, _offset.y) * _zoom;
        }

        // ── the optional zoom (not in the engine: GameplaySettings.WorldMapZoom) ───────────────────────

        /// <summary>Sets the zoom level, keeping the middle of the canvas in place. Without the option the
        /// level is always 0, the engine's view.</summary>
        public void SetZoomLevel(int level) => SetZoomLevel(level, new Vector2(ViewWidth, ViewHeight) / 2f);

        // canvasPoint: pixels from the canvas's top-left corner; the map point under it stays there.
        private void SetZoomLevel(int level, Vector2 canvasPoint)
        {
            if (_model == null) return;
            level = ZoomEnabled ? Mathf.Clamp(level, WidestLevel, WmapZoom.MaxLevel) : 0;
            float zoom = WmapZoom.Factor(level, ViewWidth, ViewHeight, _model.PixelWidth, _model.PixelHeight);
            Vector2 anchor = _offset + canvasPoint / _zoom;
            _zoomLevel = level;
            _zoom = zoom;
            Content.localScale = new Vector3(zoom, zoom, 1f);
            ApplyMarkScale();
            SetOffset(Vector2Int.RoundToInt(anchor - canvasPoint / zoom));
        }

        // Only the picture zooms: the marks on it (areas and their names, notes, waypoints, the party)
        // keep their size on screen, and the route line its one pixel.
        private Vector3 MarkScale => new Vector3(1f / _zoom, 1f / _zoom, 1f);

        private Vector3 LineScale => new Vector3(1f, 1f / _zoom, 1f);

        private void ApplyMarkScale()
        {
            Vector3 scale = MarkScale, line = LineScale;
            foreach (KeyValuePair<int, GameObject> marker in _areaMarkers)
                if (marker.Value) marker.Value.transform.localScale = scale;
            foreach (GameObject note in _noteMarkers)
                if (note) note.transform.localScale = scale;
            foreach (RectTransform waypoint in _markers)
                if (waypoint) waypoint.localScale = scale;
            foreach (RectTransform leg in _lines)
                if (leg) leg.localScale = line;
            if (_playerToken) _playerToken.localScale = scale;
            if (_newLocation) _newLocation.localScale = scale;
        }

        // The mouse wheel over the map zooms about the cursor.
        private void HandleZoom()
        {
            if (!ZoomEnabled) return;
            int steps = _input.ScrollSteps;
            if (steps == 0) return;
            Vector2 mouse = _input.PointerPosition;
            if (!RectTransformUtility.RectangleContainsScreenPoint(Viewport, mouse)) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Viewport, mouse, null, out Vector2 local)) return;
            var point = new Vector2(local.x - Viewport.rect.xMin, Viewport.rect.yMax - local.y);
            for (int i = Mathf.Abs(steps); i > 0; i--) WheelZoom(steps > 0, point);
        }

        /// <summary>One notch of the wheel over the middle of the world view (probes).</summary>
        public void WheelZoom(bool closer) => WheelZoom(closer, new Vector2(ViewWidth, ViewHeight) / 2f);

        // One notch of the wheel in the world view, about a canvas point. Turned down at the widest
        // level it goes on to the continent view, the whole map at once.
        private void WheelZoom(bool closer, Vector2 canvasPoint)
        {
            if (!ZoomEnabled || _mode != MapMode.World || _model == null) return;
            if (!closer && _zoomLevel <= WidestLevel)
            {
                if (LoadContinent()) SetMode(MapMode.Continent);
                return;
            }
            SetZoomLevel(_zoomLevel + (closer ? 1 : -1), canvasPoint);
        }

        // WMAP_UI_STATE_1 (wmap_ui.c:1843-1856, 2049-2057): while the button that plotted a waypoint stays
        // down, every mouse move — and the button's 250 ms repeat — with the cursor within 23 px of the
        // canvas edge scrolls the map 50 px that way (50 px on screen when the view is zoomed).
        private void BeginHold(Vector2 mouse)
        {
            _holding = true;
            _holdMouse = mouse;
            _nextHoldRepeat = Time.unscaledTime + HoldRepeat;
        }

        private void Hold(Vector2 mouse)
        {
            if (!_input.Held(PointerButton.Primary))
            {
                _holding = false;
                ReleaseWaypoint(); // leaving WMAP_UI_STATE_1 runs sub_564940
                return;
            }
            float now = Time.unscaledTime;
            if (mouse == _holdMouse && now < _nextHoldRepeat) return;
            _holdMouse = mouse;
            _nextHoldRepeat = now + HoldRepeat;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Viewport, mouse, null, out Vector2 local)) return;
            int x = Mathf.FloorToInt(local.x - Viewport.rect.xMin), y = Mathf.FloorToInt(Viewport.rect.yMax - local.y);
            // Only with the cursor inside the canvas (retail 0x562018; arcanum-ce lost the test).
            if (x < 0 || y < 0 || x >= ViewWidth || y >= ViewHeight) return;
            int dx = WmapView.HoldDirection(x, 0, ViewWidth), dy = WmapView.HoldDirection(y, 0, ViewHeight);
            int step = WmapZoom.ScrollStep(WmapView.HoldStep, _zoom);
            if (dx != 0 || dy != 0) ScrollBy(dx * step, dy * step);
        }

        // Not in the engine (recorded in documentation_unity/gameplay-options.md): holding the right button over
        // the map drags it with the cursor.
        private void HandleRightDrag()
        {
            Vector2 mouse = _input.PointerPosition;
            if (_input.Down(PointerButton.Secondary))
            {
                _rightDragging = RectTransformUtility.RectangleContainsScreenPoint(Viewport, mouse);
                _rightDragLast = mouse;
                _dragRemainder = Vector2.zero;
            }
            if (!_input.Held(PointerButton.Secondary)) _rightDragging = false;
            if (!_rightDragging) return;
            float scale = (_mapCanvas && _mapCanvas.scaleFactor > 0f ? _mapCanvas.scaleFactor : 1f) * _zoom;
            Vector2 delta = mouse - _rightDragLast;
            _rightDragLast = mouse;
            _dragRemainder += new Vector2(-delta.x, delta.y) / scale; // screen y is up, map y is down
            int dx = (int)_dragRemainder.x, dy = (int)_dragRemainder.y;
            if (dx == 0 && dy == 0) return;
            _dragRemainder -= new Vector2(dx, dy);
            ScrollBy(dx, dy);
        }

        // The cursor's world-map pixel (engine sub_563AC0); false outside the canvas.
        private bool TryMapPixel(Vector2 screen, out Vector2Int pixel)
        {
            pixel = default;
            if (_model == null || !RectTransformUtility.RectangleContainsScreenPoint(Viewport, screen)) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Viewport, screen, null, out Vector2 local)) return false;
            pixel = new Vector2Int(Mathf.FloorToInt((local.x - Viewport.rect.xMin) / _zoom) + _offset.x,
                Mathf.FloorToInt((Viewport.rect.yMax - local.y) / _zoom) + _offset.y);
            return true;
        }

        // ── the continent view ─────────────────────────────────────────────────────────────────────────

        // wmap_ui.c:1948-1960 and :2061-2083: the cursor shows its map coordinate and the description of
        // a known place within 20 map pixels; a left click (button up) on the picture goes to the world
        // view centred there — not from a town.
        private void HandleContinent()
        {
            if (!TryContinentPixel(_input.PointerPosition, out Vector2Int picture)) return;
            var pixel = new Vector2Int(WmapView.ContinentToMap(picture.x, _model.PixelWidth),
                WmapView.ContinentToMap(picture.y, _model.PixelHeight));
            if (pixel != _townMaps.CursorCoords)
            {
                _townMaps.CursorCoords = pixel;
                RefreshCoords();
            }
            HoverArea(pixel, WmapView.ContinentHitHalfSize);
            if (_input.Up(PointerButton.Primary)) ContinentClick(picture.x, picture.y);
            else if (ZoomEnabled && _input.ScrollSteps > 0) ContinentZoomIn(picture.x, picture.y);
        }

        /// <summary>A left click on the continent picture at one of its pixels (from the top-left).</summary>
        public void ContinentClick(int x, int y)
        {
            if (_mode != MapMode.Continent || _model == null || InTown || _moving) return;
            var pixel = new Vector2Int(WmapView.ContinentToMap(x, _model.PixelWidth),
                WmapView.ContinentToMap(y, _model.PixelHeight));
            SetMode(MapMode.World);
            CenterOn(pixel);
        }

        /// <summary>The wheel turned up over one of the continent picture's pixels, with the zoom option
        /// on (not in the engine): the world view at its widest, centred there. Unlike the click this
        /// also works from a town — the world view is then for looking only, no route can be plotted
        /// (<see cref="CanPlot"/>) and Map View still leads back to the town map.</summary>
        public void ContinentZoomIn(int x, int y)
        {
            if (_mode != MapMode.Continent || _model == null || !ZoomEnabled || _moving) return;
            var pixel = new Vector2Int(WmapView.ContinentToMap(x, _model.PixelWidth),
                WmapView.ContinentToMap(y, _model.PixelHeight));
            SetMode(MapMode.World);
            SetZoomLevel(WidestLevel);
            CenterOn(pixel);
        }

        private bool TryContinentPixel(Vector2 screen, out Vector2Int pixel)
        {
            pixel = default;
            if (!ContinentImage) return false;
            RectTransform rt = ContinentImage.rectTransform;
            if (!RectTransformUtility.RectangleContainsScreenPoint(rt, screen)) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, screen, null, out Vector2 local)) return false;
            pixel = new Vector2Int(Mathf.FloorToInt(local.x - rt.rect.xMin), Mathf.FloorToInt(rt.rect.yMax - local.y));
            return true;
        }

        private bool LoadContinent()
        {
            if (_continentPicture != null) return true;
            if (_continentMissing || _model == null || _vfs == null || !ContinentImage) return false;
            string path = string.IsNullOrEmpty(_model.Info.ZoomedName) ? null : _model.Info.ZoomedPath;
            if (path == null || !_vfs.Exists(path))
            {
                _continentMissing = true;
                return false;
            }
            BmpImage picture;
            try
            {
                picture = BmpReader.Read(_vfs.ReadAllBytes(path));
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"WorldMapWindow: {path}: {e.Message}", this);
                _continentMissing = true;
                return false;
            }
            _continentWidth = picture.Width;
            _continentHeight = picture.Height;
            _continentPicture = new Color32[picture.Width * picture.Height];
            for (int i = 0; i < _continentPicture.Length; i++)
                _continentPicture[i] = new Color32(picture.Rgba[i * 4], picture.Rgba[i * 4 + 1], picture.Rgba[i * 4 + 2], 255);
            _continentPixels = new Color32[_continentPicture.Length];
            _continent = new Texture2D(picture.Width, picture.Height, TextureFormat.RGBA32, mipChain: false)
            {
                name = "WorldMapContinent",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            ContinentImage.texture = _continent;
            return true;
        }

        private void ForgetContinent()
        {
            if (ContinentImage) ContinentImage.texture = null;
            if (_continent) Destroy(_continent);
            _continent = null;
            _continentPicture = _continentPixels = null;
        }

        // sub_565230 (0x565230): the picture, a 2×2 red square per note of the world map (the known
        // areas, and the player's own notes when that option is on), a 5×5 yellow one on the area
        // learned last, a 3×3 green one on the party.
        private void DrawContinent()
        {
            if (!LoadContinent()) return;
            System.Array.Copy(_continentPicture, _continentPixels, _continentPicture.Length);
            foreach (Area a in _model.Areas.Areas)
            {
                if (a.Id == 0 || string.IsNullOrEmpty(a.Name)) continue;
                if (_demo != null && !_demo.IsAreaKnown(a.Id)) continue;
                Dot(MapPixelOf(a.TileX, a.TileY), 0, 2, NoteDot);
            }
            if (NotesEnabled)
                foreach (MapNote note in _townMaps.WorldMapNotes.Notes)
                    Dot(new Vector2Int(note.X, note.Y), 0, 2, NoteDot);
            int last = _areas?.LastKnown ?? 0;
            if (last != 0 && _model.Areas.TryGet(last, out Area place))
                Dot(MapPixelOf(place.TileX, place.TileY), -1, 5, NewPlaceDot);
            Dot(PlayerMapPixel, 0, 3, PartyDot);
            _continent.SetPixels32(_continentPixels);
            _continent.Apply(updateMipmaps: false);
        }

        // A filled square at a world-map pixel scaled onto the picture (sub_5656B0), clipped to it.
        private void Dot(Vector2Int mapPixel, int shift, int size, Color32 color)
        {
            int left = WmapView.MapToContinent(mapPixel.x, _model.PixelWidth) + shift;
            int top = WmapView.MapToContinent(mapPixel.y, _model.PixelHeight) + shift;
            for (int y = top; y < top + size; y++)
            {
                if (y < 0 || y >= _continentHeight) continue;
                int row = (_continentHeight - 1 - y) * _continentWidth; // the texture is bottom-up
                for (int x = left; x < left + size; x++)
                    if (x >= 0 && x < _continentWidth) _continentPixels[row + x] = color;
            }
        }
    }
}
