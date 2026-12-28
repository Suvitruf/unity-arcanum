using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Combat
{
    /// <summary>Projectile traversal for magictech_check_los: wall edges, open portals and authored cover.</summary>
    public static class SpellGeometry
    {
        private const uint ShootThrough = 0x20, SeeThrough = 0x10, Cover = 0x4000, Passwalled = 0x100000;

        public static bool CanReach(Vector2Int source, Vector2Int target,
            Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt, WorldObject targetObject = null, bool aiSelection = false, bool ignoreCoverCost = false)
        {
            return (ignoreCoverCost || CombatGeometry.HasStraightPath(source, target))
                && Trace(source, target, objectsAt, targetObject, aiSelection, ignoreCoverCost, out _, out _);
        }

        internal static bool Trace(Vector2Int source, Vector2Int target, Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt,
            WorldObject targetObject, bool aiSelection, bool ignoreCoverCost, out int cost, out WorldObject blocker)
        {
            cost = 0;
            blocker = null;
            if (source == target) return true;
            int x = source.x, y = source.y;
            int dx = Math.Abs(target.x - x), dy = Math.Abs(target.y - y);
            int sx = x < target.x ? 1 : -1, sy = y < target.y ? 1 : -1, error = dx - dy;
            while (x != target.x || y != target.y)
            {
                var from = new Vector2Int(x, y);
                int twice = error * 2;
                if (twice > -dy) { error -= dy; x += sx; }
                if (twice < dx) { error += dx; y += sy; }
                int rotation = IsoProjection.DirFromDelta(x - from.x, y - from.y);
                if (!Traverse(from, rotation, rotation, target, targetObject, objectsAt, aiSelection, ignoreCoverCost, false, ref cost, ref blocker))
                    return !aiSelection && blocker && (blocker.ObjectFlags & ShootThrough) != 0 && cost < 100;
                if (!ignoreCoverCost && cost >= 100) return false;
            }
            return true;
        }

        /// <summary>What lies between a sound and a listener (<c>sub_4AF640</c>, ai.c:4138 —
        /// <c>object_calc_traversal_cost</c> with <c>OBJ_TRAVERSAL_SOUND</c>, object.c:3043): along the
        /// straight line, 2 for every wall on an edge crossed — a window and a doorway's frame are walls
        /// too —, 1 for a door that is shut and whole, 8 for every step onto a soundproof tile. Nothing
        /// on the same tile. The result is taken off the distance at which the sound is heard.</summary>
        public static int SoundCost(Vector2Int source, Vector2Int target,
            Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt, Func<Vector2Int, bool> isSoundproof)
        {
            if (source == target || objectsAt == null) return 0;
            int cost = 0;
            int x = source.x, y = source.y;
            int dx = Math.Abs(target.x - x), dy = Math.Abs(target.y - y);
            int sx = x < target.x ? 1 : -1, sy = y < target.y ? 1 : -1, error = dx - dy;
            while (x != target.x || y != target.y)
            {
                var from = new Vector2Int(x, y);
                int twice = error * 2;
                if (twice > -dy) { error -= dy; x += sx; }
                if (twice < dx) { error += dx; y += sy; }
                cost += SoundStep(from, IsoProjection.DirFromDelta(x - from.x, y - from.y), objectsAt, isSoundproof);
            }

            return cost;
        }

        // A step across a corner is weighed as the two ways round it, like every traversal (object.c:2985).
        private static int SoundStep(Vector2Int from, int rotation,
            Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt, Func<Vector2Int, bool> isSoundproof)
        {
            if ((rotation & 1) == 0)
            {
                int ccw = (rotation + 7) % 8, cw = (rotation + 1) % 8;
                return SoundStep(from, ccw, objectsAt, isSoundproof)
                    + SoundStep(from + IsoProjection.DirDelta[ccw], cw, objectsAt, isSoundproof)
                    + SoundStep(from, cw, objectsAt, isSoundproof)
                    + SoundStep(from + IsoProjection.DirDelta[cw], ccw, objectsAt, isSoundproof);
            }

            Vector2Int to = from + IsoProjection.DirDelta[rotation];
            int cost = SoundEdge(objectsAt(from), rotation);
            if (isSoundproof != null && isSoundproof(to)) cost += 8;
            return cost + SoundEdge(objectsAt(to), (rotation + 4) % 8);
        }

        private static int SoundEdge(IReadOnlyList<WorldObject> objects, int edge)
        {
            if (objects == null) return 0;
            int cost = 0;
            foreach (WorldObject obj in objects)
            {
                if (!obj || obj.Off || (obj.ObjectFlags & 1) != 0) continue;
                if (obj.Type != ObjectType.Wall && obj.Type != ObjectType.Portal) continue;
                int rotation = (int)((obj.ArtId >> 11) & 7);
                if ((rotation & 1) == 0) rotation++;
                if (rotation != edge) continue;
                if (obj.Type == ObjectType.Wall) cost += 2;
                else if (!obj.IsOpen && (obj.ArtId & 0x200) == 0) cost += 1; // shut, and not broken down
            }

            return cost;
        }

        // A live projectile tests its outgoing edge including objects on the next tile. Cover costs
        // do not stop it (combat.c:640); only an actual blocking handle intercepts. A shut door is one, a gate or
        // a curtain too (flags 0xD at 0x4B2BFE). A creature is not: they are all OF_SHOOT_THROUGH.
        internal static WorldObject ProjectileObstacle(Vector2Int from, Vector2Int to,
            Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt)
        {
            int rotation = IsoProjection.DirFromDelta(to.x - from.x, to.y - from.y);
            int cost = 0;
            WorldObject blocker = null;
            Traverse(from, rotation, rotation, from, null, objectsAt, true, true, true, ref cost, ref blocker);
            return blocker;
        }

        private static bool Traverse(Vector2Int from, int rotation, int originalRotation, Vector2Int target,
            WorldObject targetObject, Func<Vector2Int, IReadOnlyList<WorldObject>> objectsAt, bool aiSelection, bool ignoreCoverCost,
            bool doorsBlock, ref int cost, ref WorldObject blocker)
        {
            if ((rotation & 1) == 0)
            {
                int ccw = (rotation + 7) % 8, cw = (rotation + 1) % 8;
                return Traverse(from, ccw, originalRotation, target, targetObject, objectsAt, aiSelection, ignoreCoverCost, doorsBlock, ref cost, ref blocker)
                    && Traverse(from + IsoProjection.DirDelta[ccw], cw, originalRotation, target, targetObject, objectsAt, aiSelection, ignoreCoverCost, doorsBlock, ref cost, ref blocker)
                    && Traverse(from, cw, originalRotation, target, targetObject, objectsAt, aiSelection, ignoreCoverCost, doorsBlock, ref cost, ref blocker)
                    && Traverse(from + IsoProjection.DirDelta[cw], ccw, originalRotation, target, targetObject, objectsAt, aiSelection, ignoreCoverCost, doorsBlock, ref cost, ref blocker);
            }
            Vector2Int to = from + IsoProjection.DirDelta[rotation];
            return Inspect(objectsAt(from), rotation, originalRotation, true, false, targetObject, aiSelection, ignoreCoverCost, doorsBlock, ref cost, ref blocker)
                && Inspect(objectsAt(to), (rotation + 4) % 8, originalRotation, false, to == target, targetObject, aiSelection, ignoreCoverCost, doorsBlock, ref cost, ref blocker);
        }

        private static bool Inspect(IReadOnlyList<WorldObject> objects, int edge, int originalRotation, bool wallsOnly,
            bool skipObjects, WorldObject targetObject, bool aiSelection, bool ignoreCoverCost, bool doorsBlock, ref int cost, ref WorldObject blocker)
        {
            if (objects == null) return true;
            foreach (WorldObject obj in objects)
            {
                if (!obj || obj.Off || (obj.ObjectFlags & 1) != 0 || obj == targetObject) continue;
                bool obstacle;
                if (obj.Type == ObjectType.Wall || obj.Type == ObjectType.Portal)
                {
                    int rotation = (int)((obj.ArtId >> 11) & 7);
                    if ((rotation & 1) == 0) rotation++;
                    if (rotation != edge) continue;
                    if (obj.Type == ObjectType.Portal)
                        obstacle = !obj.IsOpen && (obj.ArtId & 0x200) == 0;
                    else
                    {
                        int piece = (int)((obj.ArtId >> 14) & 0x3F);
                        bool window = piece == 10 || piece == 13 || piece == 14 || piece == 17 || piece == 18 || piece == 19;
                        bool opening = window || piece == 22 || piece == 25 || piece == 26 || piece == 29 || piece == 30 || piece == 31 || piece == 32;
                        // Walls/windows return a blocking handle before projectile cost accounting. The
                        // caller then permits that terminal obstruction only if OF_SHOOT_THROUGH is set.
                        if ((!opening && (obj.SpellFlags & Passwalled) == 0) ||
                            (window && (originalRotation & 1) == 0))
                        { blocker = obj; return false; }
                        // Passwall removes the hard wall test; projectile cover flags still apply.
                        obstacle = !opening;
                    }
                }
                else
                {
                    if (wallsOnly || skipObjects) continue;
                    if (obj.Type == ObjectType.Pc || obj.Type == ObjectType.Npc)
                    {
                        if (aiSelection || obj.IsDead) continue;
                    }
                    else if (obj.Type != ObjectType.Scenery && obj.Type != ObjectType.Container) continue;
                    obstacle = true;
                }
                if (!obstacle) continue;
                if ((obj.ObjectFlags & ShootThrough) == 0 || (doorsBlock && obj.Type == ObjectType.Portal)) { blocker = obj; return false; }
                cost += (obj.ObjectFlags & SeeThrough) == 0 ? 50 : (obj.ObjectFlags & Cover) != 0 ? 20 : 0;
                if (!ignoreCoverCost && cost >= 100) return false;
            }
            return true;
        }
    }
}
