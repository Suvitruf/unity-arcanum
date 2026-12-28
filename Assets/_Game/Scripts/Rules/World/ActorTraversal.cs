using System.Collections.Generic;
using Arcanum.Formats.Art;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public enum MovementStep { Ready, Waiting, Blocked, Interrupted }

    internal interface IMovementGoal
    {
        void InterruptMovement();
    }

    /// <summary>Movement geometry for one walker. A wall or portal occupies its oriented edge.</summary>
    public sealed class ActorTraversal
    {
        private const uint NoBlock = 0x400, Passwalled = 0x100000, Polymorphed = 0x20000, Entangled = 0x1000000;
        private readonly ITraversalWorld _world;
        private readonly WorldObject _actor;
        private readonly bool _ignoreCritters;
        private readonly bool _preview;
        private SpriteFrameAnimator _animator;
        private Vector2Int? _vaultFrom;
        private Vector2Int _vaultTo;
        private WorldObject _disregarded;
        private bool _stoppedByWall;
        internal WorldObject Actor => _actor;

        // Wall p_piece values that are a passable OPENING centre — i.e. a DOORWAY gap (build_wall_file_name
        // piece table): door centres d3a/d4a/d4b/d6a–d6d. These are the only pieces the engine's traversal
        // check (object.c) treats as passable for walking; a closed door re-blocks its own opening, a doorless
        // wide doorway (d6) stays open. Everything else blocks — jambs, corners, solid wall, window panes, AND
        // the p* "portal arch" pieces, which are decorative SOLID structures (e.g. the bates bookshelves built
        // from p4 pieces), not walk-through arches.
        internal static bool IsPortalOpeningPiece(int pPiece)
        {
            switch (pPiece)
            {
                case 22:
                case 25:
                case 26:
                case 29:
                case 30:
                case 31:
                case 32: // d3a, d4a/b, d6a–d6d
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>What a route of this actor costs beside its steps: traps, fire, the light for one who prowls.</summary>
        internal RouteCosts CaptureCosts(bool useMovementFlags = true) => _world.RouteCostsFor(_actor, useMovementFlags);

        internal ActorTraversal(ITraversalWorld world, WorldObject actor, bool ignoreCritters, bool preview = false)
        {
            _world = world;
            _actor = actor;
            _ignoreCritters = ignoreCritters;
            _preview = preview;
        }

        internal bool TerrainAllows(Vector2Int tile)
            => _world.World != null && _world.World.IsSectorLoaded(WorldState.SectorOf(tile.x, tile.y))
                && !_world.World.IsTerrainBlocked(tile);

        // path_make checks the exact endpoint for living critters, scenery and containers with OF_NO_BLOCK clear.
        public bool CanStand(int x, int y)
        {
            var tile = new Vector2Int(x, y);
            if (!_actor || (_actor.SpellFlags & Entangled) != 0 || !TerrainAllows(tile)) return false;
            if (PlayerOccupies(tile) && (_world.Player.ObjectFlags & NoBlock) == 0) return false;
            List<WorldObject> objects = _world.World.ObjectsAt(tile);
            if (objects == null) return true;
            foreach (WorldObject obj in objects)
            {
                if (!Present(obj) || (obj.ObjectFlags & NoBlock) != 0) continue;
                if (obj.Type == ObjectType.Container || obj.Type == ObjectType.Scenery) return false;
                if ((obj.Type == ObjectType.Pc || obj.Type == ObjectType.Npc) && !obj.IsDead) return false;
            }
            return true;
        }

        public bool TryStep(Vector2Int from, Vector2Int to, out bool window)
            => InspectStep(from, to, out window, out _, probe: _preview);

        // A reachability proof must never run SAP_UNLOCK. Allowing every door this actor can operate gives a superset
        // of real steps, so failure still proves that no route can enter the region.
        internal bool MayApproach(Vector2Int from, Vector2Int to)
            => InspectStep(from, to, out _, out _, probe: true);

        /// <summary><c>sub_425840</c> (anim.c:4767, retail 0x425840): a wall cuts the first step from the tile towards the
        /// object, or the object is on a tile nobody can enter. Doors and bodies in the way do not count.</summary>
        internal bool WallCutsOff(Vector2Int from, WorldObject target)
        {
            if (!TerrainAllows(target.Tile)) return true;
            if (from == target.Tile) return false;
            int rotation = IsoProjection.LocationRot(target.Tile.x - from.x, target.Tile.y - from.y);
            Disregard(target.Type == ObjectType.Portal ? null : target);
            try { return !InspectStep(from, from + IsoProjection.DirDelta[rotation], out _, out _, _preview) && _stoppedByWall; }
            finally { Disregard(null); }
        }

        /// <summary>The object that is walked up to does not stand in its own way. Null ends it.</summary>
        internal void Disregard(WorldObject target) => _disregarded = target;

        private bool InspectStep(Vector2Int from, Vector2Int to, out bool window, out WorldObject door, bool probe = false)
        {
            _stoppedByWall = false;
            window = false;
            door = null;
            if (!_actor || (_actor.SpellFlags & Entangled) != 0 || !TerrainAllows(to)) return false;
            Vector2Int delta = to - from;
            if (Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y)) != 1) return false;
            int direction = IsoProjection.DirFromDelta(delta.x, delta.y);
            if ((direction & 1) != 0) return Edge(from, direction, false, ref window, ref door, probe);
            // object_calc_traversal_cost_func checks both cardinal decompositions. Only the actual landing
            // tile gets tile_is_blocking; the intermediate tiles supply wall edges and object occupancy.
            int ccw = (direction + 7) % 8, cw = direction + 1;
            return Edge(from, ccw, true, ref window, ref door, probe)
                && Edge(from + IsoProjection.DirDelta[ccw], cw, true, ref window, ref door, probe)
                && Edge(from, cw, true, ref window, ref door, probe)
                && Edge(from + IsoProjection.DirDelta[cw], ccw, true, ref window, ref door, probe);
        }

        private bool Edge(Vector2Int from, int direction, bool diagonal, ref bool window, ref WorldObject door, bool probe)
        {
            Vector2Int to = from + IsoProjection.DirDelta[direction];
            if (!_ignoreCritters && PlayerOccupies(to)) return false;
            return InspectTile(from, direction, direction, true, diagonal, ref window, ref door, probe)
                && InspectTile(to, (direction + 4) % 8, direction, false, diagonal, ref window, ref door, probe);
        }

        private bool PlayerOccupies(Vector2Int tile)
        {
            WorldObject player = _world.Player;
            return player && player != _actor && _world.PlayerTile == tile && !player.IsDead && !player.Off;
        }

        private bool Present(WorldObject obj) => obj && obj != _actor && obj != _disregarded && !obj.Off && (obj.ObjectFlags & 3) == 0;

        private bool InspectTile(Vector2Int tile, int edge, int direction, bool source, bool diagonal,
            ref bool window, ref WorldObject door, bool probe)
        {
            List<WorldObject> objects = _world.World.ObjectsAt(tile);
            if (objects == null) return true;
            // SAP_UNLOCK can run an object script while inspecting a portal, so never hold a list enumerator.
            for (int i = 0; i < objects.Count; i++)
            {
                WorldObject obj = objects[i];
                if (!Present(obj)) continue;
                if (obj.Type == ObjectType.Wall || obj.Type == ObjectType.Portal)
                {
                    int rotation = (int)((obj.ArtId >> 11) & 7) | 1;
                    if (rotation != edge) continue;
                    if (obj.Type == ObjectType.Wall)
                    {
                        int piece = (int)((obj.ArtId >> 14) & 63);
                        if (piece == 10 || piece == 13 || piece == 14 || piece == 17 || piece == 18 || piece == 19)
                        {
                            if (diagonal || !CanVault())
                            {
                                _stoppedByWall = true;
                                return false;
                            }
                            window = true;
                        }
                        else if (!IsPortalOpeningPiece(piece) && (obj.SpellFlags & Passwalled) == 0)
                        {
                            _stoppedByWall = true;
                            return false;
                        }
                    }
                    else if ((obj.ArtId & 0x200) == 0 && !obj.IsOpen && !ObjectBreakage.IsBusted(obj))
                    {
                        if (!obj.PortalOpenable || (_actor.SpellFlags & Polymorphed) != 0
                            || (_actor.Type != ObjectType.Pc && !_world.AiParamsFor(_actor).CanOpenPortals)
                            || (!probe && !_world.MayUnlockPortal(_actor, obj, direction))) return false;
                        if (!door) door = obj;
                    }
                    continue;
                }
                if (source) continue;
                switch (obj.Type)
                {
                    case ObjectType.Pc:
                    case ObjectType.Npc:
                        if (!_ignoreCritters && !obj.IsDead) return false;
                        break;
                    case ObjectType.Container:
                    case ObjectType.Scenery:
                    case ObjectType.Projectile:
                    case ObjectType.Trap:
                        if ((obj.ObjectFlags & NoBlock) == 0) return false;
                        break;
                }
            }
            return true;
        }

        private bool CanVault() => (_actor.SpellFlags & Polymorphed) == 0 &&
            (ArtId.Type(_actor.ArtId) == ArtId.TypeCritter || ArtId.MonsterSpecie(_actor.ArtId) == 2);

        /// <summary>Before entering a tile, open the obstructing leaf and vault a window.</summary>
        public MovementStep PrepareStep(Vector2Int from, Vector2Int to) => PrepareStep(from, to, null);

        internal MovementStep PrepareStep(Vector2Int from, Vector2Int to, IMovementGoal goal)
        {
            if (!InspectStep(from, to, out bool window, out WorldObject door)) return MovementStep.Blocked;
            if (door)
            {
                // A door that stays shut ends the walk (0x90000000 in both goals): for want of points, or by its script.
                // One that begins to swing is out of the way at the next look.
                return door.View && DoorGoal.Open(_world, _actor, from, door) ? MovementStep.Waiting : MovementStep.Blocked;
            }
            if (window)
            {
                if (_vaultFrom != from || _vaultTo != to)
                {
                    _vaultFrom = from;
                    _vaultTo = to;
                    int rotation = IsoProjection.DirFromDelta(to.x - from.x, to.y - from.y);
                    uint art = CritterArtResolver.WithAnimRotation(_actor.ArtId, 13, rotation); // TIG_ART_ANIM_VAULT
                    if (_world.TryLoadCombatAnim(art, out Sprite[] frames, out float fps))
                    {
                        if (SeekAnimator()) _animator.PlayOnce(frames, fps, null, artId: art);
                    }
                }
                if (_animator && _animator.IsPlayingOnce) return MovementStep.Waiting;
            }
            else _vaultFrom = null;
            if (!_world.SpotFloorTrap(_actor, to))
            {
                if (SeekAnimator()) _animator.FootDown = _world.FootDown; // everybody who walks comes by here
                return MovementStep.Ready;
            }
            goal?.InterruptMovement();
            // The interruption node charges two AP to a non-local walker (anim.c:13175).
            if (_world.Combat.TurnBasedActive && _actor != _world.Player) _world.Combat.TrySpend(_actor.Critter, 2);
            return MovementStep.Interrupted;
        }

        private bool SeekAnimator() => _animator || (_actor && _actor.TryGetComponent(out _animator));

        // anim.c:11511: contact ends the movement even if the trap's USE vetoes its default.
        internal bool FinishStep(Vector2Int tile, IMovementGoal goal)
        {
            _world.RecordCombatAction(_actor, "step", null, tile);
            if (!_actor || _actor.IsDead || _actor.Off) return false;
            if (_world.World == null || !_world.World.IsSectorLoaded(WorldState.SectorOf(tile.x, tile.y))) return false;
            // object.c:5250 runs tile scripts for every critter, independent of floor trap contact.
            if (_world.RunNpcStepScript(_actor, tile))
            {
                goal?.InterruptMovement();
                return true;
            }
            if (!_actor || _actor.IsDead || _actor.Off || (_actor.SpellFlags & 6u) != 0) return false; // OSF_FLOATING | OSF_BODY_OF_AIR
            bool isTrapped = SpringTrap(tile, goal);
            if (!_actor || _actor.IsDead || _actor.Off || !_world.Slips(_actor, tile)) return isTrapped;
            goal.InterruptMovement();
            _world.KnockDown(_actor);
            return true;
        }

        /// <summary>anim.c:11528, retail 0x430D4D: who has a Dexterity of 14 or more never slips.</summary>
        /// <param name="roll">1 to 20.</param>
        internal static bool LosesFooting(int dexterity, int roll) => roll > dexterity + 6;

        private bool SpringTrap(Vector2Int tile, IMovementGoal goal)
        {
            List<WorldObject> objects = _world.World.ObjectsAt(tile);
            if (objects == null) return false;
            foreach (WorldObject trap in objects)
            {
                if (!Present(trap) || trap.Type != ObjectType.Trap) continue;
                goal.InterruptMovement();
                _world.RunAttachedScript(_actor, trap, Formats.Script.Sap.Use, trap);
                return true;
            }
            return false;
        }
    }
}
