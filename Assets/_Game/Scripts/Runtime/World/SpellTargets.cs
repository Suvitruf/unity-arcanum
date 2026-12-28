using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Tiles;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>Whom and what a spell may be cast at, and whom it then reaches (<c>target.c</c>).</summary>
    public sealed class SpellTargets
    {
        private readonly ISpellWorld _world;
        private readonly ActorControllers _controllers;

        internal SpellTargets(ISpellWorld world, ActorControllers controllers)
        {
            _world = world;
            _controllers = controllers;
        }

        private WorldState State => _world.Map.State;

        /// <summary>Range, sight and target of a cast. May take a tile in place of a thing that does not fit.</summary>
        internal CastResult Check(Critter caster, Spell spell, ref SpellTargetRow selection, SpellOrigin origin)
        {
            WorldObject target = selection.Object;
            Vector2Int? tile = selection.Tile;
            if (spell == null || !spell.Enabled) return CastResult.Disallowed;
            WorldObject source = origin.Parent ? origin.Parent : caster?.Body;
            WorldObject actual = origin.Parent ? origin.Source : source;
            if (source && caster != null && source == caster.Body && !_world.Combat.IsTurn(caster)) return CastResult.NoActionPoints;
            if (source && source == actual && ((source.SpellFlags & 0x1000) != 0 ||
                (caster != null && caster.Stats.Effective(Stat.Intelligence) < 5))) return CastResult.Disallowed;
            if (Casting.Forbidden(source, spell, target)) return CastResult.Disallowed;
            SpellTargetParameters parameters = spell.StageTargets[(int)SpellStage.Begin];
            if (parameters == null) return CastResult.Ok; // Legacy hand-built spells have no native program.
            Vector2Int destination = tile ?? (target ? _world.LiveTileOf(target) : source ? _world.LiveTileOf(source) : Vector2Int.zero);
            if (source)
            {
                Vector2Int from = _world.LiveTileOf(source);
                if ((!target || (target.ObjectFlags & 0x1000) == 0) && CombatGeometry.TileDistance(from, destination) > spell.Range)
                    return CastResult.Disallowed;
                if ((!target || string.IsNullOrEmpty(target.ParentOid)) && State != null &&
                    !SpellGeometry.CanReach(from, destination, ObjectsAt, target)) return CastResult.NoSight;
            }
            // Self-centered area programs select their victims after the cast; NO_SELF rejects those victims.
            bool selfArea = (parameters.Flags & SpellTargetFlags.Self) != 0
                && (parameters.Flags & (SpellTargetFlags.ObjRadius | SpellTargetFlags.Cone | SpellTargetFlags.AllPartyCritters)) != 0;
            bool acceptsTile = (parameters.Flags & SpellTargetFlags.Tile) != 0;
            if (!selfArea && target && ((acceptsTile && (parameters.Flags & SpellTargetFlags.Object) == 0) ||
                !Matches(parameters, target, source, actual, origin.Attacker)))
            {
                if (!source || source.Type == ObjectType.Pc || !acceptsTile) return CastResult.Disallowed;
                var area = new SpellTargetParameters
                {
                    Flags = parameters.Flags | SpellTargetFlags.TileRadius | SpellTargetFlags.TileIndoorOrOutdoorMatch,
                    Radius = 2,
                };
                foreach (Vector2Int candidate in AreaTiles(area, destination, source))
                {
                    if (!MatchesTile(area, candidate, source)) continue;
                    selection = new SpellTargetRow(null, candidate);
                    return CastResult.Ok;
                }
                return CastResult.Disallowed;
            }
            if (tile.HasValue && !MatchesTile(parameters, destination, source)) return CastResult.Disallowed;
            return CastResult.Ok;
        }

        /// <summary>The rows a stage of the spell works on, one after the other.</summary>
        internal IEnumerable<SpellTargetRow> OfStage(MaintainedSpell run, SpellStage stage)
        {
            SpellTargetParameters parameters = run.Spell.StageTargets[(int)stage];
            return Collect(run, parameters);
        }

        /// <summary>Whom of the row a component works on.</summary>
        internal IEnumerable<WorldObject> OfComponent(MaintainedSpell run, SpellComponent component)
        {
            WorldObject caster = run.Parent;
            Vector2Int origin = run.CurrentTile ?? run.TargetTile ?? (run.TargetObject ? _world.LiveTileOf(run.TargetObject)
                : caster ? _world.LiveTileOf(caster) : Vector2Int.zero);
            var currentTargets = run.CurrentTargetObjects.Count > 0 ? new List<WorldObject>(run.CurrentTargetObjects)
                : new List<WorldObject> { run.CurrentTargetObject };
            var matching = new List<WorldObject>();
            foreach (WorldObject current in currentTargets)
            {
                if (current)
                {
                    if (!Matches(component.Targets, current, caster, run.SourceObject, run.ResponsibleActor)) continue;
                    if ((component.Targets.Flags & SpellTargetFlags.ObjRadius) != 0
                        && CombatGeometry.TileDistance(origin, _world.LiveTileOf(current)) > component.Targets.Radius) continue;
                    if ((component.Targets.Flags & SpellTargetFlags.Tile) != 0
                        && (component.Targets.Flags & (SpellTargetFlags.Object | SpellTargetFlags.ObjRadius | SpellTargetFlags.Self)) == 0) continue;
                }
                else
                {
                    ulong flags = component.Targets.Flags;
                    if ((flags & (SpellTargetFlags.Object | SpellTargetFlags.ObjRadius | SpellTargetFlags.Self)) != 0
                        && (flags & (SpellTargetFlags.Tile | SpellTargetFlags.List)) == 0) continue;
                    if (!MatchesTile(component.Targets, origin, caster)) continue;
                }
                matching.Add(current);
            }
            if (matching.Count == 0) return matching;
            if (component.ApplyTargets.Flags != 0)
            {
                // sub_453D40 redirects the current target and keeps it for later components in this row.
                ulong apply = component.ApplyTargets.Flags;
                if ((apply & SpellTargetFlags.Self) != 0) matching = new List<WorldObject> { caster };
                if ((apply & SpellTargetFlags.Source) != 0) matching = new List<WorldObject> { run.SourceObject };
                if ((apply & SpellTargetFlags.Summoned) != 0) matching = new List<WorldObject>(run.CurrentSummons);
                // sub_453D40 uses the current object for OFFSCREEN and the original selection otherwise.
                if ((apply & SpellTargetFlags.Tile) != 0)
                {
                    if ((apply & SpellTargetFlags.TileOffscreen) != 0)
                    {
                        if (matching.Count > 0 && matching[0]) run.CurrentTile = _world.LiveTileOf(matching[0]);
                    }
                    else run.CurrentTile = run.TargetTile ?? (run.TargetObject ? _world.LiveTileOf(run.TargetObject) : origin);
                }
                run.CurrentTargetObjects.Clear();
                run.CurrentTargetObjects.AddRange(matching);
                run.CurrentTargetObject = matching.Count > 0 ? matching[0] : null;
            }
            return matching;
        }

        private List<SpellTargetRow> Collect(MaintainedSpell run, SpellTargetParameters parameters)
        {
            var result = new List<SpellTargetRow>();
            if (parameters == null) { result.Add(new SpellTargetRow(run.TargetObject, run.TargetTile)); return result; }
            var objects = new HashSet<WorldObject>();
            var tiles = new HashSet<Vector2Int>();
            bool Add(WorldObject obj)
            {
                if (!obj || (obj.ObjectFlags & 1) != 0 || !objects.Add(obj)) return false;
                result.Add(new SpellTargetRow(obj));
                return true;
            }
            void AddTile(Vector2Int tile)
            {
                if (tiles.Add(tile)) result.Add(new SpellTargetRow(null, tile));
            }

            ulong flags = parameters.Flags;
            WorldObject caster = run.Parent;
            WorldObject source = run.SourceObject ? run.SourceObject : caster;
            Vector2Int origin = run.TargetTile ?? (run.TargetObject ? _world.LiveTileOf(run.TargetObject)
                : caster ? _world.LiveTileOf(caster) : Vector2Int.zero);
            if ((flags & SpellTargetFlags.ObjNoSelf) == 0)
            {
                if ((flags & SpellTargetFlags.Self) != 0 && caster && !caster.Off) Add(caster);
                if ((flags & SpellTargetFlags.Source) != 0 && source && !source.Off) Add(source);
            }
            if ((flags & SpellTargetFlags.ParentObj) != 0) Add(caster);
            if ((flags & SpellTargetFlags.AttackerObj) != 0) Add(run.ResponsibleActor);
            if ((flags & SpellTargetFlags.Object) != 0 && run.TargetObject) Add(run.TargetObject);
            if ((flags & SpellTargetFlags.Summoned) != 0)
                foreach (WorldObject summoned in run.SummonedObjects) Add(summoned);
            if ((flags & SpellTargetFlags.Tile) != 0 && run.TargetTile.HasValue) AddTile(run.TargetTile.Value);
            if ((flags & SpellTargetFlags.TileSelf) != 0 && source) AddTile(_world.LiveTileOf(source));

            if ((flags & (SpellTargetFlags.ObjRadius | SpellTargetFlags.Cone)) != 0)
            {
                var predicates = new SpellTargetParameters
                {
                    Flags = (flags & ~SpellTargetFlags.Tile) | SpellTargetFlags.Object,
                    RequiredSpellFlags = parameters.RequiredSpellFlags,
                    ExcludedSpellFlags = parameters.ExcludedSpellFlags,
                };
                int added = 0;
                foreach (WorldObject raw in All(caster))
                {
                    if (raw.Type == ObjectType.Projectile || CombatGeometry.TileDistance(origin, _world.LiveTileOf(raw)) > parameters.Radius) continue;
                    WorldObject candidate = raw.Type == ObjectType.Scenery && raw.WhosInMe ? raw.WhosInMe : raw;
                    if (candidate.Off || !Matches(predicates, candidate, caster, source, run.ResponsibleActor)) continue;
                    if (Add(candidate) && parameters.Count > 0 && ++added >= parameters.Count) break;
                }
            }
            int remaining = parameters.Count;
            foreach (Vector2Int tile in AreaTiles(parameters, origin, source))
            {
                if (!MatchesTile(parameters, tile, source)) continue;
                AddTile(tile);
                if (remaining > 0 && --remaining == 0) break;
            }
            if ((flags & SpellTargetFlags.List) != 0)
            {
                // target.c:1512. The first list prepends its objects. Ownership and the summon chain are separate.
                if (run.SavedTargets.Count > 0)
                {
                    foreach (WorldObject previous in run.SavedTargets) Add(previous);
                }
                else
                {
                    for (int i = result.Count - 1; i >= 0; i--)
                        if (result[i].Object) run.SavedTargets.Add(result[i].Object);
                }
            }
            if ((flags & SpellTargetFlags.AllPartyCritters) != 0 && source)
            {
                Add(source);
                if (source.Type == ObjectType.Pc)
                    foreach (WorldObject member in All(caster))
                        if (PcLeaderOf(member) == source) Add(member);
            }
            return result;
        }

        private IEnumerable<Vector2Int> AreaTiles(SpellTargetParameters parameters, Vector2Int center, WorldObject source)
        {
            int radius = parameters.Radius;
            if ((parameters.Flags & SpellTargetFlags.TileRadius) != 0)
                for (int y = -radius; y <= radius; y++)
                    for (int x = -radius; x <= radius; x++) yield return center + new Vector2Int(x, y);
            if ((parameters.Flags & SpellTargetFlags.TileRadiusWall) == 0) yield break;
            Vector2Int delta = source ? center - _world.LiveTileOf(source) : Vector2Int.zero;
            Vector2Int step = IsoProjection.LocationRot(delta.x, delta.y) switch
            {
                1 or 2 => Vector2Int.down,
                3 => Vector2Int.left,
                4 => new Vector2Int(-1, 1),
                5 => Vector2Int.up,
                6 => Vector2Int.one,
                7 => Vector2Int.right,
                _ => new Vector2Int(1, -1),
            };
            for (int i = 0; i < radius; i++)
            {
                yield return center + step * i;
                yield return center - step * i;
            }
        }

        internal bool Matches(SpellTargetParameters parameters, WorldObject target, WorldObject caster,
            WorldObject source, WorldObject attacker = null)
        {
            if (parameters == null) return true;
            bool party = (parameters.Flags & (SpellTargetFlags.AllPartyCritters | SpellTargetFlags.PartyCritter |
                SpellTargetFlags.NonPartyCritters)) != 0;
            WorldObject targetLeader = party ? PcLeaderOf(target) : null;
            bool targetParty = target && (target.Type == ObjectType.Pc || targetLeader);
            bool Related(WorldObject actor)
            {
                WorldObject leader = PcLeaderOf(actor);
                return (targetLeader && (targetLeader == actor || targetLeader == leader)) || (leader && leader == target);
            }
            bool sameParty = party && (Related(caster) || (attacker && (attacker == target || Related(attacker))));
            return SpellTargetMatcher.Matches(parameters, target, caster, source, sameParty, targetParty);
        }

        // 0x456A90: at the end of its way a missile asks for the flags of the target once more. They may have changed by
        // then: the target has been switched off, or healed. The spell flags on it are not asked for again.
        internal bool StillFits(MaintainedSpell run)
        {
            ulong flags = run.Spell.StageTargets[(int)SpellStage.Begin]?.Flags ?? SpellTargetFlags.None;
            if (!run.TargetObject || flags == SpellTargetFlags.None || flags == SpellTargetFlags.ObjRadius
                || ((flags & SpellTargetFlags.Self) != 0 && (flags & SpellTargetFlags.Tile) == 0)) return true;
            return (run.TargetObject.ObjectFlags & 0x800) == 0 // OF_CLICK_THROUGH
                && Matches(new SpellTargetParameters { Flags = flags }, run.TargetObject, run.Parent, run.SourceObject);
        }

        /// <summary>The player's character at the end of the chain of leaders (<c>critter_pc_leader_get</c>).</summary>
        internal WorldObject PcLeaderOf(WorldObject target)
        {
            if (!target || target.Type != ObjectType.Npc) return null;
            for (int depth = 0; target && depth < 32; depth++)
            {
                WorldObject leader = _world.Find(target.LeaderOid);
                if (!leader && _controllers.FollowerOf(target)) leader = _controllers.FollowerOf(target).Leader;
                if (!leader && target.IsFollower) leader = _world.Player;
                if (!leader || leader == target) return null;
                if (leader.Type == ObjectType.Pc) return leader;
                target = leader;
            }
            return null;
        }

        /// <summary>Everything on the map, the player's character and the party, each once.</summary>
        internal IEnumerable<WorldObject> All(WorldObject caster = null)
        {
            var seen = new HashSet<WorldObject>();
            if (State != null)
                foreach (WorldObject obj in State.Objects)
                    if (obj && seen.Add(obj)) yield return obj;
            if (_world.Player && seen.Add(_world.Player)) yield return _world.Player;
            if (caster && seen.Add(caster)) yield return caster;
            if (_world.Party != null)
                foreach (Critter member in _world.Party.Members)
                    if (member.Body && seen.Add(member.Body)) yield return member.Body;
        }

        // The thing is in the way of a spell that wants an empty tile.
        internal static bool Fills(ulong flags, WorldObject obj)
        {
            if ((flags & (SpellTargetFlags.TileEmpty | SpellTargetFlags.TileEmptyImmobiles)) == 0) return false;
            if (!obj || obj.Off || (obj.ObjectFlags & WorldObject.NoBlock) != 0 || obj.Type == ObjectType.Projectile) return false;
            if (obj.Type >= ObjectType.Weapon && obj.Type <= ObjectType.Generic) return false;
            return (flags & SpellTargetFlags.TileEmptyImmobiles) == 0 || obj.Type == ObjectType.Trap
                || obj.Type == ObjectType.Scenery || obj.Type == ObjectType.Portal || obj.Type == ObjectType.Wall;
        }

        internal bool MatchesTile(SpellTargetParameters parameters, Vector2Int tile, WorldObject source)
        {
            if (parameters == null || State == null) return true;
            ulong flags = parameters.Flags;
            if ((flags & SpellTargetFlags.TileSelf) != 0 && source && tile != _world.LiveTileOf(source)) return false;
            if ((flags & SpellTargetFlags.TileIndoorOrOutdoorMatch) != 0 && source &&
                TileTypeOf(tile) != TileTypeOf(_world.LiveTileOf(source))) return false;
            if ((flags & (SpellTargetFlags.TileEmpty | SpellTargetFlags.TileEmptyImmobiles)) != 0)
            {
                if (!State.IsSectorLoaded(WorldState.SectorOf(tile.x, tile.y)) || State.IsTerrainBlocked(tile)) return false;
                foreach (WorldObject obj in ObjectsAt(tile))
                {
                    if (Fills(flags, obj)) return false;
                }
            }
            if ((flags & SpellTargetFlags.TilePathableTo) != 0 && source)
            {
                Vector2Int from = _world.LiveTileOf(source);
                if (from != tile && Pathfinding.FindPath(from, tile, _world.MovementFor(source, ignoreCritters: true), 8000).Count == 0) return false;
            }
            return true;
        }

        private IReadOnlyList<WorldObject> ObjectsAt(Vector2Int tile)
        {
            var result = new List<WorldObject>();
            foreach (WorldObject obj in All())
                if (obj && _world.LiveTileOf(obj) == tile) result.Add(obj);
            return result;
        }

        private int? TileTypeOf(Vector2Int tile)
        {
            if (!_world.Map.Ground.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out uint[] tiles)) return null;
            Vector2Int local = WorldState.OffsetInSector(tile.x, tile.y);
            return TileArtId.TileType(tiles[local.y * WorldState.SectorSize + local.x]);
        }
    }
}
