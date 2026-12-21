using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Script;
using UnityEngine;
using UnityEngine.Pool;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private Camera _scriptTargetCamera;

        private object[] ResolveScriptFocus(int type, int index, ScriptContext context)
            => ScriptTargets.Resolve((Sfo)type, index, context, _playerObject,
                DirectFollowersOf, AllFollowersOf, ScriptVicinity);

        private IEnumerable<WorldObject> ScriptVicinity(WorldObject center, uint typeMask)
        {
            if (!center || !_scriptTargetCamera || _worldState == null) yield break;
            Camera camera = _scriptTargetCamera;
            // Express the Unity viewport in native texture pixels, so resolution and orthographic
            // zoom determine the queried area rather than a fixed tile radius.
            float halfHeight = camera.orthographicSize;
            float halfWidth = halfHeight * camera.aspect;
            Vector3 position = camera.transform.position;
            Vector2Int origin = _worldDeltas.RenderOrigin;
            int left = Mathf.RoundToInt((position.x - halfWidth) * PixelsPerUnit) + 40 * (origin.y - origin.x);
            int top = Mathf.RoundToInt(-(position.y + halfHeight) * PixelsPerUnit) + 20 * (origin.y + origin.x);
            var viewport = new RectInt(left, top, Mathf.RoundToInt(2 * halfWidth * PixelsPerUnit),
                Mathf.RoundToInt(2 * halfHeight * PixelsPerUnit));
            RectInt bounds = ScriptTargets.VicinityBounds(LiveTileOf(center) + origin, viewport);
            // Register guarantees unique world membership. Only the local player can be
            // outside that index. Keep a separate snapshot for nested trap/script queries.
            using var lease = ListPool<(WorldObject obj, Vector2Int tile, int order)>.Get(out var candidates);
            IReadOnlyList<WorldObject> objects = _worldState.Objects;
            for (int i = 0; i < objects.Count; i++)
            {
                WorldObject obj = objects[i];
                if (!obj || (typeMask & (1u << (int)obj.Type)) == 0) continue;
                Vector2Int tile = LiveTileOf(obj) + origin;
                if (ScriptTargets.IsVicinityCandidate(obj, typeMask, bounds, tile))
                    candidates.Add((obj, tile, candidates.Count));
            }
            if (_playerObject && _playerObject.IndexedWorld != _worldState)
            {
                Vector2Int tile = LiveTileOf(_playerObject) + origin;
                if (ScriptTargets.IsVicinityCandidate(_playerObject, typeMask, bounds, tile))
                    candidates.Add((_playerObject, tile, candidates.Count));
            }
            bool statics = (typeMask & ((1u << (int)ObjectType.Scenery) | (1u << (int)ObjectType.Portal))) != 0;
            candidates.Sort((a, b) => CompareScriptTargets(a.tile, b.tile, a.order, b.order, statics));
            foreach (var candidate in candidates) yield return candidate.obj;
        }

        private static int CompareScriptTargets(Vector2Int a, Vector2Int b, int aOrder, int bOrder, bool statics)
        {
            Vector2Int aSector = WorldState.SectorOf(a.x, a.y), bSector = WorldState.SectorOf(b.x, b.y);
            int comparison = aSector.y.CompareTo(bSector.y);
            if (comparison != 0) return comparison;
            // Static sector lists visit a complete tile row across all sector columns first;
            // dynamic object-find lists visit a complete sector before the next sector.
            if (statics)
            {
                comparison = a.y.CompareTo(b.y);
                if (comparison != 0) return comparison;
                comparison = a.x.CompareTo(b.x);
            }
            else comparison = aSector.x.CompareTo(bSector.x);
            return comparison != 0 ? comparison : aOrder.CompareTo(bOrder);
        }
    }
}
