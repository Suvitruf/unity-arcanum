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
        private readonly ArcanumSectorDemo _world;
        private readonly WorldObject _actor;
        private readonly bool _ignoreCritters;
        private readonly bool _preview;
        private SpriteFrameAnimator _animator;
        private Vector2Int? _vaultFrom;
        private Vector2Int _vaultTo;
        private WorldObject _openingPortal;
        internal ArcanumSectorDemo World => _world;
        internal WorldObject Actor => _actor;

        internal ActorTraversal(ArcanumSectorDemo world, WorldObject actor, bool ignoreCritters, bool preview = false)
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

        private bool InspectStep(Vector2Int from, Vector2Int to, out bool window, out WorldObject door, bool probe = false)
        {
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

        private bool Present(WorldObject obj) => obj && obj != _actor && !obj.Off && (obj.ObjectFlags & 3) == 0;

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
                            if (diagonal || !CanVault()) return false;
                            window = true;
                        }
                        else if (!ArcanumSectorDemo.IsPortalOpeningPiece(piece) && (obj.SpellFlags & Passwalled) == 0) return false;
                    }
                    else if ((obj.ArtId & 0x200) == 0 && (!obj.IsOpen || obj.PortalAnimating) && !ObjectBreakage.IsBusted(obj))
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

        /// <summary>Before entering a tile, open the obstructing leaf, wait for it to clear and vault a window.</summary>
        public MovementStep PrepareStep(Vector2Int from, Vector2Int to) => PrepareStep(from, to, null);

        internal MovementStep PrepareStep(Vector2Int from, Vector2Int to, IMovementGoal goal)
        {
            if (_openingPortal && _openingPortal.PortalAnimating) return MovementStep.Waiting;
            _openingPortal = null;
            if (!InspectStep(from, to, out bool window, out WorldObject door)) return MovementStep.Blocked;
            if (door)
            {
                if (!door.PortalAnimating)
                {
                    if (!door.View) return MovementStep.Blocked;
                    Interaction.ToggleDoor(door, _world.World, _world.RefreshWalkabilityOverlay);
                    _world.NotifyPortalToggled(door, true);
                }
                _openingPortal = door;
                return MovementStep.Waiting;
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
                        if (!_animator) _animator = _actor.GetComponent<SpriteFrameAnimator>();
                        if (_animator) _animator.PlayOnce(frames, fps, null, artId: art);
                    }
                }
                if (_animator && _animator.IsPlayingOnce) return MovementStep.Waiting;
            }
            else _vaultFrom = null;
            if (!_world.SpotFloorTrap(_actor, to)) return MovementStep.Ready;
            goal?.InterruptMovement();
            // The interruption node charges two AP to a non-local walker (anim.c:13175).
            if (_world.Combat.TurnBasedActive && _actor != _world.Player) _world.Combat.TrySpend(_actor.Critter, 2);
            return MovementStep.Interrupted;
        }

        // anim.c:11511: contact ends the movement even if the trap's USE vetoes its default.
        internal bool FinishStep(Vector2Int tile, IMovementGoal goal)
        {
            if (!_actor || _actor.IsDead || _actor.Off) return false;
            if (_world.World == null || !_world.World.IsSectorLoaded(WorldState.SectorOf(tile.x, tile.y))) return false;
            // object.c:5250 runs tile scripts for every critter, independent of floor trap contact.
            if (_world.RunNpcStepScript(_actor, tile))
            {
                goal?.InterruptMovement();
                return true;
            }
            if (!_actor || _actor.IsDead || _actor.Off || (_actor.SpellFlags & 6u) != 0) return false; // OSF_FLOATING | OSF_BODY_OF_AIR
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
