using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Actor-dependent costs captured for one path_make query.</summary>
    public readonly struct RouteCosts
    {
        private readonly ArcanumSectorDemo _world;
        private readonly bool _partyTrapKnowledge, _evadeFire;
        private readonly HashSet<Vector2Int> _spellFires;
        private readonly RouteLighting _light;

        internal RouteCosts(ArcanumSectorDemo world, bool partyTrapKnowledge, bool evadeFire,
            HashSet<Vector2Int> spellFires, RouteLighting light)
        {
            _world = world;
            _partyTrapKnowledge = partyTrapKnowledge;
            _evadeFire = evadeFire;
            _spellFires = spellFires;
            _light = light;
        }

        public bool PreferDarkness => _light != null;

        public int HazardCost(Vector2Int tile)
        {
            if (!_world) return 0;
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
                        spotted = ArcanumSectorDemo.KnowsTrap(_partyTrapKnowledge, obj.ObjectFlags);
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

    public sealed partial class ArcanumSectorDemo
    {
        private readonly Dictionary<uint, int> _fireArtFrames = new Dictionary<uint, int>();

        public RouteCosts RouteCostsFor(WorldObject actor, bool useMovementFlags = true)
        {
            Critter critter = actor ? actor.EnsureCritter() : null;
            if (critter == null) return default;
            bool party = UsesPartyTrapKnowledge(actor);
            bool evadeFire = useMovementFlags && CombatStats.Resistance(critter, 1) < 45 && critter.Stats.Effective(Stat.Strength) != 0;
            bool prowling = useMovementFlags && (actor.CritterFlags & 1) != 0 && critter.Skills.BasicTraining(BasicSkill.Prowling) == SkillTraining.None;
            HashSet<Vector2Int> fires = null;
            if (evadeFire)
            {
                foreach (SpellVisual visual in _spellVisuals)
                {
                    if (!visual.Target || visual.Target.Type != ObjectType.Scenery || visual.Target.Off
                        || (visual.Target.ObjectFlags & 3) != 0 || !visual.FireGoal) continue;
                    fires ??= new HashSet<Vector2Int>();
                    fires.Add(visual.Target.Tile);
                }
            }
            return new RouteCosts(this, party, evadeFire, fires, prowling ? CaptureRouteLighting() : null);
        }

        // object.c:2756 starts the scenery's automatic animation when it has multiple frames or an
        // animating sound. The fire goal is independent of the Unity animation display option.
        internal bool SceneryHasFireGoal(WorldObject scenery)
        {
            if ((scenery.SceneryFlags & 0x11) != 0x10) return false; // IS_FIRE, NO_AUTO_ANIMATE
            if (!_fireArtFrames.TryGetValue(scenery.ArtId, out int frames))
            {
                frames = _art != null ? _art.FrameCount(ResolveObjectArt(scenery.ArtId)) : 0;
                _fireArtFrames[scenery.ArtId] = frames;
            }
            return frames > 1 || (frames == 1 && scenery.SoundEffect != 0);
        }

        private static void SetRouteObjectLight(WorldObject body, ObjectInstance instance, ObjectProtoInfo proto)
        {
            uint aid = instance?.LightAid ?? proto?.LightAid ?? 0;
            if (ArtId.Type(aid) != ArtId.TypeLight) return;
            body.LightArtId = aid;
            body.LightFlags = instance?.LightFlags ?? proto?.LightFlags ?? 0;
            body.LightColor = instance?.LightColor ?? proto?.LightColor ?? 0;
            body.LightStartTime = Time.time;
        }
    }
}
