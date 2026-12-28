using System;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>The order of <c>object_draw</c> (0x43B390): the rows of the map one after another, y growing; along a row
    /// the tiles with x growing; on a tile the list of its objects from the head. What is flat (OF_FLAT: corpses, rugs,
    /// things on the ground) goes under everything that stands, whatever its tile. A renderer has 16 bits for its order,
    /// too few for a row and a column, so the order is the row and the z the rest: of two with one order the one with the
    /// lesser z is drawn over the other.</summary>
    internal static class DrawOrder
    {
        /// <summary>What a spell shows before its target: over everything that stands, under the roofs.</summary>
        internal const int EffectLayer = 5000;

        internal const int RoofLayer = 20000;

        // Far more than one screen of rows apart, and still above the terrain.
        private const int FlatLayer = -1000, UnderlayLayer = -1500;

        /// <summary>Added to the order of a creature: its shadow falls on everything flat and on nothing that stands.</summary>
        internal const int ShadowLayer = -500;

        private const float JustBehind = PlaceDepth / 4f;
        private const float Apart = 0.1f; // of a place: two who walk between the same things of a tile
        private const float JustBefore = Apart / 2f;

        // The things of one tile have the places -Places to Places - 1. The shipped maps have at most 15 on a tile.
        private const int Places = 25;
        private const float ColumnDepth = 0.001f, PlaceDepth = ColumnDepth / (2 * Places);
        private const uint UnderAll = 0x200; // OSCF_UNDER_ALL

        /// <summary>Puts a body on the map, between two tiles too, and into the order of the tile it is on.</summary>
        /// <param name="world">Knows what stands there.</param>
        public static void Put(WorldObject body, Vector2 at, float pixelsPerUnit, WorldState world)
        {
            Vector2Int tile = Vector2Int.RoundToInt(at);
            if (Walks(body))
            {
                body.WalkKey = KeyAt(at - tile);
                body.TilePlace = PlaceAmong(world?.ObjectsAt(tile), body.WalkKey, body);
            }

            Apply(body, tile, IsoProjection.TileToWorld(at.x, at.y, pixelsPerUnit));
        }

        /// <summary>Puts a missile over the tile under it. In the original it is an object and goes through the lists of the
        /// tiles like whoever walks (0x42F6A0). Here it is no more than a picture.</summary>
        /// <returns>The tile.</returns>
        public static Vector2Int Put(SpriteRenderer missile, Vector3 at, WorldState world)
        {
            Vector2 place = IsoProjection.WorldToMap(at, world.PixelsPerUnit);
            Vector2Int tile = Vector2Int.RoundToInt(place);
            int key = KeyAt(place - tile);
            // It came to the tile last, so it is drawn over whoever has the same place.
            at.z = DepthOf(tile.x, PlaceAmong(world.ObjectsAt(tile), key) + (key < 0 ? -JustBefore : JustBefore));
            missile.transform.position = at;
            missile.sortingOrder = tile.y;
            return tile;
        }

        /// <summary>Puts a body that came to a tile, or changed its looks there, into the list of the tile.</summary>
        public static void Insert(List<WorldObject> here, WorldObject body, Vector2Int tile)
        {
            here.Insert(IndexIn(here, body), body);
            body.TilePlace = float.NaN; // equal to no place, so that it is put into the order whatever its number
            if (Walks(body))
            {
                body.WalkKey = body.TileKey;
                body.TilePlace = PlaceAmong(here, body.WalkKey, body);
                Apply(body, tile, body.transform.position);
            }
            else Number(here, tile);
        }

        /// <summary>Whatever walks takes no number among the things of its tile: it is in the middle, or on its way over
        /// the tile. A corpse lies where it fell and has one.</summary>
        internal static bool Walks(WorldObject body) => WorldState.IsCritter(body) && !body.IsFlat;

        public static float DepthOf(int column, float place = 0f) => -(column * ColumnDepth + place * PlaceDepth);

        /// <summary>For what a spell shows behind a body (0x43B999): among what stands, right before the body, and for a
        /// body that lies before all that stands on its tile.</summary>
        public static int BehindOf(int order, bool isFlat) => isFlat ? order - FlatLayer : order;

        /// <summary>The z that goes with <see cref="BehindOf"/>.</summary>
        public static float DepthBehind(float depth, WorldObject body)
            => (body && body.IsFlat ? DepthOf(body.Tile.x, -Places) : depth) + JustBehind;

        /// <summary>For what a spell shows on the ground around a body: under everything flat.</summary>
        public static int UnderlayOf(int order, bool isFlat) => UnderlayLayer + BehindOf(order, isFlat);

        private static void Apply(WorldObject body, Vector2Int tile, Vector3 position)
        {
            body.DrawnOn = tile;
            position.z = DepthOf(tile.x, body.TilePlace);
            body.transform.position = position;
            if (body.View) body.View.sortingOrder = body.IsFlat ? FlatLayer + tile.y : tile.y;
        }

        /// <summary>By the offset in the data: along the y axis of the map, then along x (<c>sub_4F2230</c>,
        /// <c>sub_4B93F0</c>). 0 in the middle, less behind it, more before it. Walls and doors have no offset. They stand
        /// at an edge, at one that looks at the viewer with the rotations 2 to 5.</summary>
        public static int KeyOf(ObjectType type, int rotation, int offsetX, int offsetY)
            => type is ObjectType.Wall or ObjectType.Portal ? Key(0, rotation > 1 && rotation < 6 ? 19 : -20) : Key(offsetX, offsetY);

        private static int KeyAt(Vector2 aside)
            => Key(Mathf.RoundToInt(IsoProjection.HalfWidth * (aside.y - aside.x)), Mathf.RoundToInt(IsoProjection.HalfHeight * (aside.x + aside.y)));

        private static int Key(int offsetX, int offsetY)
        {
            int across = (offsetX - 40) / 2 + 20, down = offsetY / 2 * 2;
            return (across + down) * 65536 + down - across;
        }

        // sub_4F20A0: where a body goes into the list of its tile.
        private static int IndexIn(List<WorldObject> here, WorldObject body)
        {
            bool isLowest = body.Type == ObjectType.Scenery && (body.SceneryFlags & UnderAll) != 0;
            for (int i = 0; i < here.Count; i++)
            {
                WorldObject other = here[i];
                if (body.IsFlat)
                {
                    if (!other.IsFlat || isLowest) return i;
                    continue;
                }

                // A wall and its door stand at one edge.
                if (body.Type == ObjectType.Wall && other.Type == ObjectType.Portal) return i;
                if (body.Type == ObjectType.Portal && other.Type == ObjectType.Wall) return i + 1;
                if (!other.IsFlat && body.TileKey < other.TileKey) return i;
            }

            return here.Count;
        }

        // What lies, what stands behind the middle and what stands before it are counted apart: a thing that comes later
        // moves few others.
        private static void Number(List<WorldObject> here, Vector2Int tile)
        {
            int lying = -Places, behind = -Places, before = 1;
            bool isBefore = false;
            foreach (WorldObject body in here)
            {
                if (!body || Walks(body)) continue;
                int place;
                if (body.IsFlat) place = Math.Min(lying++, Places - 1);
                else
                {
                    isBefore |= body.TileKey > 0;
                    place = isBefore ? Math.Min(before++, Places - 1) : Math.Min(behind++, -1);
                }

                if (body.TilePlace == place) continue;
                body.TilePlace = place;
                Apply(body, tile, body.transform.position);
            }
        }

        // sub_4F20A0 for whoever walks: before the first thing with a greater key. That is 0 in the middle, whatever comes,
        // but for others who walk there: of two with one key the later comer is drawn over the other.
        private static float PlaceAmong(List<WorldObject> here, int key, WorldObject self = null)
        {
            float place = 0f;
            if (here == null) return place;
            foreach (WorldObject body in here)
            {
                if (key == 0) break;
                if (body.IsFlat || Walks(body)) continue;
                if (body.TileKey > key)
                {
                    place = Mathf.Min(place, body.TilePlace - 0.5f);
                    break;
                }

                place = Mathf.Max(place, body.TilePlace + 0.5f);
            }

            float behind = place - 0.5f, before = place + 0.5f;
            float over = behind, under = before;
            bool isLater = true;
            foreach (WorldObject body in here)
            {
                if (ReferenceEquals(body, self)) isLater = false;
                else if (!Walks(body) || body.TilePlace <= behind || body.TilePlace >= before) continue;
                else if (body.WalkKey < key || (body.WalkKey == key && isLater)) over = Mathf.Max(over, body.TilePlace);
                else under = Mathf.Min(under, body.TilePlace);
            }

            if (place > over && place < under) return place;
            if (under - over < 2f * Apart) return (over + under) / 2f;
            return place <= over ? over + Apart : under - Apart;
        }
    }
}
