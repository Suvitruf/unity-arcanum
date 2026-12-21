using System.Collections.Generic;
using Arcanum.Formats.World;
using Arcanum.Runtime.Controls;
using UnityEngine;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// The world map's route and the journey along it (engine <c>wmap_ui.c</c>: <c>sub_5643E0</c> plots,
    /// <c>sub_564840</c> removes, <c>wmap_ui_bkg_process_callback</c> walks, <c>wmap_ui_state_set</c>
    /// starts and ends a journey).
    /// <para><b>A route</b> is up to 30 waypoints. Each leg is a path over sectors made when its waypoint
    /// is plotted (<see cref="WmapPath"/>): a place the path cannot reach — over water or mountains, or
    /// past a blocked sector — is refused with "Your path is blocked". A waypoint plotted within five
    /// sectors of a known area goes TO that area. The route outlives the window: closed and opened
    /// again, the map still shows it.</para>
    /// <para><b>A journey</b> moves the party's cross one sector every 62 ms. Each step tells the world
    /// where the party is (an area whose radius holds the spot becomes known) and passes one game hour —
    /// except the step that ends a leg. Whatever ends the journey early — the travel button, the right
    /// button or <c>Delete</c>, a view button, closing the window, an ambush — does the same thing: the
    /// party lands on the sector under the cross, or on the anchor of an area whose radius holds that
    /// sector, and the rest of the route stays plotted.</para>
    /// </summary>
    public sealed partial class WorldMapWindow
    {
        private const int MaxWaypoints = 30;           // WmapRoute.waypoints[30]
        private const float FirstStepSeconds = 0.05f;  // the first TIMEEVENT_TYPE_WORLDMAP (wmap_ui.c:2186)
        private const float StepSeconds = 0.062f;      // re-armed every 62 ms (retail 0x564DBC)
        private const int WaypointHitHalfSize = 9;     // art 205's width (9) / 2 + 5 (sub_564780)
        private const int PathBlockedLine = 601;       // mes/WorldMap.mes "Your path is blocked. …"
        private const int UnavailableLine = 605;       // "The World Map is not available."
        private const int TeleportBlockedLine = 640;   // "You are unable to teleport to this location. …"
        private const int LabelColorLine = 655;        // "r,g,b" of the area labels

        // A waypoint: where its mark is drawn, the location the leg ends at — the centre of the clicked
        // sector, or the exact location of the known area it was pulled onto — and the leg's steps.
        private sealed class Waypoint
        {
            public Vector2Int Pixel;
            public Vector2Int Tile;
            public byte[] Steps;
        }

        private readonly List<Waypoint> _route = new List<Waypoint>();
        private readonly List<RectTransform> _markers = new List<RectTransform>();
        private readonly List<RectTransform> _lines = new List<RectTransform>();
        private readonly byte[] _pathScratch = new byte[WmapPath.MaxSteps];
        private int _selected = -1;            // dword_5C9AD8: the waypoint plotted or clicked last
        private Vector2Int _routeOrigin;       // the sector the first leg was made from
        private bool _moving;                  // WMAP_UI_STATE_MOVING
        private int _legStep;                  // steps of the first leg already taken
        private float _nextStepAt;             // real time of the journey's next step
        private Vector2Int _lastLandable;      // where the party can be put down (see Land)
        private LocalMapView _lens;            // the PC lens of the frame, black while the party travels

        public int WaypointCount => _route.Count;

        /// <summary>The waypoint the next removal takes away (engine <c>dword_5C9AD8</c>); −1 = the last.</summary>
        public int SelectedWaypoint => _selected;

        /// <summary>A journey is under way.</summary>
        public bool IsTravelling => _moving;

        private Vector2Int SectorOfPixel(Vector2Int pixel) => new Vector2Int(_model.PixelWidth - pixel.x, pixel.y);

        private Vector2Int PixelOfSector(Vector2Int sector) => new Vector2Int(_model.PixelWidth - sector.x, sector.y);

        private static Vector2Int SectorOfTile(Vector2Int tile) => new Vector2Int(tile.x >> 6, tile.y >> 6);

        // ── plotting (sub_5643E0, retail 0x5643E0) ─────────────────────────────────────────────────────

        /// <summary>Plots a waypoint at a world-map pixel and lets it go at once (a press and a release);
        /// false when it is refused.</summary>
        public bool TryPlotWaypoint(Vector2Int pixel)
        {
            if (!Plot(pixel)) return false;
            ReleaseWaypoint();
            return true;
        }

        // The engine's order: a route may be plotted here at all; 30 waypoints at most, the 31st refused
        // without a word; the destination is pulled onto a known area within five sectors BEFORE the path
        // is made (retail 0x5644BA — arcanum-ce lost that call), so the path leads to the area's sector;
        // no path — line 601. The mark stays under the cursor until the button comes up.
        private bool Plot(Vector2Int pixel)
        {
            if (_model == null || !_demo || !CanPlot || _moving) return false;
            if (_route.Count >= MaxWaypoints) return false;
            if (pixel.x < 0 || pixel.y < 0 || pixel.x >= _model.PixelWidth || pixel.y >= _model.PixelHeight) return false;

            Vector2Int tile = TileOf(pixel);
            if (NearestKnownArea(tile, out Area area)) tile = new Vector2Int((int)area.TileX, (int)area.TileY);
            Vector2Int from = _route.Count > 0 ? SectorOfTile(_route[_route.Count - 1].Tile) : SectorOfPixel(PlayerMapPixel);
            byte[] steps = MakeLeg(from, tile, _route.Count);
            if (steps == null || !CanLandAt(tile))
            {
                SetFeedback(Text(PathBlockedLine));
                return false;
            }

            if (_route.Count == 0) _routeOrigin = from;
            _route.Add(new Waypoint { Pixel = pixel, Tile = tile, Steps = steps });
            _selected = _route.Count - 1;
            LayoutRoute();
            return true;
        }

        // The path of the leg that ends waypoint `index`, within what is left of the route's 5000 steps.
        private byte[] MakeLeg(Vector2Int fromSector, Vector2Int toTile, int index)
        {
            int used = 0;
            for (int i = 0; i < index && i < _route.Count; i++) used += _route[i].Steps.Length;
            int count = _demo.MakeWorldPath(fromSector, SectorOfTile(toTile), _pathScratch, 0, WmapPath.MaxSteps - used);
            if (count == 0) return null;
            var steps = new byte[count];
            System.Array.Copy(_pathScratch, steps, count);
            return steps;
        }

        // Generated sector fills are valid landing sites. Keep the map bounds check.
        private bool CanLandAt(Vector2Int tile)
            => _demo && _demo.MapTileExists(_demo.StartMapId, _demo.WorldArrivalTile(tile));

        // sub_564780 (retail: the upper bounds are exclusive): a press on a waypoint's mark selects that
        // waypoint instead of plotting another; the newest one under the cursor wins.
        private bool TrySelectWaypoint(Vector2Int pixel)
        {
            for (int i = _route.Count - 1; i >= 0; i--)
            {
                Vector2Int at = _route[i].Pixel;
                if (pixel.x < at.x - WaypointHitHalfSize || pixel.x >= at.x + WaypointHitHalfSize
                    || pixel.y < at.y - WaypointHitHalfSize || pixel.y >= at.y + WaypointHitHalfSize) continue;
                _selected = i;
                LayoutRoute();
                return true;
            }
            return false;
        }

        // sub_564940: the button that plotted or picked a waypoint comes up — the mark of a waypoint that
        // goes to a known area moves onto the area.
        private void ReleaseWaypoint()
        {
            if (_selected < 0 || _selected >= _route.Count) return;
            Waypoint waypoint = _route[_selected];
            if (!NearestKnownArea(waypoint.Tile, out Area area)) return;
            waypoint.Tile = new Vector2Int((int)area.TileX, (int)area.TileY);
            waypoint.Pixel = MapPixelOf(area.TileX, area.TileY);
            LayoutRoute();
        }

        // ── removing (sub_564840) ──────────────────────────────────────────────────────────────────────

        /// <summary>What the right button and <c>Delete</c> do (wmap_ui.c:1978-2005, retail
        /// 0x561E61-0x561EAD and 0x5626A1-0x5626ED): the selected waypoint — the last one when none is —
        /// is taken away, and a journey under way is called off. The selection stays on the same place
        /// in the route, so the waypoint that follows the removed one is the selected one now; only past
        /// the end does it fall back to the last.</summary>
        public void RemoveWaypointOrCancelTravel()
        {
            int index = _selected == -1 ? _route.Count - 1 : _selected;
            if (index >= 0)
            {
                if (index < _route.Count) RemoveWaypointAt(index);
                if (index >= _route.Count) index = _route.Count - 1;
            }
            _selected = index;
            if (_moving) LeaveJourney();
            else LayoutRoute();
        }

        // The engine leaves the steps of a removed leg in its buffer, so the party still walks through a
        // waypoint taken from the middle of a route; here the leg that follows is made again from the
        // waypoint before it (documentation_unity/gameplay-options.md).
        private void RemoveWaypointAt(int index)
        {
            _route.RemoveAt(index);
            if (index == 0) _legStep = 0;
            if (index < _route.Count) RemakeFrom(index);
        }

        // Makes the legs again from waypoint `index` on. A leg with no path ends the route there.
        private void RemakeFrom(int index)
        {
            if (!_demo || _model == null) return;
            for (int i = index; i < _route.Count; i++)
            {
                Vector2Int from = i == 0 ? SectorOfPixel(PlayerMapPixel) : SectorOfTile(_route[i - 1].Tile);
                byte[] steps = MakeLeg(from, _route[i].Tile, i);
                if (steps == null)
                {
                    _route.RemoveRange(i, _route.Count - i);
                    break;
                }
                _route[i].Steps = steps;
            }
            if (index == 0)
            {
                _routeOrigin = SectorOfPixel(PlayerMapPixel);
                _legStep = 0;
            }
            if (_selected >= _route.Count) _selected = _route.Count - 1;
        }

        // The route is the engine's to forget in three places only: the journey's end, a Teleportation
        // pick (wmap_ui_select) and a new or loaded game.
        private void ClearRoute()
        {
            _route.Clear();
            _selected = -1;
            _legStep = 0;
            LayoutRoute();
        }

        // ── the journey (wmap_ui_state_set, wmap_ui_bkg_process_callback) ──────────────────────────────

        /// <summary>The travel button (wmap_ui.c:2165-2211): sets out along the route, or calls a journey
        /// off.</summary>
        public void ToggleTravel()
        {
            _events?.Ui.Raise(UiSound.ButtonClick);
            SetQuill(false); // wmap_ui.c:2166 — the travel button leaves the editing state first
            _holding = false;
            if (_moving) LeaveJourney();
            else StartJourney();
        }

        private void StartJourney()
        {
            if (_route.Count == 0 || !CanPlot || !_demo) return; // the button does nothing without a route
            // A route kept from before the party last walked somewhere starts from where it stands now.
            if (SectorOfPixel(PlayerMapPixel) != _routeOrigin || _legStep != 0) RemakeFrom(0);
            if (_route.Count == 0)
            {
                LayoutRoute();
                return;
            }
            _demo.BeginTravelLeg();
            _moving = true;
            BlackOutLens(true);
            _demo.WorldMapTravelActive = true; // the walking pump defers to the journey
            _selected = -1;                    // retail 0x56227F
            _lastLandable = _playerTile;
            _nextStepAt = Time.unscaledTime + FirstStepSeconds;
            LayoutRoute();
        }

        private void UpdateJourney()
        {
            if (!_moving || !_demo || _demo.IsChangingMap) return;
            // The engine's event is re-armed 62 ms from the moment it ran (retail 0x564DBC), and one
            // armed while the events are being run waits for the next round: a step a frame at most.
            float now = Time.unscaledTime;
            if (now < _nextStepAt) return;
            TravelStep();
            _nextStepAt = now + StepSeconds;
        }

        // One run of the engine's travel event (retail 0x564C20), in its order: the cross moves one
        // sector (sub_565170 — onto the waypoint itself on the leg's last step), the world is told where
        // the party is (sub_564A70), a finished leg drops its waypoint, the view follows, and an hour
        // passes unless the step ended a leg (0x564D84).
        private void TravelStep()
        {
            Waypoint leg = _route[0];
            int direction = leg.Steps[_legStep++];
            bool legDone = _legStep >= leg.Steps.Length;
            Vector2Int pixel;
            if (legDone)
            {
                pixel = MapPixelOf(leg.Tile.x, leg.Tile.y);
            }
            else
            {
                Vector2Int sector = SectorOfPixel(PlayerMapPixel);
                WmapPath.Neighbour(sector.x, sector.y, direction, out int nx, out int ny);
                pixel = PixelOfSector(new Vector2Int(nx, ny));
            }
            SetToken(pixel);
            Vector2Int at = TileOf(pixel);
            DiscoverAreasNear(at);
            if (_demo.MapTileExists(_demo.StartMapId, at)) _lastLandable = at;

            bool arrived = false;
            if (legDone)
            {
                _route.RemoveAt(0);
                _legStep = 0;
                if (_route.Count > 0) _demo.BeginTravelLeg(); // sub_565140 at every waypoint
                else arrived = true;
            }
            CenterOn(pixel); // wmap_ui.c:3935 — the view follows the party
            LayoutRoute();

            if (arrived)
            {
                FinishJourney();
                return;
            }
            if (legDone) return;

            _demo.PassTravelHour();
            // The engine's encounter event comes due with the hour and asks where the cross is
            // (wmap_ui_get_current_location); a hit closes the map, which lands the party.
            if (_demo.CheckTravelEncounter(at)) Close();
        }

        // The route is walked to its end: the party lands and the window closes (wmap_ui.c:3945-3958).
        private void FinishJourney()
        {
            _moving = false;
            BlackOutLens(false);
            if (_demo) _demo.WorldMapTravelActive = false;
            Land(atJourneysEnd: true);
            ClearRoute();
            Close();
        }

        // Leaving the moving state (wmap_ui_state_set, retail 0x56170C-0x561797) — the same whatever ended
        // the journey: the party lands under the cross, the window and the rest of the route stay. The
        // first leg is made again from the landing place, where the engine would go on reading its old
        // steps from there. An interrupted journey — an ambush, Esc, a quick save — is never put on an
        // area's anchor: see Land.
        private void LeaveJourney()
        {
            if (!_moving) return;
            _moving = false;
            BlackOutLens(false);
            if (_demo) _demo.WorldMapTravelActive = false;
            Land(atJourneysEnd: false);
            if (_route.Count > 0) RemakeFrom(0);
            LayoutRoute();
        }

        // intgame_pc_lens_do(PC_LENS_MODE_BLACKOUT) while the party travels (wmap_ui.c:1688): the lens
        // shows nothing of the place the party left.
        private void BlackOutLens(bool black)
        {
            if (_lens && _lens.Target) _lens.Target.color = black ? Color.black : Color.white;
        }

        // The engine asks for two teleports and only the first one asked is made: teleport_do
        // (0x4D3380, teleport.c:116) refuses a second while one of the local PC is pending, and nothing
        // runs it before the main loop comes round.
        //  - The route walked to its end (wmap_ui.c:3921-3929): sub_5649F0 comes first — the anchor of an
        //    area whose radius holds the cross, and the cross is moved there — and the teleport to the
        //    cross that leaving the moving state asks for is the one refused.
        //  - A journey broken off (wmap_ui_state_set, wmap_ui.c:1725-1727): wmap_ui_teleport to the
        //    centre of the sector under the cross comes first, and sub_5649F0's anchor is refused; the
        //    cross stays where it was.
        // Where the sector cannot be loaded (see CanLandAt) the party lands on the last place of the
        // journey where it could.
        private void Land(bool atJourneysEnd)
        {
            if (!_demo || _model == null) return;
            Vector2Int tile = TileOf(PlayerMapPixel);
            if (atJourneysEnd) tile = _demo.WorldArrivalTile(tile);
            if (!_demo.MapTileExists(_demo.StartMapId, tile)) tile = _lastLandable;
            if (tile != _demo.PlayerGlobalTile) _demo.Teleport(_demo.StartMapId, tile.x, tile.y);
            _playerTile = tile;
            SetToken(MapPixelOf(tile.x, tile.y));
        }

        // ── drawing (sub_566A80, retail 0x566A80) ──────────────────────────────────────────────────────

        // From the party's cross through the waypoints: per waypoint a dashed 1 px leg — dark blue to the
        // selected waypoint, red to the others — and then its mark, so the next leg lies over it.
        private void LayoutRoute()
        {
            if (!_routeLayer) return;
            while (_markers.Count > _route.Count)
            {
                int last = _markers.Count - 1;
                Destroy(_markers[last].gameObject);
                Destroy(_lines[last].gameObject);
                _markers.RemoveAt(last);
                _lines.RemoveAt(last);
            }
            while (_markers.Count < _route.Count)
            {
                _lines.Add(MapRouteLine.Create(_routeLayer));
                _markers.Add(Overlay($"Waypoint{_markers.Count + 1}", 206, Vector2.zero, 14, _routeLayer));
            }

            Vector2 from = PlayerMapPixel;
            for (int i = 0; i < _route.Count; i++)
            {
                Vector2 to = _route[i].Pixel;
                MapRouteLine.Place(_lines[i], ToContent(from), ToContent(to), i == _selected);
                _lines[i].localScale = LineScale;
                _markers[i].anchoredPosition = IconPosition(to, _markers[i].sizeDelta);
                _markers[i].localScale = MarkScale;
                from = to;
            }
        }

        // ── input ──────────────────────────────────────────────────────────────────────────────────────

        // wmap_ui.c:1978-2006 (right button up) and retail 0x562682 (Delete key up, "Delete Current
        // Waypoint"; a stub in arcanum-ce), in either view. With the quill up the right button puts it
        // away instead. The right button also drags the map, so only a press released in place counts.
        private void HandleWaypointRemoval(bool typing)
        {
            Vector2 mouse = Devices.PointerPosition;
            if (Devices.Down(PointerButton.Secondary)) _rightPressPos = mouse;
            bool click = Devices.Up(PointerButton.Secondary) && (mouse - _rightPressPos).sqrMagnitude < 25f;
            bool delete = !typing && Devices.KeyUp(KeyCode.Delete);
            if (!click && !delete) return;
            // With the quill up the right button puts it away; Delete still takes a waypoint (the key's
            // branch tests only whether a note is being typed, retail 0x562536).
            if (_quill && click)
            {
                SetQuill(false);
                return;
            }
            RemoveWaypointOrCancelTravel();
        }

        // wmap_ui.c:1803-1871. A left press on the canvas picks the waypoint under it or plots a new one,
        // and holds it (WMAP_UI_STATE_1) until the button comes up.
        private void HandleRouteClicks()
        {
            if (_moving) return; // no editing on the way
            if (_quill)
            {
                HandleQuillClicks();
                return;
            }
            Vector2 mouse = Devices.PointerPosition;
            if (Devices.Down(PointerButton.Primary))
            {
                _pressPos = mouse;
                if (_teleportPick == null && CanPlot && !OverNavigate(mouse) && TryMapPixel(mouse, out Vector2Int pixel)
                    && (TrySelectWaypoint(pixel) || Plot(pixel)))
                    BeginHold(mouse);
            }
            if (_holding) Hold(mouse);
            if (Devices.Up(PointerButton.Primary) && _teleportPick != null && (mouse - _pressPos).sqrMagnitude < 25f
                && TryMapPixel(mouse, out Vector2Int picked))
                TryPickTeleport(picked);
        }
    }
}
