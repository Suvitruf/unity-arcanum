using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Art;
using Arcanum.Formats.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The town map — engine <c>wmap_ui.c</c> TOWN mode. The map is the pre-rendered picture shipped under
    /// <c>townmap/&lt;name&gt;/</c>, drawn 1:1 into the 501×365 viewport from its 64×32 tile bitmaps; tiles the
    /// player has not seen are black, with the engine's shaded edge next to seen ones (towns flagged
    /// <c>[w:1]</c> in <c>rules/townmap.mes</c> have no fog). Crosses mark the player and the followers.
    /// Signs the player has looked at carry a quest mark; pointing at one shows its name in the HUD
    /// message window (the only notes retail has — its note editor was never wired up).
    /// LEFT-click plots up to 6 walking waypoints, RIGHT-click removes the last, the travel button walks
    /// the route. The view scrolls with the arrow keys, the screen edges and the navigate button
    /// (<see cref="MapScrollInput"/>); there is no zoom. The Continent View button and <c>Z</c> switch to
    /// the continent picture. Closes like the engine's: the HUD map button, Esc, or a click on the lens.
    /// </summary>
    public sealed class LocalMapWindow : BaseWindow
    {
        private const int MaxWaypoints = 6;      // wmap_ui.c:3607
        private const int WaypointHitHalfSize = 9; // art 206's width / 2 + 5 (sub_564780)

        [Tooltip("The 501x365 viewport the map is drawn into.")]
        [SerializeField] private RawImage MapImage;
        [Tooltip("Parent of the markers and the route; covers the viewport, pivot top-left.")]
        [SerializeField] private RectTransform Overlay;
        [SerializeField] private TMP_Text CoordX;
        [SerializeField] private TMP_Text CoordY;
        [SerializeField] private Button MapViewButton;
        [SerializeField] private Button ContinentButton;
        [SerializeField] private Button TravelButton;
        [SerializeField] private Button LensButton;
        [SerializeField] private UiPress NavigateButton;

        [Inject(true)] private WindowsManager _windows;
        [Inject(true)] private World.ArcanumSectorDemo _demo;
        [Inject(true)] private UiSpriteProvider _sprites;
        [Inject(true)] private GameEvents _events;

        private int _map;
        private string _name;
        private TownMapInfo _info;
        private bool _waitable;
        private Vector2Int _offset;                    // map pixel shown at the viewport's top-left
        private Texture2D _texture;
        private Color32[] _pixels;
        private int _viewWidth, _viewHeight;
        private bool _dirty;
        private readonly Dictionary<int, BmpImage?> _tiles = new Dictionary<int, BmpImage?>();
        private readonly List<Vector2Int> _waypoints = new List<Vector2Int>(); // GLOBAL tiles
        private readonly List<RectTransform> _waypointMarkers = new List<RectTransform>();
        private readonly List<RectTransform> _lines = new List<RectTransform>();
        private readonly List<RectTransform> _crosses = new List<RectTransform>();
        private LocalMapView _lens;
        private int _selected = -1;                    // dword_5C9AD8: the waypoint plotted or clicked last
        private bool _orderStale;                      // the marks' drawing order is to be set again
        private Vector2 _rightPress;                   // where the right button went down
        private readonly MapScrollInput _scroll = new MapScrollInput();
        private bool _switchToWorld;
        private Vector2 _dragRemainder;                // sub-pixel part of a right-button drag
        private RectTransform _notesLayer;             // under the route and the crosses
        private readonly List<RectTransform> _noteMarkers = new List<RectTransform>();
        private Vector2 _lastMouse;

        /// <summary>The town map being shown (0 = none) — diagnostics.</summary>
        public int Map => _map;

        /// <summary>The map pixel at the viewport's top-left corner — diagnostics.</summary>
        public Vector2Int ScrollOffset => _offset;

        protected override void OnInit()
        {
            SetCloseMode(WindowCloseMode.Disable); // registered scene window — hide for reuse
            if (LensButton)
            {
                LensButton.onClick.AddListener(Close);
                _lens = LensButton.transform.parent.GetComponentInChildren<LocalMapView>(true);
            }
            if (ContinentButton) ContinentButton.onClick.AddListener(OpenContinent);
            if (TravelButton) TravelButton.onClick.AddListener(Travel);
            if (MapImage)
            {
                var input = MapImage.gameObject.AddComponent<MapRouteInput>();
                input.Window = this;
            }
            MapWindowHints.Bind(MapViewButton, 501, () => _demo);
            MapWindowHints.Bind(ContinentButton, 502, () => _demo);
            MapWindowHints.Bind(TravelButton, 512, () => _demo);
            MapWindowHints.Bind(NavigateButton, 510, () => _demo);
        }

        protected override void OnShow()
        {
            if (_lens) _lens.SetMapLens(_demo && _demo.Player ? _demo.Player.transform : null, _demo && _demo.Gameplay.WideMapLens);
            if (_sprites != null) UiSpriteBinder.BindAll(gameObject, _sprites);
            ClearRoute();
            _switchToWorld = false;
            _scroll.Reset();
            if (_demo)
            {
                _demo.TownMapFogChanged += OnFogChanged;
                _lastMouse = Controls.GameInput.Instance.PointerPosition;
                _demo.LockCameraInput(true);
            }
            if (!LoadMap(_demo ? _demo.CurrentTownMap : TownMapTable.None))
            {
                _switchToWorld = true; // no town map here — the engine shows the world map instead
                return;
            }
            CenterOnPlayer();
            RefreshCoords();
        }

        protected override void OnHide()
        {
            if (_demo)
            {
                _demo.TownMapFogChanged -= OnFogChanged;
                _demo.ClearHudMessage();
                _demo.LockCameraInput(false);
            }
            ClearRoute();
        }

        protected override void OnUpdate()
        {
            if (_switchToWorld)
            {
                _switchToWorld = false;
                OpenWorldMap();
                return;
            }
            if (_info == null) return;
            HandleScrolling();
            if (_dirty) Render();
            PlaceMarkers();
            PlaceNotes();
            HoverNotes();
        }

        // ── the map ────────────────────────────────────────────────────────────────────────────────────

        private bool LoadMap(int map)
        {
            _map = TownMapTable.None;
            _info = _demo ? _demo.TownMapInfoOf(map) : null;
            if (_info == null || !MapImage) return false;
            _map = map;
            _name = _demo.TownMaps.Name(map);
            _waitable = _demo.TownMaps.IsWaitable(map);
            _tiles.Clear();

            Rect rect = MapImage.rectTransform.rect;
            _viewWidth = Mathf.RoundToInt(rect.width);
            _viewHeight = Mathf.RoundToInt(rect.height);
            if (!_texture || _texture.width != _viewWidth || _texture.height != _viewHeight)
            {
                if (_texture) Destroy(_texture);
                _texture = new Texture2D(_viewWidth, _viewHeight, TextureFormat.RGBA32, mipChain: false)
                {
                    name = "TownMapView",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                };
                _pixels = new Color32[_viewWidth * _viewHeight];
            }
            MapImage.texture = _texture;
            _dirty = true;
            return true;
        }

        private void OnFogChanged(int map)
        {
            if (map == _map) _dirty = true;
        }

        // Engine wmap_ui.c:4674-4737: black fill, then every tile that intersects the viewport, 1:1.
        private void Render()
        {
            _dirty = false;
            var black = new Color32(0, 0, 0, 255);
            for (int i = 0; i < _pixels.Length; i++) _pixels[i] = black;

            int tw = _info.TileWidth, th = _info.TileHeight;
            int firstCol = Mathf.Max(0, _offset.x / tw), lastCol = Mathf.Min(_info.NumHorTiles - 1, (_offset.x + _viewWidth - 1) / tw);
            int firstRow = Mathf.Max(0, _offset.y / th), lastRow = Mathf.Min(_info.NumVertTiles - 1, (_offset.y + _viewHeight - 1) / th);
            TownMapFog fog = _waitable ? null : _demo.TownMapFogOf(_map);
            for (int row = firstRow; row <= lastRow; row++)
            {
                for (int col = firstCol; col <= lastCol; col++)
                {
                    int index = col + row * _info.NumHorTiles;
                    int corners = -1; // -1 = plain copy
                    if (fog != null && !_demo.TownMapTileKnown(_map, index))
                    {
                        corners = fog.LitCorners(index, IsTileKnown);
                        if (corners == 0) continue; // nothing seen around it — stays black
                    }
                    BmpImage? tile = Tile(index);
                    if (tile.HasValue) Blit(tile.Value, col * tw - _offset.x, row * th - _offset.y, corners);
                }
            }
            _texture.SetPixels32(_pixels);
            _texture.Apply(updateMipmaps: false);
        }

        private bool IsTileKnown(int index) => _demo.TownMapTileKnown(_map, index);

        // A tile's bitmap; a missing file falls back to tile 0 (wmap_ui.c:2703-2709).
        private BmpImage? Tile(int index)
        {
            if (_tiles.TryGetValue(index, out BmpImage? tile)) return tile;
            byte[] data = _demo.ReadGameFile(TownMapTable.TilePath(_name, index));
            if (data == null)
            {
                tile = index != 0 ? Tile(0) : null;
            }
            else
            {
                try { tile = BmpReader.Read(data); }
                catch (System.Exception e)
                {
                    Debug.LogWarning($"[TownMap] {_name} tile {index}: {e.Message}", this);
                    tile = null;
                }
            }
            _tiles[index] = tile;
            return tile;
        }

        // Copies a tile to viewport position (x, y) — top-left origin. `corners` < 0 copies it as is;
        // otherwise the tile is multiplied by white-to-black shading interpolated between its corners
        // (TIG_VIDEO_BUFFER_BLIT_BLEND_COLOR_LERP with the lit corners white).
        private void Blit(BmpImage tile, int x, int y, int corners)
        {
            float tl = (corners & TownMapFog.TopLeft) != 0 ? 1f : 0f, tr = (corners & TownMapFog.TopRight) != 0 ? 1f : 0f;
            float bl = (corners & TownMapFog.BottomLeft) != 0 ? 1f : 0f, br = (corners & TownMapFog.BottomRight) != 0 ? 1f : 0f;
            for (int ty = 0; ty < tile.Height; ty++)
            {
                int vy = y + ty;
                if (vy < 0 || vy >= _viewHeight) continue;
                int dst = (_viewHeight - 1 - vy) * _viewWidth;      // the texture is bottom-up
                int src = (tile.Height - 1 - ty) * tile.Width * 4;  // so is the bitmap
                float v = ty / (float)tile.Height; // tig video.c:949-985 divides by the tile's size
                float left = Mathf.Lerp(tl, bl, v), right = Mathf.Lerp(tr, br, v);
                for (int tx = 0; tx < tile.Width; tx++)
                {
                    int vx = x + tx;
                    if (vx < 0 || vx >= _viewWidth) continue;
                    int s = src + tx * 4;
                    byte r = tile.Rgba[s], g = tile.Rgba[s + 1], b = tile.Rgba[s + 2];
                    if (corners >= 0)
                    {
                        float shade = Mathf.Lerp(left, right, tx / (float)tile.Width);
                        r = (byte)(r * shade);
                        g = (byte)(g * shade);
                        b = (byte)(b * shade);
                    }
                    _pixels[dst + vx] = new Color32(r, g, b, 255);
                }
            }
        }

        // ── scrolling (wmap_ui_scroll_internal: 5 px × scale, clamped to the map) ──────────────────────

        private void HandleScrolling()
        {
            Vector2Int scroll = _scroll.Poll(NavigateButton, true, out bool center);
            if (center) CenterOnPlayer();
            if (scroll != Vector2Int.zero) Scroll(scroll.x, scroll.y);
            // wmap_ui.c:2278-2293: Z (on release) switches to the continent view.
            if (Controls.GameInput.Instance.KeyUp(KeyCode.Z))
            {
                OpenContinent();
                return;
            }
            // wmap_ui.c:1978-2005 and retail 0x562682 (a stub in arcanum-ce): the right button, wherever
            // it comes up, and Delete take the selected waypoint away — the last one when none is. The
            // right button drags the map as well, so only a press released in place counts.
            Controls.GameInput devices = Controls.GameInput.Instance;
            if (devices.Down(Controls.PointerButton.Secondary)) _rightPress = devices.PointerPosition;
            bool rightClick = devices.Up(Controls.PointerButton.Secondary)
                && (devices.PointerPosition - _rightPress).sqrMagnitude < 25f;
            if (rightClick || devices.KeyUp(KeyCode.Delete)) RemoveWaypoint();

        }

        private void Scroll(int dx, int dy) => SetOffset(_offset + new Vector2Int(dx, dy));

        private void SetOffset(Vector2Int offset)
        {
            offset.x = Mathf.Clamp(offset.x, 0, Mathf.Max(0, _info.PixelWidth - _viewWidth));
            offset.y = Mathf.Clamp(offset.y, 0, Mathf.Max(0, _info.PixelHeight - _viewHeight));
            if (offset == _offset) return;
            _offset = offset;
            _dirty = true;
        }

        private void CenterOnPlayer()
        {
            if (_info == null || !_demo) return;
            Vector2Int player = _demo.PlayerGlobalTile;
            _info.TryLocToCoords(player.x, player.y, out int x, out int y);
            _offset = new Vector2Int(int.MinValue, int.MinValue); // force the redraw
            SetOffset(new Vector2Int(x - _viewWidth / 2, y - _viewHeight / 2));
        }

        // ── waypoints and travel ───────────────────────────────────────────────────────────────────────

        // wmap_ui.c:1872-1888 (retail 0x561C59): a left PRESS on the map picks the waypoint under it, or
        // plots a new one — 6 at most (line 611), each reachable on foot from the one before (line 610).
        // Nothing is written to the message window when it succeeds.
        internal void OnMapPress(PointerEventData e)
        {
            if (_info == null || !_demo || e.button != PointerEventData.InputButton.Left) return;
            RectTransform rt = MapImage.rectTransform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.position, e.pressEventCamera, out Vector2 local)) return;
            int x = Mathf.FloorToInt(local.x - rt.rect.xMin) + _offset.x;
            int y = Mathf.FloorToInt(rt.rect.yMax - local.y) + _offset.y;

            // sub_564780: within the mark's half size + 5 of a waypoint, the newest first.
            for (int i = _waypoints.Count - 1; i >= 0; i--)
            {
                Vector2 at = MapPoint(_waypoints[i]);
                if (x < at.x - WaypointHitHalfSize || x >= at.x + WaypointHitHalfSize
                    || y < at.y - WaypointHitHalfSize || y >= at.y + WaypointHitHalfSize) continue;
                _selected = i;
                return;
            }

            if (_waypoints.Count >= MaxWaypoints)
            {
                Say(611);
                return;
            }
            _info.CoordsToLoc(x, y, out long tileX, out long tileY);
            var tile = new Vector2Int((int)tileX, (int)tileY);

            // Engine wmap_ui.c:3619-3631: the leg must be walkable from the previous point.
            Vector2Int from = _waypoints.Count > 0 ? _waypoints[_waypoints.Count - 1] : _demo.PlayerGlobalTile;
            if (tile == Vector2Int.zero || tile == -Vector2Int.one ||
                !World.Pathfinding.CanPlotTownLeg(_demo.GlobalToRenderTile(from), _demo.GlobalToRenderTile(tile), _demo.MovementFor(_demo.Player)))
            {
                Say(610);
                return;
            }

            _waypoints.Add(tile);
            _waypointMarkers.Add(MakeMarker($"Waypoint{_waypoints.Count}", 206));
            _lines.Add(MapRouteLine.Create(Overlay));
            _selected = _waypoints.Count - 1;
            _orderStale = true;
        }

        // Not in the engine (recorded in documentation_unity/gameplay-options.md): holding the right button drags
        // the map with the cursor.
        internal void OnMapDrag(PointerEventData e, bool begin)
        {
            if (_info == null || e.button != PointerEventData.InputButton.Right) return;
            if (begin) _dragRemainder = Vector2.zero;
            Canvas canvas = MapImage.canvas;
            float scale = canvas ? canvas.scaleFactor : 1f;
            if (scale <= 0f) scale = 1f;
            _dragRemainder += new Vector2(-e.delta.x, e.delta.y) / scale; // screen y is up, map y is down
            int dx = (int)_dragRemainder.x, dy = (int)_dragRemainder.y;
            if (dx == 0 && dy == 0) return;
            _dragRemainder -= new Vector2(dx, dy);
            Scroll(dx, dy);
        }

        // sub_564840: the selected waypoint goes — the last one when none is — and the new last one is
        // the selected one. The legs are not tested again, as in the engine.
        private void RemoveWaypoint()
        {
            if (_waypoints.Count == 0) return;
            int index = _selected >= 0 && _selected < _waypoints.Count ? _selected : _waypoints.Count - 1;
            _waypoints.RemoveAt(index);
            Destroy(_waypointMarkers[index].gameObject);
            _waypointMarkers.RemoveAt(index);
            Destroy(_lines[index].gameObject);
            _lines.RemoveAt(index);
            _selected = _waypoints.Count - 1;
            _orderStale = true;
        }

        private void ClearRoute()
        {
            _waypoints.Clear();
            foreach (RectTransform marker in _waypointMarkers) if (marker) Destroy(marker.gameObject);
            foreach (RectTransform line in _lines) if (line) Destroy(line.gameObject);
            _waypointMarkers.Clear();
            _lines.Clear();
            _selected = -1;
        }

        // The travel button: the party walks the plotted route leg by leg and the map closes
        // (wmap_ui.c:2165-2211 — anim_goal_move_to_tile, a real walk).
        private void Travel()
        {
            _events?.Ui.Raise(UiSound.ButtonClick);
            if (_waypoints.Count == 0 || !_demo) return;
            var route = new List<Vector2Int>(_waypoints.Count);
            foreach (Vector2Int tile in _waypoints) route.Add(_demo.GlobalToRenderTile(tile));
            _demo.PlayerWalkRoute(route);
            Close();
        }

        // ── markers ────────────────────────────────────────────────────────────────────────────────────

        private void PlaceMarkers()
        {
            if (!Overlay || !_demo) return;
            List<Vector2Int> followers = _demo.FollowerGlobalTiles();
            while (_crosses.Count < followers.Count + 1)
            {
                _crosses.Add(MakeMarker("Cross", 204));
                _orderStale = true;
            }
            for (int i = 0; i < _crosses.Count; i++)
            {
                bool used = i <= followers.Count;
                Vector2Int tile = i == 0 ? _demo.PlayerGlobalTile : used ? followers[i - 1] : default;
                _crosses[i].gameObject.SetActive(used && Place(_crosses[i], tile));
            }

            Vector2 previous = MapPoint(_demo.PlayerGlobalTile);
            for (int i = 0; i < _waypoints.Count; i++)
            {
                Place(_waypointMarkers[i], _waypoints[i]);
                Vector2 point = MapPoint(_waypoints[i]);
                MapRouteLine.Place(_lines[i], ToOverlay(previous), ToOverlay(point), i == _selected);
                previous = point;
            }
            if (_orderStale) OrderMarks();
        }

        // wmap_town_refresh_rect (wmap_ui.c:4743-4819) draws the notes, then each leg and its waypoint
        // in turn, then the party's cross and the followers' — so the last ones are on top.
        private void OrderMarks()
        {
            _orderStale = false;
            for (int i = 0; i < _waypoints.Count; i++)
            {
                _lines[i].SetAsLastSibling();
                _waypointMarkers[i].SetAsLastSibling();
            }
            foreach (RectTransform cross in _crosses) cross.SetAsLastSibling();
            if (_notesLayer) _notesLayer.SetAsFirstSibling();
        }

        // Positions a marker over a world tile; false when the tile is outside the pictured area.
        private bool Place(RectTransform marker, Vector2Int tile)
        {
            if (!_info.TryLocToCoords(tile.x, tile.y, out int x, out int y)) return false;
            // The engine blits a mark with its top-left corner at coord − (w/2, h/2) in whole pixels
            // (wmap_ui.c:4770-4776): the centre of an odd-sized one is half a pixel right and below.
            Vector2 size = marker.sizeDelta;
            var half = new Vector2(Mathf.RoundToInt(size.x) % 2, Mathf.RoundToInt(size.y) % 2);
            marker.anchoredPosition = ToOverlay(new Vector2(x, y) + half * 0.5f);
            return true;
        }

        private Vector2 MapPoint(Vector2Int tile)
        {
            _info.TryLocToCoords(tile.x, tile.y, out int x, out int y);
            return new Vector2(x, y);
        }

        // Map pixel → overlay position (the overlay's origin is the viewport's top-left, y down).
        private Vector2 ToOverlay(Vector2 mapPixel) => new Vector2(mapPixel.x - _offset.x, -(mapPixel.y - _offset.y));

        // ── notes (wmap_town_refresh_rect, wmap_ui.c:4743-4768) ────────────────────────────────────────

        // Every town note is the quest icon (art 143, 11×14) whatever its type, its top-left corner 5,7
        // left/above the note's map pixel; no label. Notes ignore the fog.
        private void PlaceNotes()
        {
            if (!Overlay || !_demo) return;
            TownMapNotes notes = _demo.TownMapNotesOf(_map);
            int count = notes != null ? notes.Notes.Count : 0;
            if (count > 0 && !_notesLayer)
            {
                var go = new GameObject("Notes", typeof(RectTransform));
                go.transform.SetParent(Overlay, false);
                _notesLayer = (RectTransform)go.transform;
                _notesLayer.anchorMin = _notesLayer.anchorMax = _notesLayer.pivot = new Vector2(0f, 1f);
                _notesLayer.sizeDelta = Vector2.zero;
                _notesLayer.SetAsFirstSibling();
            }
            while (_noteMarkers.Count < count)
            {
                RectTransform marker = MakeMarker("Note", 143);
                marker.SetParent(_notesLayer, false);
                marker.pivot = new Vector2(0f, 1f);
                _noteMarkers.Add(marker);
            }
            for (int i = 0; i < _noteMarkers.Count; i++)
            {
                bool used = i < count;
                _noteMarkers[i].gameObject.SetActive(used);
                if (!used) continue;
                MapNote note = notes.Notes[i];
                _noteMarkers[i].anchoredPosition = ToOverlay(new Vector2(note.X - 5, note.Y - 7));
            }
        }

        // wmap_ui.c:2086-2104: moving the mouse over a note writes its text to the message window. The
        // engine never wipes it afterwards — it stays until something else is written there.
        private void HoverNotes()
        {
            Vector2 mouse = Controls.GameInput.Instance.PointerPosition;
            if (mouse == _lastMouse) return;
            _lastMouse = mouse;
            if (!MapImage || !_demo) return;
            RectTransform rt = MapImage.rectTransform;
            if (!RectTransformUtility.RectangleContainsScreenPoint(rt, mouse, null)) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, mouse, null, out Vector2 local)) return;
            int x = Mathf.FloorToInt(local.x - rt.rect.xMin) + _offset.x;
            int y = Mathf.FloorToInt(rt.rect.yMax - local.y) + _offset.y;
            MapNote note = _demo.TownMapNotesOf(_map)?.Find(x, y);
            if (note != null) _demo.ShowHudText(note.Text); // wmap_ui.c:2094, a plain centred string
        }

        private RectTransform MakeMarker(string name, int artNum)
        {
            var go = new GameObject(name, typeof(Image));
            go.transform.SetParent(Overlay, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            Sprite sprite = _sprites?.GetInterfaceSprite(artNum);
            if (sprite)
            {
                img.sprite = sprite;
                img.SetNativeSize();
            }
            else
            {
                rt.sizeDelta = new Vector2(9, 9);
            }
            return rt;
        }

        // ── misc ───────────────────────────────────────────────────────────────────────────────────────

        private void OpenWorldMap()
        {
            SilentSwitch = true; // one window changing its view in the engine: no sound of its own
            try
            {
                Close();
                if (_windows) _windows.OpenWindow<WorldMapWindow>();
            }
            finally
            {
                SilentSwitch = false;
            }
        }

        // The Continent View button: the map window's third mode lives in the world-map window. From a
        // town it only shows the continent — the Map View button there comes back to this map.
        private void OpenContinent()
        {
            SilentSwitch = true;
            try
            {
                Close();
                WorldMapWindow world = _windows ? _windows.OpenWindow<WorldMapWindow>() : null;
                if (world) world.SetMode(WorldMapWindow.MapMode.Continent);
            }
            finally
            {
                SilentSwitch = false;
            }
        }

        // In town mode the engine never updates the boxes: they keep the last world-map cursor position
        // (wmap_ui.c:2600) — "2000 W / 0 S" on a fresh game.
        private void RefreshCoords()
        {
            if (!_demo) return;
            if (CoordX) CoordX.text = $"{_demo.MapSectorsWide - MapWindowHints.CursorCoords.x} W";
            if (CoordY) CoordY.text = $"{MapWindowHints.CursorCoords.y} S";
        }

        private void Say(int line)
        {
            string text = _demo ? _demo.WorldMapText?.Get(line) : null;
            if (!string.IsNullOrEmpty(text)) _demo.ShowHudMessage(UiMessageKind.Feedback, text);
        }

        /// <summary>Forwards a left press on the map to the window (plot or pick a waypoint) and a
        /// right-button drag (scroll).</summary>
        private sealed class MapRouteInput : MonoBehaviour, IPointerDownHandler, IBeginDragHandler, IDragHandler
        {
            public LocalMapWindow Window;

            public void OnBeginDrag(PointerEventData e)
            {
                if (Window) Window.OnMapDrag(e, true);
            }

            public void OnDrag(PointerEventData e)
            {
                if (Window) Window.OnMapDrag(e, false);
            }

            public void OnPointerDown(PointerEventData e)
            {
                if (Window) Window.OnMapPress(e);
            }
        }
    }
}
