using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    /// <summary>One ordinary weapon missile. Native path_make_straight samples a projected pixel line at
    /// ten-pixel intervals. anim.c:10910 tests occupancy as the missile leaves each crossed tile.</summary>
    public sealed class WeaponProjectile
    {
        private readonly Vector2Int _origin, _aim, _screenDelta;
        private readonly int _pixels, _range;
        private readonly float _flightPixels;
        private readonly WorldObject _attacker, _target;
        private readonly bool _groundTarget;
        private bool _onTarget, _testEdges;
        private int _sample;
        private Vector2Int _tile;

        public WorldObject Struck { get; private set; }
        public bool Diverted { get; private set; }
        public bool Expired { get; private set; }
        public bool Finished { get; private set; }
        public Vector2Int Tile => _tile;
        public Vector2 End { get; }
        public int Sample => _sample;
        public bool OnTarget => _onTarget;
        public bool TestEdges => _testEdges;
        public float Progress { get; private set; }

        public WeaponProjectile(Vector2Int start, Vector2Int aim, int range, WorldObject attacker, WorldObject target,
            bool hit, bool groundTarget = false)
        {
            _origin = _tile = start;
            _aim = aim;
            _range = Mathf.Max(0, range);
            _attacker = attacker;
            _target = target;
            _groundTarget = groundTarget;
            _onTarget = hit;
            _testEdges = groundTarget;
            Vector2Int delta = aim - start;
            _screenDelta = new Vector2Int(40 * (delta.y - delta.x), 20 * (delta.y + delta.x));
            _pixels = Mathf.Max(Mathf.Abs(_screenDelta.x), Mathf.Abs(_screenDelta.y));
            // The outgoing edge from range + 1 must still be examined before a miss expires.
            float length = (_range + 2f) / Mathf.Max(1, CombatGeometry.TileDistance(start, aim));
            End = (Vector2)start + (Vector2)delta * length;
            _flightPixels = _pixels * length;
        }

        public static int MissileCount(Weapon weapon, Critter actor) =>
            weapon.Skill == WeaponSkill.Bow && actor.Skills.BasicTraining(BasicSkill.Bow) >= SkillTraining.Expert ? 2 : 1;

        public void Restore(int sample, Vector2Int tile, bool onTarget, bool testEdges, float progress = 0f)
        {
            _sample = Math.Max(0, sample);
            _tile = tile;
            _onTarget = onTarget;
            _testEdges = testEdges;
            Progress = Mathf.Clamp01(progress);
        }

        /// <summary>Advance through every crossed cell, including when a single frame spans the whole flight.</summary>
        public bool Advance(float fraction, Func<WorldObject, Vector2Int> liveTile,
            Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt, WorldObject player, Func<bool> intercept)
        {
            if (Finished) return true;
            if (_pixels == 0)
            {
                if (_onTarget && _target && liveTile(_target) == _tile) Struck = _target;
                else Expired = !_groundTarget;
                return Finished = true;
            }
            Progress = Mathf.Clamp01(fraction);
            float reached = Progress * _flightPixels;
            int samplesPerLeg = _pixels / 10 + 1;
            while (true)
            {
                int leg = _sample / samplesPerLeg;
                int along = Mathf.Min((_sample % samplesPerLeg + 1) * 10 - 1, _pixels);
                if (leg * _pixels + along > reached) break;
                _sample++;
                int sx = leg * _screenDelta.x + PixelOffset(_screenDelta.x, along);
                int sy = leg * _screenDelta.y + PixelOffset(_screenDelta.y, along);
                var next = _origin + new Vector2Int(Mathf.FloorToInt((20 + sy - (sx >> 1)) / 40f),
                    Mathf.FloorToInt((20 + sy + (sx >> 1)) / 40f));
                if (next == _tile) continue;
                if (LeavesTile(next, liveTile, objectsAt, player, intercept)) return Finished = true;
                _tile = next;
            }
            if (fraction < 1f) return false;
            Expired = true;
            return Finished = true;
        }

        private int PixelOffset(int component, int along) =>
            Math.Sign(component) * (int)(((long)Math.Abs(component) * along + _pixels / 2) / _pixels);

        private bool LeavesTile(Vector2Int next, Func<WorldObject, Vector2Int> liveTile,
            Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt, WorldObject player, Func<bool> intercept)
        {
            if (_groundTarget && _tile == _aim) return true;
            if (_onTarget)
            {
                if (_target && liveTile(_target) == _tile) { Struck = _target; return true; }
            }
            else
            {
                if (_testEdges) Struck = SpellGeometry.ProjectileObstacle(_tile, next, objectsAt);
                if (!Struck)
                {
                    IReadOnlyList<WorldObject> objects = objectsAt(_tile);
                    if (objects != null)
                    {
                        for (int i = objects.Count - 1; i >= 0; i--)
                        {
                            WorldObject obj = objects[i];
                            if (obj != player && IsBystander(obj) && intercept()) { Struck = obj; break; }
                        }
                    }
                    // The PC is tracked by its controller, outside the world's object-picking index.
                    if (!Struck && IsBystander(player) && liveTile(player) == _tile && intercept()) Struck = player;
                }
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
