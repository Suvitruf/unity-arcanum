using System.Collections.Generic;
using ApanasikDI;
using TMPro;
using Arcanum.Formats.Database;
using Arcanum.Formats.World;
using Arcanum.Runtime.Controls;
using Arcanum.Runtime.World;
using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The world map — engine <c>wmap_ui.c</c>, WORLD and CONTINENT modes (the town mode is
    /// <see cref="LocalMapWindow"/>). A <see cref="BaseWindow"/> opened through the
    /// <see cref="WindowsManager"/>; the prefab supplies the frame, the viewport and an empty content
    /// (see <c>WorldMapWindowBuilder</c>), the map picture and its markers are built on first show.
    /// <para>World mode shows the overland picture 1:1 in the 501×365 canvas with a marker and a label per
    /// known area, the party's cross and the plotted route; it scrolls the way the engine does (see
    /// <c>WorldMapWindow.View.cs</c>, which also holds the optional mouse-wheel zoom). Plotting a route and
    /// travelling along it are in <c>WorldMapWindow.Route.cs</c>. Continent mode shows the 365×365
    /// overview; a click on it returns to the world mode at that spot.</para>
    /// </summary>
    public sealed partial class WorldMapWindow : BaseWindow
    {
        [Tooltip("Clips the map (has a RectMask2D): the engine's canvas {150,52,501,365}.")]
        [SerializeField] private RectTransform Viewport;
        [Tooltip("The world map picture and its markers, 1:1; moved to scroll, scaled by the optional zoom.")]
        [SerializeField] private RectTransform Content;
        [Tooltip("Art 811, Map View: the world mode, or the town map when the party stands in one.")]
        [SerializeField] private Button MapViewButton;
        [Tooltip("Art 812, Continent View.")]
        [SerializeField] private Button ContinentButton;
        [Tooltip("Art 813: start or cancel travel.")]
        [SerializeField] private Button TravelButton;
        [Tooltip("The PC lens; a click closes the map.")]
        [SerializeField] private Button LensButton;
        [Tooltip("Art 139: scrolls while held, re-centres on the party when clicked.")]
        [SerializeField] private UiPress NavigateButton;
        [SerializeField] private TMP_Text CoordX;
        [SerializeField] private TMP_Text CoordY;

        [Inject] private DatVirtualFileSystem _vfs;
        [Inject] private ArcanumSectorDemo _demo; // for fast-travel (reuses the map-transition path)
        [Inject] private GameTables _tables;
        [Inject] private HudMessages _messages;
        [Inject] private TownMapBook _townMaps;
        [Inject] private WorldAreas _areas;
        [Inject] private WorldTravel _travel;
        [Inject] private UiSpriteProvider _sprites;
        [Inject] private GameEvents _events;
        [Inject] private WindowsManager _windows;
        [Inject] private GameInput _input;
        [Inject] private World.RandomEncounters _encounters;

        private WorldMapModel _model;
        private bool _built;

        private RectTransform _playerToken;               // CROSS art 204
        private RectTransform _newLocation;               // NEW_LOC art 814, on the last area learned
        private Vector2 _tokenPixel;                      // the party's map pixel (moves while travelling)
        private Vector2Int _playerTile;                   // the location the map shows the party at
        private Vector2 _rightPressPos, _pressPos;        // click-vs-drag discrimination
        private bool _closeNextUpdate; // deferred: closing from inside OnShow confuses the window stack
        private System.Func<int, bool> _teleportAllowed;
        private System.Action<int> _teleportPick;
        private RectTransform _routeLayer;                // waypoints and legs: over the notes, under the party

        /// <summary>The map button, the map key and the dialog's "show me the map" (engine
        /// <c>wmap_ui_open</c> → <c>wmap_ui_open_internal</c>, retail 0x5607E0): a map that is up is
        /// closed — every opener is a toggle; otherwise the engine's refusals are gone through before any
        /// window is built (<see cref="ArcanumSectorDemo.MayOpenMap"/>), and then the town map opens when
        /// the party stands in one, else the world map.</summary>
        public static void OpenMap(WindowsManager windows, ArcanumSectorDemo demo)
        {
            if (!windows) return;
            if (windows.TryGetOpenWindow(out LocalMapWindow townMap))
            {
                townMap.Close();
                return;
            }
            if (windows.TryGetOpenWindow(out WorldMapWindow world))
            {
                world.Close();
                return;
            }
            if (demo && !demo.Travel.MayOpenMap()) return;
            // wmap_ui.c:1213 — intgame_mode_set(MAIN): whichever big window is up gives way. A map with no
            // place on the world map says so first, as the engine's module test (step 5) does.
            bool inTown = demo && demo.IsInTownMap;
            if (!inTown && demo && !demo.Travel.TryGetLocation(out _, out _))
            {
                demo.Travel.TellUnavailable();
                return;
            }
            if (demo) demo.ReturnToMainMode();
            else BigWindows.CloseAll(windows);
            if (demo) demo.Travel.StopForMap();
            if (inTown)
            {
                windows.OpenWindow<LocalMapWindow>();
                return;
            }
            windows.OpenWindow<WorldMapWindow>();
        }

        // Keep the window for reuse on close (it's a scene/registered window, not instantiated per-open).
        protected override void OnInit()
        {
            SetCloseMode(WindowCloseMode.Disable);
            if (LensButton)
            {
                LensButton.onClick.AddListener(Close);
                _lens = LensButton.transform.parent.GetComponentInChildren<LocalMapView>(true);
            }
            if (TravelButton) TravelButton.onClick.AddListener(ToggleTravel);
            if (MapViewButton) MapViewButton.onClick.AddListener(OnMapViewPressed);
            if (ContinentButton) ContinentButton.onClick.AddListener(() => SetMode(MapMode.Continent));
            MapWindowHints.Bind(MapViewButton, 501, () => _messages, () => _townMaps);
            MapWindowHints.Bind(ContinentButton, 502, () => _messages, () => _townMaps);
            MapWindowHints.Bind(TravelButton, 512, () => _messages, () => _townMaps);
            MapWindowHints.Bind(NavigateButton, 510, () => _messages, () => _townMaps);
            InitNotes();
        }

        protected override void OnShow()
        {
            if (_lens) _lens.SetMapLens(_demo && _demo.Player ? _demo.Player.transform : null, _demo && _demo.Gameplay.WideMapLens);
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites);
            if (!_built) BuildContent();
            ShowOverland();
            if (_demo) _demo.LockCameraInput(true);
            _hoverArea = -1;
            _holding = false;
            _trackedMouse = _input.PointerPosition;
            _scroll.Reset();
            RefreshMarkers();
            bool located = PlacePlayer();
            ShowNotes();
            _mode = MapMode.World; // the engine's window always opens in its world mode
            ApplyMode();
            SetZoomLevel(_zoomLevel); // back to 1:1 if the zoom option was switched off meanwhile
            CenterOnPlayer();
            // The route is kept from the last time the map was up (retail 0x560F40 never clears it); the
            // party may have walked since, so its first leg starts from where the party is now. Nothing
            // is selected on a fresh open (0x560EA5).
            _selected = -1;
            if (_route.Count > 0 && CanPlot && SectorOfPixel(PlayerMapPixel) != _routeOrigin) RemakeFrom(0);
            LayoutRoute();
            // wmap_ui_create: no place on the world map for this map — the window does not open. The
            // openers test this before the window is built (OpenMap); this is for a direct open.
            if (_model != null && !located)
            {
                SetFeedback(Text(UnavailableLine));
                _closeNextUpdate = true;
                return;
            }
            SetFeedback("");
        }

        protected override void OnUpdate()
        {
            if (_closeNextUpdate)
            {
                _closeNextUpdate = false;
                Close();
                return;
            }
            if (_model == null || !Content) return;
            if (_demo && _demo.IsChangingMap) return; // the party is being put down; the window waits
            bool typing = NoteEditor && NoteEditor.IsOpen;
            UpdateJourney();
            if (!IsShown) return; // the journey ended and closed the window
            if (!typing && _input.KeyUp(KeyCode.Z)) ToggleContinent();
            HandleWaypointRemoval(typing);
            if (_mode == MapMode.Continent)
            {
                HandleContinent();
                return;
            }
            HandleZoom();
            if (_mode == MapMode.Continent) return; // the wheel went on from the widest zoom to the continent
            if (!_moving) HandleScrolling(!typing);
            HandleRouteClicks();
            TrackCursor();
        }

        protected override void OnDestroyed()
        {
            ClearNoteMarkers();
            ForgetPictures();
        }

        protected override void OnHide()
        {
            // wmap_ui_close → wmap_ui_state_set(NORMAL): a journey under way ends where the cross is. The
            // route is not cleared — it is still there when the map opens again.
            LeaveJourney();
            _holding = false;
            if (_demo) _demo.LockCameraInput(false);
            HideNotes();
            _messages?.Clear();
            _teleportPick = null; // closing unpicked cancels the Teleportation cast (nothing was charged)
            _teleportAllowed = null;
            ForgetPictures();
        }

        // The pictures are made for every opening and go with it: 15 MB for the overland one alone.
        private Texture2D _overland;
        private RawImage _overlandImage;

        private void ShowOverland()
        {
            if (_model == null || !_overlandImage) return;
            if (!_overland) _overland = _model.ComposeOverland();
            _overland.filterMode = _demo && _demo.Gameplay.WideMapLens ? FilterMode.Bilinear : FilterMode.Point;
            _overlandImage.texture = _overland;
        }

        private void ForgetPictures()
        {
            if (_overlandImage) _overlandImage.texture = null;
            if (_overland) Destroy(_overland);
            _overland = null;
            ForgetContinent();
        }

        // ── content (map + markers), built once ────────────────────────────────────────────────────────

        private void BuildContent()
        {
            _built = true;
            if (Viewport == null || Content == null)
            {
                Debug.LogError("WorldMapWindow: prefab is missing its viewport/content refs.", this);
                return;
            }
            _model = WorldMapModel.Load(_vfs, _tables.Areas);
            if (_model == null)
            {
                Debug.LogWarning("WorldMapWindow: world-map data not found in the VFS.", this);
                return;
            }

            // The picture hangs from the canvas's top-left corner, one map pixel per canvas pixel; every
            // child sits at (x, −y) of its map pixel.
            Content.anchorMin = Content.anchorMax = Content.pivot = new Vector2(0f, 1f);
            Content.sizeDelta = new Vector2(_model.PixelWidth, _model.PixelHeight);
            Content.localScale = Vector3.one;
            Content.anchoredPosition = Vector2.zero;
            _mapCanvas = Viewport.GetComponentInParent<Canvas>();

            var mapGo = NewChild("Map", Content, typeof(RawImage));
            Stretch((RectTransform)mapGo.transform);
            _overlandImage = mapGo.GetComponent<RawImage>();
            _overlandImage.raycastTarget = false; // input is polled; nothing on the map is a UI target

            _labelColor = ReadLabelColor();
            // wmap_ui_create fills its notes from the highest area number down (wmap_ui.c:1597) and they
            // are drawn in that order: where two marks or names overlap, the lower number is on top.
            var areas = new List<Area>(_model.Areas.Areas);
            areas.Sort((a, b) => b.Id.CompareTo(a.Id));
            foreach (Area a in areas)
            {
                if (a.Id == 0 || string.IsNullOrEmpty(a.Name)) continue; // 0 is the "unknown" placeholder
                AddMarker(a);
            }

            BuildNotesLayer(); // over the area markers, under the route

            // wmap_world_refresh_rect (wmap_ui.c:4389-4427) draws the notes, then the route, then art 814
            // on the last area learned, then the party's cross.
            _routeLayer = (RectTransform)NewChild("Route", Content, typeof(RectTransform)).transform;
            _routeLayer.anchorMin = _routeLayer.anchorMax = _routeLayer.pivot = new Vector2(0f, 1f);
            _routeLayer.sizeDelta = Vector2.zero;
            _routeLayer.anchoredPosition = Vector2.zero;
            _newLocation = Overlay("NewLocation", 814, Vector2.zero, 20, Content);
            _playerToken = Overlay("Player", 204, Vector2.zero, 16, Content);
        }

        // Known-area gating (engine wmap_ui.c draws only area_is_known areas): every marker is built
        // once, then shown/hidden by the PC's known set — on open and whenever travel reveals one.
        private readonly Dictionary<int, GameObject> _areaMarkers = new Dictionary<int, GameObject>();
        private Color _labelColor = new Color32(250, 250, 250, 255);

        private void RefreshMarkers()
        {
            if (_demo == null) return; // no world (edit-time preview) — leave everything visible
            foreach (KeyValuePair<int, GameObject> m in _areaMarkers)
                if (m.Value) m.Value.SetActive(_demo.IsAreaKnown(m.Key));
            RefreshNewLocation();
        }

        private void RefreshNewLocation()
        {
            if (!_newLocation || _model == null) return;
            int area = _areas?.LastKnown ?? 0;
            Area place = default;
            bool shown = area != 0 && _model.Areas.TryGet(area, out place);
            _newLocation.gameObject.SetActive(shown);
            if (shown) _newLocation.anchoredPosition = IconPosition(MapPixelOf(place.TileX, place.TileY), _newLocation.sizeDelta);
        }

        // Engine wmap_ui.c:4389-4396: a known area is art 205 (MM_Loc, 9×9) centred on its map pixel
        // (sub_566D10) and its name to the right of it (sub_565D00): the text starts 12 px right of and
        // 10 px above the pixel, moved by the area's own offset from gamearea.mes, and wraps at 200 px.
        private void AddMarker(Area a)
        {
            var root = NewChild($"Area{a.Id}", Content, typeof(RectTransform));
            _areaMarkers[a.Id] = root;
            var rootRt = (RectTransform)root.transform;
            rootRt.anchorMin = rootRt.anchorMax = rootRt.pivot = new Vector2(0f, 1f);
            rootRt.sizeDelta = Vector2.zero;
            rootRt.anchoredPosition = ToContent(MapPixelOf(a.TileX, a.TileY));

            var dot = NewChild("Dot", rootRt, typeof(Image));
            var dotRt = (RectTransform)dot.transform;
            dotRt.anchorMin = dotRt.anchorMax = dotRt.pivot = new Vector2(0.5f, 0.5f);
            dotRt.sizeDelta = new Vector2(9, 9);
            var image = dot.GetComponent<Image>();
            image.raycastTarget = false;
            Sprite areaSprite = _sprites?.GetInterfaceSprite(205);
            if (areaSprite)
            {
                image.sprite = areaSprite;
                image.SetNativeSize();
            }
            else
            {
                image.color = new Color(1f, 0.85f, 0.2f, 1f);
            }
            dotRt.anchoredPosition = IconPosition(Vector2.zero, dotRt.sizeDelta);

            var at = new Vector2(LabelOffsetX + a.LabelXOff, -(LabelOffsetY + a.LabelYOff));
            AddLabel(rootRt, "Shadow", a.Name, at + new Vector2(1f, -1f), ShadowInk); // the font's 1 px shadow
            AddLabel(rootRt, "Label", a.Name, at, _labelColor);
        }

        private static void AddLabel(RectTransform parent, string name, string text, Vector2 at, Color color)
        {
            var go = NewChild(name, parent, typeof(TextMeshProUGUI));
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = at;
            rt.sizeDelta = new Vector2(LabelWidth, LabelHeight);
            var label = go.GetComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = AreaLabelFontSize;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.color = color;
            label.raycastTarget = false;
        }

        private const float AreaLabelFontSize = 15f; // about the height of the engine's label font (art 840)

        // wmap_ui_init: the area labels' colour is line 655 of mes/WorldMap.mes ("r,g,b"), else 250,250,250.
        private Color ReadLabelColor()
        {
            string text = _townMaps?.Text?.Get(LabelColorLine);
            string[] parts = string.IsNullOrEmpty(text) ? null : text.Split(',');
            if (parts != null && parts.Length >= 3 && byte.TryParse(parts[0].Trim(), out byte r)
                && byte.TryParse(parts[1].Trim(), out byte g) && byte.TryParse(parts[2].Trim(), out byte b))
                return new Color32(r, g, b, 255);
            return new Color32(250, 250, 250, 255);
        }

        // ── route plotting + travel ────────────────────────────────────────────────────────────────────

        /// <summary>Teleportation-spell destination pick (engine <c>ui_wmap_select</c> → wmap_ui.c:1910):
        /// while set, a click resolves to the nearest KNOWN area instead of plotting a route. A place
        /// <paramref name="allowed"/> refuses leaves the window open with "You are unable to teleport to
        /// this location"; otherwise the window closes and <paramref name="picked"/> casts. Cleared on
        /// hide — closing without picking cancels the cast (the engine charges the fatigue only on
        /// confirm, <c>ChargeBeginCost: 0</c>).</summary>
        public void BeginTeleportPick(System.Func<int, bool> allowed, System.Action<int> picked)
        {
            _teleportAllowed = allowed;
            _teleportPick = picked;
            ClearRoute(); // wmap_ui_select empties the route (wmap_ui.c:1129)
            if (IsShown && _model != null) ApplyMode(); // the pick has no route and no quill
        }

        /// <summary>Whether a route can be plotted (engine <c>dword_66D880</c>): the party is on the
        /// overland the picture shows and not inside a town map.</summary>
        public bool CanPlot
            => _model != null && _demo && _teleportPick == null && _travel.CanPlotRoute(_model.Info.MapKeyedTo);

        /// <summary>The party stands in a town with a map: the engine then offers the town and continent
        /// views only (a Teleportation pick always uses the world view; so does the zoom option's wheel
        /// over the continent, for looking only).</summary>
        public bool InTown
            => _demo && _teleportPick == null && _townMaps.InfoOf(_demo.CurrentTownMap) != null;

        private bool OverNavigate(Vector2 screen)
            => NavigateButton && RectTransformUtility.RectangleContainsScreenPoint((RectTransform)NavigateButton.transform, screen);

        // Resolve a teleport-select click to the nearest KNOWN area (wmap_ui.c:1910-1940): no area there —
        // nothing happens; a destination the anti-teleport rules refuse — line 640 and the window stays;
        // otherwise the area stops being "new", the window closes and the spell is cast.
        private void TryPickTeleport(Vector2Int pixel)
        {
            if (!NearestKnownArea(TileOf(pixel), out Area area)) return;
            if (_teleportAllowed != null && !_teleportAllowed(area.Id))
            {
                _messages.Warn(Text(TeleportBlockedLine)); // wmap_ui.c:1939-1941, ui_display_warning
                return;
            }
            _areas?.ResetLastKnown(area.Id);

            System.Action<int> pick = _teleportPick;
            _teleportPick = null;
            _teleportAllowed = null;
            Close();
            pick?.Invoke(area.Id);
        }

        // Engine radius: qword_66D850 = 320 (wmap_ui.c:1380), compared with location_dist — which is the
        // CHEBYSHEV distance (max(|dx|,|dy|)) in world tiles (location.c): five sectors around a marker.
        private const int AreaSnapTiles = 320;

        // The nearest KNOWN area within AreaSnapTiles of a location (engine
        // area_get_nearest_known_area). Shared by route snapping and the Teleportation destination pick.
        private bool NearestKnownArea(Vector2Int tile, out Area nearest)
        {
            nearest = default;
            long best = AreaSnapTiles; // strictly inside: retail refuses a distance of exactly 320 (0x4CB2A0)
            bool found = false;
            foreach (Area a in _model.Areas.Areas)
            {
                if (a.Id == 0 || string.IsNullOrEmpty(a.Name)) continue;
                if (_demo != null && !_demo.IsAreaKnown(a.Id)) continue;
                long dist = System.Math.Max(System.Math.Abs(a.TileX - tile.x), System.Math.Abs(a.TileY - tile.y));
                if (dist >= best) continue;
                best = dist;
                nearest = a;
                found = true;
            }
            return found;
        }

        // sub_564A70: the area whose radius holds the party becomes known and is no longer "new".
        private void DiscoverAreasNear(Vector2Int tile)
        {
            int found = _areas.Reach(tile.x, tile.y);
            if (found > 0 && _areaMarkers.TryGetValue(found, out GameObject marker) && marker) marker.SetActive(true);
            RefreshNewLocation();
        }

        // Puts the cross where the engine shows the party (wmap_ui_create + sub_561430). False when the
        // current map has no place on the world map.
        private bool PlacePlayer()
        {
            if (_model == null || _demo == null) return false;
            bool located = _travel.TryGetLocation(out long tileX, out long tileY);
            _playerTile = new Vector2Int((int)tileX, (int)tileY);
            WmapView.TokenPosition(_model.PixelWidth, tileX, tileY, out int x, out int y);
            SetToken(new Vector2(x, y));
            return located;
        }

        private void SetToken(Vector2 pixel)
        {
            _tokenPixel = pixel;
            if (_playerToken) _playerToken.anchoredPosition = IconPosition(pixel, _playerToken.sizeDelta);
        }

        /// <summary>The map pixel the party's cross stands on.</summary>
        public Vector2Int PlayerMapPixel => Vector2Int.FloorToInt(_tokenPixel);

        // The boxes show the map coordinate under the CURSOR (wmap_ui_draw_coords, wmap_ui.c:2401-2452):
        // one world-map pixel is one sector, so "W" is the sector x and "S" the sector y.
        private void TrackCursor()
        {
            // The engine does all of this on a mouse-move message (wmap_ui.c:2008): under a still cursor
            // nothing changes while the map scrolls by.
            Vector2 mouse = _input.PointerPosition;
            if (mouse == _trackedMouse) return;
            _trackedMouse = mouse;
            if (!TryMapPixel(mouse, out Vector2Int pixel))
            {
                // wmap_ui.c:2043-2046: off the canvas a description that is up is wiped — in the normal
                // state only (retail 0x561F53).
                if (_hoverArea >= 0 && !_moving && !_holding && !_scroll.IsNavigating)
                {
                    _hoverArea = -1;
                    SetFeedback("");
                }
                return;
            }
            HoverArea(pixel, WmapZoom.HitHalfSize(MarkerHitHalfSize, _zoom));
            if (pixel == _townMaps.CursorCoords) return;
            _townMaps.CursorCoords = pixel;
            RefreshCoords();
        }

        // wmap_ui.c:2026-2048: pointing at a known area's marker (within 9 map pixels on both axes) writes
        // the area's description to the message window once; moving off it wipes the window. Where two
        // boxes overlap the lower area number wins: find_note_by_coords_mode (0x563E00) scans the note
        // array from its end, and wmap_ui_create fills that array from the highest area down. The
        // continent view does the same within 20 map pixels (:2061-2083). A Teleportation pick leaves the
        // window in its normal state, so the descriptions show then too.
        private const int MarkerHitHalfSize = 9;
        private int _hoverArea = -1;
        private Vector2 _trackedMouse;

        private void HoverArea(Vector2Int pixel, int half)
        {
            if (_moving || _quill || _holding || _scroll.IsNavigating) return; // NORMAL state only
            int found = -1;
            string description = null;
            foreach (Area a in _model.Areas.Areas)
            {
                if (a.Id == 0 || string.IsNullOrEmpty(a.Name)) continue;
                if (_demo != null && !_demo.IsAreaKnown(a.Id)) continue;
                Vector2Int at = MapPixelOf(a.TileX, a.TileY);
                if (Mathf.Abs(pixel.x - at.x) > half || Mathf.Abs(pixel.y - at.y) > half) continue;
                found = a.Id;
                description = a.Description;
                break;
            }
            if (found == _hoverArea) return;
            _hoverArea = found;
            // The name of a place is a plain centred string (wmap_ui.c:2036, :2071).
            if (found >= 0 && !string.IsNullOrEmpty(description)) _messages.ShowText(description);
            else SetFeedback("");
        }

        private void RefreshCoords()
        {
            if (_model == null) return;
            if (CoordX) CoordX.text = $"{_model.PixelWidth - _townMaps.CursorCoords.x} W";
            if (CoordY) CoordY.text = $"{_townMaps.CursorCoords.y} S";
        }

        private string Text(int line) => _townMaps?.Text?.Get(line);

        // Messages go to the HUD message window, as in the engine.
        private void SetFeedback(string text)
        {
            if (string.IsNullOrEmpty(text)) _messages?.Clear();
            else _messages?.Hint(text);
        }

        // ── coordinates ────────────────────────────────────────────────────────────────────────────────

        // A location → its world-map pixel (engine sub_561490): x is mirrored, one pixel per sector.
        private Vector2Int MapPixelOf(long tileX, long tileY)
            => new Vector2Int(_model.PixelWidth - (int)(tileX >> 6), (int)(tileY >> 6));

        // A world-map pixel → the location at the centre of its sector (engine sub_561800).
        private Vector2Int TileOf(Vector2 pixel)
            => new Vector2Int(((_model.PixelWidth - Mathf.FloorToInt(pixel.x)) << 6) + 32, (Mathf.FloorToInt(pixel.y) << 6) + 32);

        // A world-map pixel → the anchored position of a child of the content.
        private static Vector2 ToContent(Vector2 pixel) => new Vector2(pixel.x, -pixel.y);

        // Where the centre of an icon goes. The engine blits an icon with its top-left corner at
        // coord − (w/2, h/2) in whole pixels (sub_566D10), so an icon of odd size — the 9×9 and 11×11
        // marks — has its centre half a pixel right of and below the coordinate.
        private static Vector2 IconPosition(Vector2 pixel, Vector2 size)
            => ToContent(pixel + new Vector2(Mathf.RoundToInt(size.x) % 2, Mathf.RoundToInt(size.y) % 2) * 0.5f);

        private RectTransform Overlay(string name, int artNum, Vector2 pixel, int size, RectTransform parent)
        {
            var go = NewChild(name, parent, typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            rt.localScale = MarkScale;
            var img = go.GetComponent<Image>();
            Sprite s = _sprites?.GetInterfaceSprite(artNum);
            if (s != null)
            {
                img.sprite = s;
                img.SetNativeSize();
            }
            img.raycastTarget = false;
            rt.anchoredPosition = IconPosition(pixel, rt.sizeDelta);
            return rt;
        }

        // ── helpers ─────────────────────────────────────────────────────────────────────────────────────

        private static GameObject NewChild(string name, Transform parent, params System.Type[] components)
        {
            var go = new GameObject(name, components);
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
