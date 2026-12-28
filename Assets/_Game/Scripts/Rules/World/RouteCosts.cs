using System.Collections.Generic;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Actor-dependent costs captured for one path_make query.</summary>
    public readonly struct RouteCosts
    {
        internal const uint PlayerTrapFlag = 0x01000000, SpottedTrapFlag = 0x02000000;

        private readonly ITraversalWorld _world;
        private readonly bool _partyTrapKnowledge, _evadeFire;
        private readonly HashSet<Vector2Int> _spellFires;
        private readonly RouteLighting _light;

        internal RouteCosts(ITraversalWorld world, bool partyTrapKnowledge, bool evadeFire,
            HashSet<Vector2Int> spellFires, RouteLighting light)
        {
            _world = world;
            _partyTrapKnowledge = partyTrapKnowledge;
            _evadeFire = evadeFire;
            _spellFires = spellFires;
            _light = light;
        }

        internal static bool KnowsTrap(bool usesPartyKnowledge, uint flags) => usesPartyKnowledge
            ? (flags & (PlayerTrapFlag | SpottedTrapFlag)) != 0 : (flags & PlayerTrapFlag) == 0;

        public bool PreferDarkness => _light != null;

        public int HazardCost(Vector2Int tile)
        {
            if (_world == null) return 0;
            List<WorldObject> objects = _world.World?.ObjectsAt(tile);
            bool fire = _spellFires != null && _spellFires.Contains(tile);
            bool trapChecked = false, spotted = false;
            if (objects != null)
            {
                foreach (WorldObject obj in objects)
                {
                    if (!obj || obj.Off || (obj.ObjectFlags & 3) != 0) continue;
                    if (!trapChecked && obj.Type == ObjectType.Trap)
                    {
                        trapChecked = true; // get_trap_at_location takes the first trap in the tile list.
                        spotted = KnowsTrap(_partyTrapKnowledge, obj.ObjectFlags);
                    }
                    if (_evadeFire && !fire && obj.Type == ObjectType.Scenery)
                        fire = _world.SceneryHasFireGoal(obj);
                }
            }
            return (spotted ? 80 : 0) + (fire ? 80 : 0);
        }

        public int LightCost(Vector2Int from, Vector2Int to)
        {
            if (_light == null) return 0;
            int difference = _light.Luminance(to) - _light.Luminance(from);
            return difference > 20 ? 40 : difference < -20 ? -6 : 0;
        }
    }
}
