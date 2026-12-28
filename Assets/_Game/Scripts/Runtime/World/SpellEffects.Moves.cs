using System;
using System.Collections;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Magick;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // Whom a spell throws, draws or sends somewhere else.
    public sealed partial class SpellEffects
    {
        private const float PixelsPerUnit = ArcanumSectorDemo.PixelsPerUnit;

        private void Move(MaintainedSpell run, SpellComponent component, WorldObject target)
        {
            if (!target || ResistsInPart(run, target)) return;
            switch (component.Movement)
            {
                case "Target_Tile":
                    if ((run.CurrentTile ?? run.TargetTile) is Vector2Int tile) WalkTo(target, tile);
                    else if (run.TargetObject) WalkTo(target, _world.LiveTileOf(run.TargetObject));
                    break;
                case "Random_Tile_In_Radius_Self":
                    WalkTo(target, _world.FindDisplacementTile(_world.LiveTileOf(run.TargetObject ? run.TargetObject : target), component.TileRadius));
                    break;
                case "Teleport_Tile":
                    if (run.Caster == _world.LocalCritter) _world.PickTeleport(run.Spell, run.SourceObject);
                    break;
                case "Teleport_Area_Portal":
                {
                    // sub_452650 (magictech.c:2702): to the anchor of the area the target is in — on the
                    // START map the one it stands in or beside (safe radius), elsewhere the map's own —
                    // and where there is none, or the place forbids it, the game says so (line 10000).
                    bool moved = false;
                    string folder = Map.Folder.StartsWith("maps/") ? Map.Folder.Substring(5) : Map.Folder;
                    if (_world.CanTeleportFrom(target) && _tables.Maps != null
                        && _tables.Maps.TryGetByName(folder, out MapListEntry map))
                    {
                        int areaId = map.Type == MapType.StartMap
                            ? _areas.NearestInRange(_world.GlobalTileOf(target).x, _world.GlobalTileOf(target).y, safe: true)
                            : map.Area;
                        if (areaId > 0 && _areas.TryGet(areaId, out Area area))
                        {
                            _world.QueueTeleport(target, _world.StartMapId, (int)area.TileX, (int)area.TileY);
                            moved = true;
                        }
                    }
                    if (!moved && target == _world.Player)
                        _messages.Warn(_texts.Spell(LineTeleportBlocked));
                    break;
                }
            }
        }

        // sub_455350 processes all crossed tile scripts before moving the object.
        private void WalkTo(WorldObject target, Vector2Int tile)
        {
            List<Vector2Int> path = Pathfinding.FindPath(_world.LiveTileOf(target), tile, _world.MovementFor(target, ignoreCritters: true), 8000);
            if (path.Count == 0) return;
            foreach (Vector2Int step in path)
            {
                _world.RunTileScript(step, target);
                if (!target || target.IsDead || _world.IsLeaving) return;
            }
            _world.Warp(target, path[path.Count - 1]);
        }

        private void KnockBack(MaintainedSpell run, WorldObject target)
        {
            if (!run.Caster?.Body) return;
            Vector2Int tile = _world.LiveTileOf(target), source = _world.LiveTileOf(run.Caster.Body);
            int direction = source == tile ? (_world.FacingOf(target) + 4) % 8 :
                IsoProjection.DirFromDelta(tile.x - source.x, tile.y - source.y);
            _world.Run(FlyBack(run, target, tile, direction));
        }

        private IEnumerator FlyBack(MaintainedSpell run, WorldObject target,
            Vector2Int start, int direction)
        {
            Vector2Int end = start + IsoProjection.DirDelta[direction] * 4;
            Vector3 from = IsoProjection.TileToWorld(start.x, start.y, PixelsPerUnit);
            Vector3 to = IsoProjection.TileToWorld(end.x, end.y, PixelsPerUnit);
            // AGupdateAnimMoveStraightKnockback advances four raster path points each35ms.
            float pixels = Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.y - from.y)) * PixelsPerUnit;
            float progress = 0f;
            FollowerController follower = target.GetComponent<FollowerController>();
            NpcCombatant.TryGet(target, out NpcCombatant brain);
            ScriptedMoveController scripted = target.GetComponent<ScriptedMoveController>();
            PlayerController player = target == _world.Player ? _world.Walker : null;
            bool followerEnabled = follower && follower.enabled, brainEnabled = brain && brain.enabled;
            bool playerEnabled = player && player.enabled;
            if (follower) follower.enabled = false;
            if (brain) brain.enabled = false;
            if (scripted) scripted.WarpTo(start);
            if (player) player.enabled = false;
            Vector2Int tile = start;
            try
            {
                while (target && !target.IsDead && progress < pixels)
                {
                    if (_world.IsUiOpen) { yield return null; continue; }
                    progress = Mathf.Min(pixels, progress + Time.deltaTime * (4f / 0.035f));
                    Vector2 position = Vector2.Lerp(start, end, pixels > 0 ? progress / pixels : 1f);
                    Vector2Int candidate = Vector2Int.RoundToInt(position);
                    WorldObject collision = null;
                    if (candidate != tile && Map.State != null)
                        foreach (WorldObject other in Map.State.Objects)
                            if (other && other != target && !other.IsDead &&
                                (other.Type == ObjectType.Pc || other.Type == ObjectType.Npc) && _world.LiveTileOf(other) == candidate)
                            { collision = other; break; }
                    if (candidate != tile && (!_world.IsWalkable(candidate.x, candidate.y) || (collision && collision != target)))
                    {
                        int remaining = Math.Max(1, Mathf.CeilToInt(pixels - progress));
                        var damage = new int[Weapon.DamageTypeCount];
                        damage[(int)DamageType.Normal] = Casting.Rng.Next(1, remaining + 1);
                        damage[(int)DamageType.Fatigue] = Casting.Rng.Next(1, remaining + 1);
                        Critter critter = target.EnsureCritter();
                        CombatStats.ApplyDamage(critter, damage, collision ? collision.EnsureCritter() : run.Caster);
                        if (CombatStats.IsDead(critter)) _world.Kill(critter, collision ? collision : run.Caster?.Body);
                        break;
                    }
                    if (candidate != tile)
                    {
                        Map.State?.Deregister(target);
                        target.Tile = candidate;
                        Map.State?.Register(target);
                        Map.State?.RegisterByOid(target);
                        tile = candidate;
                    }
                    DrawOrder.Put(target, position, PixelsPerUnit, Map.State);
                    yield return null;
                }
            }
            finally
            {
                if (target)
                {
                    _world.Warp(target, tile);
                    if (follower) follower.enabled = followerEnabled;
                    if (brain) brain.enabled = brainEnabled && !target.IsDead;
                    if (player) player.enabled = playerEnabled && !target.IsDead;
                }
            }
        }
    }
}
