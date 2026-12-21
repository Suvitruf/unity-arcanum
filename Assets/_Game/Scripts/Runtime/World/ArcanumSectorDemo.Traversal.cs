using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using Arcanum.Formats.Tiles;
using Arcanum.Runtime.Character;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        public ActorTraversal MovementFor(WorldObject actor, bool ignoreCritters)
        {
            if (!actor) return new ActorTraversal(this, actor, ignoreCritters);
            ActorTraversal traversal = ignoreCritters ? actor.IgnoringTraversal : actor.BlockingTraversal;
            if (traversal != null && traversal.World == this) return traversal;
            traversal = new ActorTraversal(this, actor, ignoreCritters);
            if (ignoreCritters) actor.IgnoringTraversal = traversal;
            else actor.BlockingTraversal = traversal;
            return traversal;
        }

        // ai_attempt_open_portal, including SAP_UNLOCK before ordinary lock and key checks.
        internal bool MayUnlockPortal(WorldObject actor, WorldObject door, int direction)
        {
            if (!door || door.Type != ObjectType.Portal) return false;
            if (ObjectBreakage.IsBusted(door)) return true;
            if (!actor || (actor.Type != ObjectType.Pc && actor.Type != ObjectType.Npc)) return false;
            if (!RunAttachedScript(actor, door, Sap.Unlock) || !door || !actor) return false;
            uint flags = door.PortalFlags;
            if ((flags & 6) != 0) return false; // OPF_JAMMED or OPF_MAGICALLY_HELD
            if (!IsLocked(door)) return true; // object_locked_get: never locked, or not at this hour
            WorldObject pcLeader = actor.Type == ObjectType.Npc ? FollowerRules.PcLeader(actor, TraversalLeader) : null;
            if ((flags & 0x10) == 0 && ((actor.Type == ObjectType.Npc && !pcLeader) || LeavesBuilding(door, direction))) return true;
            return PartyHoldsKey(actor, door.KeyId);
        }

        // sub_463370 (item.c:1677): the key may be with the actor's leader — its PC leader first — or with
        // any follower of that leader; a key ring counts for every key on it.
        private bool PartyHoldsKey(WorldObject actor, int lockId)
        {
            if (lockId == 0 || !actor) return false;
            WorldObject pcLeader = actor.Type == ObjectType.Npc ? FollowerRules.PcLeader(actor, TraversalLeader) : null;
            WorldObject leader = pcLeader ? pcLeader : TraversalLeader(actor);
            if (!leader) leader = actor;
            if (CarriesPortalKey(leader, lockId)) return true;
            if (leader == _playerObject && _party != null)
            {
                foreach (Critter member in _party.Members)
                    if (member?.Body && CarriesPortalKey(member.Body, lockId)) return true;
            }
            // Non-party follower groups are linked by OID. Searching their carried keys only needs the
            // owner's group, even on a large map with many unrelated NPCs.
            if (leader.FollowerOids == null || leader.FollowerOids.Count == 0) return false;
            return FollowersCarryKey(leader, lockId, new HashSet<WorldObject>());
        }

        private WorldObject TraversalLeader(WorldObject obj)
        {
            if (obj.Type != ObjectType.Npc) return null;
            if (!string.IsNullOrEmpty(obj.LeaderOid)) return FindSpellObject(obj.LeaderOid);
            return obj.IsFollower ? _playerObject : null;
        }

        private bool FollowersCarryKey(WorldObject leader, int lockId, HashSet<WorldObject> visited)
        {
            if (!visited.Add(leader) || leader.FollowerOids == null) return false;
            foreach (string oid in leader.FollowerOids)
            {
                WorldObject member = FindSpellObject(oid);
                if (member && (CarriesPortalKey(member, lockId) || FollowersCarryKey(member, lockId, visited))) return true;
            }
            return false;
        }

        private static bool CarriesPortalKey(WorldObject owner, int lockId)
        {
            if (owner.Inventory == null) return false;
            foreach (WorldObject item in owner.Inventory)
            {
                if (!item) continue;
                if (item.Type == ObjectType.Key && KeyMatches(item.KeyId, lockId)) return true;
                if (item.Type != ObjectType.KeyRing || item.KeyRingIds == null) continue;
                foreach (int id in item.KeyRingIds) if (KeyMatches(id, lockId)) return true;
            }
            return false;
        }

        // Both a master key (ID 1) and a lock accepting every nonzero key (ID 1) exist in item.c.
        private static bool KeyMatches(int keyId, int lockId) => keyId != 0 && (keyId == lockId || keyId == 1 || lockId == 1);

        private bool LeavesBuilding(WorldObject door, int direction)
        {
            int rotation = (int)((door.ArtId >> 11) & 7);
            Vector2Int from = door.Tile, to = from + IsoProjection.DirDelta[rotation];
            // Retail 0x4AED21 swaps the two cells when approaching the door from the other side.
            int relative = (rotation - direction + 8) % 8;
            if (relative >= 3 && relative <= 5) (from, to) = (to, from);
            return TryTerrainType(from, out int source) && source == 0 && TryTerrainType(to, out int destination) && destination != 0;
        }

        private bool TryTerrainType(Vector2Int tile, out int type)
        {
            type = 0;
            if (!_terrainTiles.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out uint[] tiles)) return false;
            Vector2Int offset = WorldState.OffsetInSector(tile.x, tile.y);
            type = TileArtId.TileType(tiles[offset.y * WorldState.SectorSize + offset.x]);
            return true;
        }
    }
}
