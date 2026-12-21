using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Script;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>script_resolve_focus_obj (script.c:2992). Membership is independent of ANY/EVERY:
    /// the VM applies that quantifier, and singular operands take the first returned object.</summary>
    public static class ScriptTargets
    {
        public const int MaximumSetObjects = 100;
        public const uint CritterTypes = (1u << (int)ObjectType.Pc) | (1u << (int)ObjectType.Npc);
        public const uint ItemTypes = 0x7FE0; // WEAPON through GENERIC, not containers or carried items
        private static readonly object[] Empty = Array.Empty<object>();

        public static object[] Resolve(Sfo focus, int index, ScriptContext context, WorldObject player,
            Func<WorldObject, IEnumerable<WorldObject>> directFollowers,
            Func<WorldObject, IEnumerable<WorldObject>> allFollowers,
            Func<WorldObject, uint, IEnumerable<WorldObject>> vicinity)
        {
            if (context == null) return Empty;
            WorldObject triggerer = context.Triggerer as WorldObject;
            WorldObject attachee = context.Attachee as WorldObject;
            switch (focus)
            {
                case Sfo.Triggerer: return Single(context.Triggerer);
                case Sfo.Attachee: return Single(context.Attachee);
                case Sfo.ExtraObject: return Single(context.Extra);
                case Sfo.Player: return Single(player);
                case Sfo.LocalObject: return Single((uint)index < context.LocalObjects.Length ? context.LocalObjects[index] : null);
                case Sfo.CurrentLoopedObject: return Single(context.CurrentLoopedObject);
                case Sfo.EveryFollower:
                case Sfo.AnyFollower:
                    return Take(directFollowers?.Invoke(triggerer));
                case Sfo.EveryoneInParty:
                case Sfo.AnyoneInParty:
                    // Retail object_list_party is a singleton outside a multiplayer game. A travelling
                    // NPC follower is part of TEAM, not PARTY (original 0x441310, singleplayer branch).
                    return Single(context.Triggerer);
                case Sfo.EveryoneInTeam:
                case Sfo.AnyoneInTeam:
                {
                    var result = new List<object>();
                    if (triggerer) result.Add(triggerer);
                    if (triggerer && triggerer.Type == ObjectType.Pc) Append(result, allFollowers?.Invoke(triggerer));
                    return result.ToArray();
                }
                case Sfo.EveryoneInGroup:
                case Sfo.AnyoneInGroup:
                {
                    var result = new List<object>();
                    Append(result, directFollowers?.Invoke(triggerer));
                    // The native resolver appends the triggerer after its 100-entry follower loop.
                    // A managed list preserves that result without the original stack-buffer overflow.
                    if (triggerer) result.Add(triggerer);
                    return result.ToArray();
                }
                case Sfo.EveryoneInVicinity:
                case Sfo.AnyoneInVicinity:
                    return attachee ? Take(vicinity?.Invoke(attachee, CritterTypes)) : Empty;
                case Sfo.EverySceneryInVicinity:
                case Sfo.AnySceneryInVicinity:
                    return attachee ? Take(vicinity?.Invoke(attachee, 1u << (int)ObjectType.Scenery)) : Empty;
                case Sfo.EveryContainerInVicinity:
                case Sfo.AnyContainerInVicinity:
                    return attachee ? Take(vicinity?.Invoke(attachee, 1u << (int)ObjectType.Container)) : Empty;
                case Sfo.EveryPortalInVicinity:
                case Sfo.AnyPortalInVicinity:
                    return attachee ? Take(vicinity?.Invoke(attachee, 1u << (int)ObjectType.Portal)) : Empty;
                case Sfo.EveryItemInVicinity:
                case Sfo.AnyItemInVicinity:
                    return attachee ? Take(vicinity?.Invoke(attachee, ItemTypes)) : Empty;
                default: return Empty;
            }
        }

        private static object[] Single(object obj) => obj == null || (obj is UnityEngine.Object unity && !unity)
            ? Empty : new[] { obj };

        private static object[] Take(IEnumerable<WorldObject> objects)
        {
            var result = new List<object>();
            Append(result, objects);
            return result.Count == 0 ? Empty : result.ToArray();
        }

        private static void Append(List<object> result, IEnumerable<WorldObject> objects)
        {
            if (objects == null) return;
            foreach (WorldObject obj in objects)
            {
                if (result.Count >= MaximumSetObjects) break;
                if (obj) result.Add(obj);
            }
        }

        /// <summary>object_list_rect: only loose map instances of the requested types; corpses and
        /// DONTDRAW objects remain eligible, while OFF, DESTROYED and inventory objects do not.</summary>
        public static bool IsVicinityCandidate(WorldObject obj, uint typeMask, RectInt bounds, Vector2Int tile)
        {
            return obj && (typeMask & (1u << (int)obj.Type)) != 0 && !obj.Off
                && (obj.ObjectFlags & 0x1003u) == 0 && string.IsNullOrEmpty(obj.ParentOid)
                && bounds.Contains(tile);
        }

        /// <summary>Native object_list_vicinity_loc + location_screen_rect_to_loc_rect, with pixels in
        /// the original global isometric projection (Y down). The viewport is translated by the
        /// difference between its centre TILE and the attachee tile, then its four corners bound a
        /// tile rectangle. Integer division/rounding deliberately matches location.c.</summary>
        public static RectInt VicinityBounds(Vector2Int center, RectInt viewport)
        {
            if (viewport.width <= 0 || viewport.height <= 0) return default;
            long middleX = (long)viewport.x + viewport.width / 2;
            long middleY = (long)viewport.y + viewport.height / 2;
            long dx = middleX >> 1;
            long centerX = TileAt(middleY - dx), centerY = TileAt(middleY + dx);
            long shiftX = 40L * ((long)center.y - center.x - (centerY - centerX));
            long shiftY = 20L * ((long)center.y + center.x - (centerY + centerX));
            long left = viewport.x + shiftX, top = viewport.y + shiftY;
            long right = left + viewport.width, bottom = top + viewport.height;
            int minX = (int)Math.Max(0, (top - right / 2) / 40);
            int minY = (int)Math.Max(0, (top + left / 2) / 40);
            int maxX = (int)Math.Max(0, (bottom - left / 2) / 40);
            int maxY = (int)Math.Max(0, (bottom + right / 2) / 40);
            if (maxX <= minX || maxY <= minY) return default;
            return new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        private static long TileAt(long pixelCoordinate)
            => pixelCoordinate / 40 - (pixelCoordinate < 0 ? 1 : 0);
    }
}
