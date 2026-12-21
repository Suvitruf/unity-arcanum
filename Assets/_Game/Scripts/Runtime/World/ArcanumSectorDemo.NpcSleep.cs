using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// NPCs that sleep (documentation_unity/rest.md, "Sleeping NPCs"): an NPC that reaches a standpoint with a
    /// bed on its very tile gets into it; it wakes when its standpoint moves away, when its patrol begins,
    /// when it is attacked, or when a fight breaks out within earshot. And the patrol itself
    /// (<c>ai_waypoints_process</c>), which comes before the standpoints and so decides who is in bed.
    /// </summary>
    public sealed partial class ArcanumSectorDemo
    {
        private const int WaypointReach = 3; // ai.c:2648 — a waypoint counts as reached from three tiles

        internal static bool IsAsleep(WorldObject critter) => critter && (critter.CritterFlags & OcfSleeping) != 0;

        /// <summary><c>ai_waypoints_process</c> (ai.c:2600): an NPC with a patrol route walks it in the
        /// part of the day its flags name — and is woken for it. Returns true when the patrol takes this
        /// tick, so that the standpoint (and its bed) is not looked at.</summary>
        internal bool ProcessWaypoints(WorldObject npc, bool forced, bool day)
        {
            bool asleep = IsAsleep(npc);
            if (!asleep && (npc.Off || (npc.ObjectFlags & OfDontDraw) != 0)) return false;
            if (npc.Waypoints == null || npc.Waypoints.Length == 0) return false;
            bool elsewhere = npc.TeleportMap != 0 && npc.TeleportMap != CurrentMapId;
            if (elsewhere && !forced) return false;
            if ((npc.NpcFlags & (day ? WorldObject.OnfWaypointsDay : WorldObject.OnfWaypointsNight)) == 0) return false;
            if (asleep)
            {
                WakeUp(npc);
                return true;
            }

            Vector2Int here = GlobalTileOf(npc);
            int index = Mathf.Clamp(npc.WaypointCurrent, 0, npc.Waypoints.Length - 1);
            Vector2Int next = UnpackTile(npc.Waypoints[index]);
            if (CombatGeometry.TileDistance(here, next) <= WaypointReach)
            {
                index = index + 1 == npc.Waypoints.Length ? 0 : index + 1;
                npc.WaypointCurrent = index;
                next = UnpackTile(npc.Waypoints[index]);
            }

            if (!forced) ActionMoveTo(npc, next.x, next.y, run: false);
            else if (elsewhere) MoveScheduledActor(npc, next);
            else PlaceOnGlobalTile(npc, next);
            return true;
        }

        private static Vector2Int UnpackTile(long location) => new Vector2Int((int)(location & 0xFFFFFFFFL), (int)(location >> 32));

        private Vector2Int LocalTileOf(Vector2Int global) => new Vector2Int(global.x - _centerCx * SectorTiles, global.y - _centerCy * SectorTiles);

        private void PlaceOnGlobalTile(WorldObject npc, Vector2Int global)
        {
            Vector2Int local = LocalTileOf(global);
            Vector2Int previous = WorldState.SectorOf(npc.Tile.x, npc.Tile.y);
            if (npc.ScriptedMovement) npc.ScriptedMovement.WarpTo(local);
            npc.transform.position = IsoProjection.TileToWorld(local.x, local.y, PixelsPerUnit);
            npc.Tile = local;
            if (previous != WorldState.SectorOf(local.x, local.y)) ReturnNpcToSector(npc);
        }

        /// <summary><c>ai_find_nearest_bed</c> (ai.c:2824, retail 0x4AD140): the first bed standing on that
        /// very tile — no radius, whatever the name says.</summary>
        private WorldObject BedOn(Vector2Int global)
        {
            List<WorldObject> objects = _worldState?.ObjectsAt(LocalTileOf(global));
            if (objects == null) return null;
            for (int i = 0; i < objects.Count; i++)
                if (objects[i] && !objects[i].Off && Interaction.IsBed(objects[i])) return objects[i];
            return null;
        }

        /// <summary>The NPC stands at its standpoint (ai.c:2731): the first time, it looks for a bed on the
        /// standpoint's tile and gets in. The flag is set bed or no bed — a "tried once" latch that only
        /// leaving the standpoint, or the bed, clears; so an NPC whose bed is taken stands by it.</summary>
        internal void ArrivedAtStandpoint(WorldObject npc, Vector2Int standpoint)
        {
            // A new standpoint can be inside the old bed's wander radius. Check
            // occupancy before the one-shot search latch or the sleeper never wakes.
            if (IsAsleep(npc))
            {
                WorldObject activeBed = BedOn(standpoint);
                if (!activeBed || activeBed.WhosInMe != npc) WakeUp(npc);
                return;
            }
            if ((npc.NpcFlags & WorldObject.OnfWaypointsBed) != 0) return;
            npc.NpcFlags |= WorldObject.OnfWaypointsBed;
            WorldObject bed = BedOn(standpoint);
            if (bed) EnterBed(npc, bed);
        }

        /// <summary><c>ai_wake_up</c> (ai.c:2803, retail 0x4AD0B0): the NPC leaves the bed on its night
        /// standpoint, else the one on its day standpoint — if it is the one lying there. It is not moved:
        /// it reappears on the tile it got in from.</summary>
        internal void WakeUp(WorldObject npc)
        {
            if (!npc || npc.Type != ObjectType.Npc) return;
            if (TryLeaveBedAt(npc, npc.StandpointNight)) return;
            TryLeaveBedAt(npc, npc.StandpointDay);
        }

        private bool TryLeaveBedAt(WorldObject npc, long standpoint)
        {
            if (standpoint == 0) return false;
            WorldObject bed = BedOn(UnpackTile(standpoint));
            if (!bed || bed.WhosInMe != npc) return false;
            LeaveBed(npc, bed);
            return true;
        }

        /// <summary>A pick in the world that lands on an occupied bed is a pick of the sleeper
        /// (target.c:398) — for the pointer's hover and for a click alike.</summary>
        public WorldObject SleeperFor(WorldObject picked)
            => picked && picked.WhosInMe && picked.WhosInMe != _playerObject && Interaction.IsBed(picked) ? picked.WhosInMe : picked;

        // Sleepers that came out of a save before the bed they lie in (it is in another sector).
        private readonly List<WorldObject> _bedlessSleepers = new List<WorldObject>();

        /// <summary>A bed and its sleeper are tied to each other again once both are in the world. The
        /// bed's saved occupant decides; a bed that saved nothing (most beds carry no object id, so no
        /// save record) is claimed by the sleeper whose standpoint it stands on — the two tiles
        /// <c>ai_wake_up</c> itself looks at.</summary>
        internal void RelinkBedOccupant(WorldObject obj)
        {
            if (!obj) return;
            if (Interaction.IsBed(obj))
            {
                if (obj.WhosInMe) return;
                if (!string.IsNullOrEmpty(obj.WhosInMeOid))
                {
                    WorldObject sleeper = FindSpellObject(obj.WhosInMeOid);
                    if (sleeper) obj.WhosInMe = sleeper;
                    return;
                }

                for (int i = _bedlessSleepers.Count - 1; i >= 0; i--)
                {
                    WorldObject sleeper = _bedlessSleepers[i];
                    if (sleeper && IsAsleep(sleeper) && !SleepsAt(sleeper, obj.Tile)) continue;
                    _bedlessSleepers.RemoveAt(i);
                    if (!sleeper || !IsAsleep(sleeper) || obj.WhosInMe) continue;
                    Occupy(obj, sleeper);
                }
            }
            else if (obj.Type == ObjectType.Npc && IsAsleep(obj) && _worldState != null)
            {
                WorldObject night = obj.StandpointNight != 0 ? BedOn(UnpackTile(obj.StandpointNight)) : null;
                WorldObject day = obj.StandpointDay != 0 ? BedOn(UnpackTile(obj.StandpointDay)) : null;
                if (night && night.WhosInMeOid == obj.Oid) night.WhosInMe = obj;
                else if (day && day.WhosInMeOid == obj.Oid) day.WhosInMe = obj;
                else
                {
                    WorldObject free = NearerFreeBed(obj, night, day);
                    if (free) Occupy(free, obj);
                    else if (!_bedlessSleepers.Contains(obj)) _bedlessSleepers.Add(obj);
                }
            }
        }

        private bool SleepsAt(WorldObject npc, Vector2Int localTile)
            => (npc.StandpointNight != 0 && LocalTileOf(UnpackTile(npc.StandpointNight)) == localTile)
               || (npc.StandpointDay != 0 && LocalTileOf(UnpackTile(npc.StandpointDay)) == localTile);

        // The sleeper lies beside the standpoint it got in at: of two free beds, the nearer one.
        private static WorldObject NearerFreeBed(WorldObject npc, WorldObject night, WorldObject day)
        {
            if (night && (night.WhosInMe || !string.IsNullOrEmpty(night.WhosInMeOid))) night = null;
            if (day && (day.WhosInMe || !string.IsNullOrEmpty(day.WhosInMeOid))) day = null;
            if (!night || !day) return night ? night : day;
            return TileDistance(npc.Tile, day.Tile) < TileDistance(npc.Tile, night.Tile) ? day : night;
        }

        // What critter_enter_bed leaves on the bed, for a sleeper that is asleep already.
        private void Occupy(WorldObject bed, WorldObject sleeper)
        {
            bed.WhosInMe = sleeper;
            bed.WhosInMeOid = sleeper.Oid;
            StepArtFrame(bed, 1);
        }
    }
}
