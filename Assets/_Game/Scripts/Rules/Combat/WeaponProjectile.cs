using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    /// <summary>One missile of a weapon, a throw or a trap. <c>path_make_straight</c> samples the line on the screen every
    /// ten pixels, and as the missile leaves a tile it tests what is there (0x42F6A0, 0x4B2870). Behind its aim it goes on
    /// along the same line, as far again and again.</summary>
    public sealed class WeaponProjectile
    {
        private readonly Vector2Int _origin, _aim, _screenDelta;
        private readonly int _pixels, _range;
        private readonly WorldObject _attacker, _target;
        private readonly bool _groundTarget, _grows;
        private bool _onTarget, _testEdges;
        private int _sample;
        private Vector2Int _tile, _aside;

        public WorldObject Struck { get; private set; }
        public bool Diverted { get; private set; }
        public bool Expired { get; private set; }
        public bool Finished { get; private set; }
        public Vector2Int Tile => _tile;
        public int Sample => _sample;
        public bool OnTarget => _onTarget;
        public bool TestEdges => _testEdges;

        /// <summary>Pixels of the screen from the middle of the first tile, y down.</summary>
        public Vector2Int Offset { get; private set; }

        private int SamplesPerLeg => _pixels / 10 + 1;

        /// <summary>The size of its picture.</summary>
        public float Scale { get; private set; } = 1f;

        /// <param name="grows">For whatever does not come from a weapon: it is twice as large in the middle of its way and
        /// half as large at the ends, as if it flew in an arc.</param>
        public WeaponProjectile(Vector2Int start, Vector2Int aim, int range, WorldObject attacker, WorldObject target,
            bool hit, bool groundTarget = false, bool grows = false)
        {
            _origin = _tile = start;
            _aim = aim;
            _range = Mathf.Max(0, range);
            _attacker = attacker;
            _target = target;
            _groundTarget = groundTarget;
            _grows = grows;
            _onTarget = hit;
            _testEdges = groundTarget;
            _screenDelta = OnScreen(aim - start);
            _pixels = CombatGeometry.PathPixels(aim - start);
        }

        /// <summary>The way back of a boomerang, past everybody (0x435A00). It ends its step first and turns where it is
        /// then, which is seldom the middle of a tile.</summary>
        /// <param name="stride">Samples of the path in one step.</param>
        public WeaponProjectile Back(Vector2Int home, int stride)
        {
            Vector2Int offset = _pixels > 0 ? OffsetAt((_sample + stride - 1) / stride * stride - 1) : Offset, tile = TileUnder(offset);
            var back = new WeaponProjectile(tile, home, int.MaxValue, _attacker, null, true, groundTarget: true);
            back._aside = back.Offset = offset - OnScreen(tile - _origin);
            return back;
        }

        public static int MissileCount(Weapon weapon, Critter actor) =>
            weapon.Skill == WeaponSkill.Bow && actor.Skills.BasicTraining(BasicSkill.Bow) >= SkillTraining.Expert ? 2 : 1;

        public void Restore(int sample, Vector2Int tile, bool onTarget, bool testEdges)
        {
            _sample = Math.Max(0, sample);
            _tile = tile;
            _onTarget = onTarget;
            _testEdges = testEdges;
            if (_sample > 0 && _pixels > 0) Offset = OffsetAt(_sample - 1);
        }

        public Vector3 PlaceAt(float pixelsPerUnit) => IsoProjection.TileToWorld(_origin.x, _origin.y, pixelsPerUnit)
            + IsoProjection.ScreenOffset(Offset.x, Offset.y, pixelsPerUnit);

        /// <summary>Goes on until so many samples of the path are done, through every tile on the way.</summary>
        /// <returns>True when the flight is over.</returns>
        public bool Advance(int samples, Func<WorldObject, Vector2Int> liveTile,
            Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt, Func<bool> intercept)
        {
            if (Finished) return true;
            if (_pixels == 0)
            {
                if (_onTarget && _target && liveTile(_target) == _tile) Struck = _target;
                else Expired = !_groundTarget;
                return Finished = true;
            }

            while (_sample < samples)
            {
                Vector2Int offset = OffsetAt(_sample++), next = TileUnder(offset);
                if (next != _tile)
                {
                    if (_grows) Scale = SizeFrom(_attacker ? liveTile(_attacker) : _origin);
                    if (LeavesTile(next, liveTile, objectsAt, intercept)) return Finished = true;
                    _tile = next;
                }

                Offset = offset;
            }

            return false;
        }

        private static Vector2Int OnScreen(Vector2Int way) => new Vector2Int(40 * (way.y - way.x), 20 * (way.y + way.x));

        private Vector2Int TileUnder(Vector2Int offset) => _origin + new Vector2Int(
            Mathf.FloorToInt((20 + offset.y - (offset.x >> 1)) / 40f), Mathf.FloorToInt((20 + offset.y + (offset.x >> 1)) / 40f));

        private Vector2Int OffsetAt(int sample)
        {
            int leg = sample / SamplesPerLeg, along = Mathf.Min((sample % SamplesPerLeg + 1) * 10 - 1, _pixels);
            return _aside + leg * _screenDelta + new Vector2Int(PixelOffset(_screenDelta.x, along), PixelOffset(_screenDelta.y, along));
        }

        private int PixelOffset(int component, int along) =>
            Math.Sign(component) * (int)(((long)Math.Abs(component) * along + _pixels / 2) / _pixels);

        // The percents of 0x4B2870 (arcanum-ce has them wrong), by the tile that is left. The mark is where the last whole leg ended.
        private float SizeFrom(Vector2Int attacker)
        {
            Vector2Int mark = _origin + Mathf.Max(1, (_sample - 1) / SamplesPerLeg) * (_aim - _origin);
            int whole = CombatGeometry.TileDistance(attacker, mark), left = CombatGeometry.TileDistance(_tile, mark);
            return left == 0 || left >= whole ? 0.5f : (200 - 150 * Mathf.Abs(whole - 2 * left) / whole) / 100f;
        }

        private bool LeavesTile(Vector2Int next, Func<WorldObject, Vector2Int> liveTile,
            Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt, Func<bool> intercept)
        {
            if (_groundTarget && _tile == _aim) return true;
            if (_onTarget)
            {
                if (_target && liveTile(_target) == _tile) { Struck = _target; return true; }
            }
            else
            {
                if (_testEdges) Struck = SpellGeometry.ProjectileObstacle(_tile, next, objectsAt);
                IReadOnlyList<WorldObject> here = Struck ? null : objectsAt(_tile);
                for (int i = 0; here != null && i < here.Count && !Struck; i++)
                    if (IsBystander(here[i]) && intercept()) Struck = here[i];
                if (Struck) { Diverted = true; return true; }
            }
            // combat.c:603 writes the new flags to the projectile; the current cell still uses the
            // pre-existing copy. The next cell starts looking for an obstruction or bystander.
            if (_tile == _aim) { _onTarget = false; _testEdges = true; }
            Expired = CombatGeometry.TileDistance(_origin, _tile) > _range;
            return Expired;
        }

        private bool IsBystander(WorldObject obj) => obj && obj != _target && obj != _attacker && !obj.IsDead
            && !obj.Off && (obj.ObjectFlags & 3) == 0 && (obj.Type == ObjectType.Pc || obj.Type == ObjectType.Npc);
    }
}
