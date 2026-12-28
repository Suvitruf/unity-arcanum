using System;
using System.Collections.Generic;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// What is drawn of the houses around the player, as in the original. The roof over the player is taken away with
    /// all of its house (<c>roof_recalc</c>). The walls before the player are seen through, and so are the edges of the
    /// roofs on them (<see cref="NearWalls"/>, <c>roof_draw</c>). What stands indoors under a roof is not drawn
    /// (<c>object_draw</c>), and on a roof the pointer finds nothing (<c>roof_hit_test</c>).
    /// </summary>
    internal sealed class HouseView
    {
        private const float FadeSpeed = 9f;         // with the option of slow roofs; the original changes them at once
        private const uint NeverSeeThrough = 0x1;   // OWAF_TRANS_DISALLOW
        private static readonly Vector2Int[] Sides = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };

        private readonly WorldState _world;
        private readonly Func<Vector2Int, bool> _isOutdoors;
        private readonly NearWalls _nearWalls;
        private readonly Vector4[] _seeThrough = new Vector4[Enum.GetValues(typeof(RoofPiece)).Length];
        private readonly Dictionary<Vector2Int, Roof> _roofs = new Dictionary<Vector2Int, Roof>();
        private readonly Dictionary<WorldObject, CornerFade> _walls = new Dictionary<WorldObject, CornerFade>(); // those not whole
        private readonly List<WorldObject> _wholeWalls = new List<WorldObject>();
        private readonly List<CornerFade> _moving = new List<CornerFade>();
        private readonly Stack<Roof> _spread = new Stack<Roof>();
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private Vector2Int? _player;

        /// <param name="roofShades"><c>art/roof/roofshade.mes</c></param>
        public HouseView(WorldState world, Func<Vector2Int, bool> isOutdoors, MesFile roofShades)
        {
            _world = world;
            _isOutdoors = isOutdoors;
            _nearWalls = new NearWalls(world);
            int[] shades = { 255, 200, 80 };
            for (int line = 0; line < shades.Length; line++)
                if (int.TryParse(roofShades?.Get(line), out int shade)) shades[line] = shade;
            for (int piece = 0; piece < _seeThrough.Length; piece++)
                for (int corner = 0; corner < 4; corner++) _seeThrough[piece][corner] = shades[RoofPieces.Shade((RoofPiece)piece, corner)] / 255f;
            world.Placed += (body, tile, _) => Place(body, tile);
            world.IsRoofAt = IsRoofAt;
        }

        /// <summary>A sector has come with its walls and these roofs. What it brings of an open house is open at once.</summary>
        public void Add(List<Roof> roofs)
        {
            foreach (Roof roof in roofs) _roofs[roof.Block] = roof;
            foreach (Roof roof in roofs)
                foreach (Vector2Int side in Sides)
                    if (!roof.IsOpen && _roofs.TryGetValue(roof.Block - side, out Roof before) && before.IsOpen
                        && RoofPieces.GoesOnInto(roof.Piece, side.x, side.y)) Fill(roof, true);
            if (_player is Vector2Int tile) EnterRoof(tile);
            _nearWalls.LookAgain();
            Refresh(isSmooth: false);
        }

        /// <summary>The sector of these roofs goes. Its walls are out of the world already.</summary>
        public void Remove(List<Roof> roofs)
        {
            foreach (Roof roof in roofs)
                if (_roofs.TryGetValue(roof.Block, out Roof known) && known == roof) _roofs.Remove(roof.Block);
            foreach (Roof roof in roofs)
            {
                _moving.Remove(roof.Fade);
                if (roof.IsCovering) PlaceUnder(roof);
            }

            _nearWalls.LookAgain();
            Refresh(isSmooth: false);
        }

        /// <summary>To be told every frame where the player stands.</summary>
        public void Follow(Vector2Int tile, bool isSmooth, float seconds)
        {
            if (tile != _player)
            {
                bool isStep = _player is Vector2Int last && Mathf.Max(Mathf.Abs(tile.x - last.x), Mathf.Abs(tile.y - last.y)) == 1;
                if (!isStep && _player.HasValue)
                {
                    // Taken elsewhere: first everything is whole again (teleport.c:459).
                    _nearWalls.Forget();
                    if (_roofs.TryGetValue(Roof.BlockOf(_player.Value), out Roof left) && left.IsOpen) Fill(left, false);
                }

                _player = tile;
                bool isChanged = EnterRoof(tile);
                isChanged |= _nearWalls.LookFrom(tile);
                if (isChanged || !isStep) Refresh(isSmooth && isStep);
            }

            if (_moving.Count > 0) Move(1f - Mathf.Exp(-FadeSpeed * seconds));
        }

        /// <summary>For the play-throughs: how many roofs there are, how many are gone and how many seen through, what is
        /// drawn over the player, how many walls are seen through and how many of those left out, how many pictures are on
        /// their way, and how many things are not drawn.</summary>
        public string Describe()
        {
            int gone = 0, thin = 0, left = 0, hidden = 0;
            foreach (Roof roof in _roofs.Values)
            {
                if (roof.Fade.IsGone) gone++;
                else if (roof.IsSeeThrough) thin++;
            }

            foreach (CornerFade wall in _walls.Values)
                if (wall.IsGone) left++;
            foreach (WorldObject body in _world.Objects)
                if (body && body.View && body.View.forceRenderingOff) hidden++;
            string over = "none";
            if (_player is Vector2Int tile && _roofs.TryGetValue(Roof.BlockOf(tile), out Roof above) && RoofPieces.Covers(above.Piece, tile.x, tile.y))
                over = above.Fade.IsGone ? "gone" : above.Fade.IsWhole ? "whole" : "part";
            return $"roofs={_roofs.Count} gone={gone} thin={thin} over={over} walls={_walls.Count} left={left} moving={_moving.Count} hidden={hidden}";
        }

        // roof_recalc (0x439D30). Beside a roof everything stays as it was.
        private bool EnterRoof(Vector2Int tile)
        {
            if (!_roofs.TryGetValue(Roof.BlockOf(tile), out Roof roof)) return false;
            bool isUnder = RoofPieces.Covers(roof.Piece, tile.x, tile.y);
            if (isUnder == roof.IsOpen) return false;
            Fill(roof, isUnder);
            return true;
        }

        // roof_fill (0x43A1A0): the house to its borders.
        private void Fill(Roof from, bool isOpen)
        {
            from.IsOpen = isOpen;
            _spread.Push(from);
            while (_spread.Count > 0)
            {
                Roof roof = _spread.Pop();
                foreach (Vector2Int side in Sides)
                {
                    if (!_roofs.TryGetValue(roof.Block + side, out Roof next) || next.IsOpen == isOpen
                        || !RoofPieces.GoesOnInto(next.Piece, side.x, side.y)) continue;
                    next.IsOpen = isOpen;
                    _spread.Push(next);
                }
            }
        }

        private void Refresh(bool isSmooth)
        {
            foreach (Roof roof in _roofs.Values) roof.IsSeeThrough = false;
            foreach (WorldObject wall in _nearWalls.Found.Keys)
                if (_roofs.TryGetValue(Roof.BlockOf(wall.Tile), out Roof roof)) roof.IsSeeThrough = true;
            foreach (Roof roof in _roofs.Values)
                Show(roof.Fade, roof.IsOpen ? Vector4.zero : roof.IsSeeThrough ? _seeThrough[(int)roof.Piece] : Vector4.one, isSmooth);

            foreach (KeyValuePair<WorldObject, CornerFade> known in _walls)
            {
                if (_nearWalls.Found.ContainsKey(known.Key)) continue;
                known.Key.IsSeenThrough = false;
                Show(known.Value, Vector4.one, isSmooth);
            }

            foreach (KeyValuePair<WorldObject, SeeThrough> found in _nearWalls.Found)
            {
                WorldObject wall = found.Key;
                if (!wall.View || (wall.WallFlags & NeverSeeThrough) != 0) continue;
                if (!_walls.TryGetValue(wall, out CornerFade fade)) _walls.Add(wall, fade = new CornerFade(wall.View));
                wall.IsSeenThrough = true;
                Show(fade, LooksOf(wall, found.Value), isSmooth);
            }

            Settle();
        }

        // sub_442520 (0x442520), and object_draw (0x43B5B7): a wall at the far side of its tile is left out where the
        // roof on it is seen through.
        private Vector4 LooksOf(WorldObject wall, SeeThrough towards)
        {
            const float least = 64f / 255f, less = 128f / 255f;
            if (NearWalls.IsFar(wall) && _roofs.TryGetValue(Roof.BlockOf(wall.Tile), out Roof roof) && !roof.IsOpen) return Vector4.zero;
            return towards switch
            {
                SeeThrough.Left => new Vector4(less, 1f, 1f, less),
                SeeThrough.Right => new Vector4(1f, less, less, 1f),
                _ => new Vector4(least, least, least, least),
            };
        }

        private void Show(CornerFade fade, Vector4 looks, bool isSmooth)
        {
            if (fade.Goal == looks) return;
            fade.Goal = looks;
            _moving.Remove(fade);
            if (isSmooth) _moving.Add(fade);
            else fade.Step(1f, _block);
        }

        private void Move(float share)
        {
            for (int i = _moving.Count - 1; i >= 0; i--)
            {
                _moving[i].Step(share, _block);
                if (_moving[i].IsDone) _moving.RemoveAt(i);
            }

            Settle();
        }

        // A roof hides what stands under it as long as it is there: not while it still comes.
        private void Settle()
        {
            foreach (Roof roof in _roofs.Values)
            {
                bool isCovering = !roof.IsOpen && roof.Fade.IsDone;
                if (isCovering == roof.IsCovering) continue;
                roof.IsCovering = isCovering;
                PlaceUnder(roof);
            }

            foreach (KeyValuePair<WorldObject, CornerFade> wall in _walls)
            {
                Place(wall.Key, wall.Key.Tile);
                if (wall.Value.IsWhole) _wholeWalls.Add(wall.Key);
            }

            foreach (WorldObject wall in _wholeWalls) _walls.Remove(wall);
            _wholeWalls.Clear();
        }

        private void PlaceUnder(Roof roof)
        {
            Vector2Int last = roof.Block * RoofPieces.BlockSize;
            for (int y = last.y - RoofPieces.BlockSize + 1; y <= last.y; y++)
                for (int x = last.x - RoofPieces.BlockSize + 1; x <= last.x; x++)
                {
                    var tile = new Vector2Int(x, y);
                    if (_world.ObjectsAt(tile) is not List<WorldObject> here) continue;
                    foreach (WorldObject body in here) Place(body, tile);
                }
        }

        // object_draw (0x43B390) skips a covered tile with everything on it.
        private void Place(WorldObject body, Vector2Int tile)
        {
            SpriteRenderer view = body.View;
            if (!view) return;
            bool isHidden = IsCovered(tile) || (_walls.TryGetValue(body, out CornerFade fade) && fade.IsGone);
            if (view.forceRenderingOff != isHidden) view.forceRenderingOff = isHidden;
        }

        /// <summary>What is on such a tile is not drawn (<c>roof_is_covered_loc</c>, 0x43A030). The piece that hides a tile
        /// from the viewer is the one three tiles before it.</summary>
        public bool IsCovered(Vector2Int tile)
        {
            Vector2Int before = tile + new Vector2Int(3, 3);
            return _roofs.TryGetValue(Roof.BlockOf(before), out Roof roof) && roof.IsCovering && RoofPieces.Covers(roof.Piece, before.x, before.y)
                && !_isOutdoors(tile);
        }

        // roof_hit_test (0x439890): on a see-through piece as well.
        private bool IsRoofAt(Vector3 point)
        {
            Vector3 ground = point + IsoProjection.ScreenOffset(0f, Roof.Height, _world.PixelsPerUnit);
            Vector2Int tile = IsoProjection.WorldToTile(ground, _world.PixelsPerUnit);
            return _roofs.TryGetValue(Roof.BlockOf(tile), out Roof roof) && !roof.IsOpen && roof.IsAt(point, _world.PixelsPerUnit);
        }
    }
}
