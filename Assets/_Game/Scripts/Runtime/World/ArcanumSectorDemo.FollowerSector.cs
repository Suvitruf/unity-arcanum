using System.Collections.Generic;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        // The spatial index follows movement immediately. The hierarchy and sector object list
        // normally stay with the original placement until that sector is about to leave.
        private void TransferDepartedNpcs(SectorHandle source)
        {
            List<WorldObject> departed = null;
            foreach (WorldObject body in source.Objects)
            {
                if (!body || body.Type != ObjectType.Npc || body.IsFollower || body.IsSummoned) continue;
                Vector2Int tile = LiveTileOf(body);
                if (WorldState.SectorOf(tile.x, tile.y) != source.Sector)
                    (departed ??= new List<WorldObject>()).Add(body);
            }
            if (departed != null)
                foreach (WorldObject body in departed) ReturnNpcToSector(body);
        }

        // A mobile record can load without opening the actor's original sector.
        private bool NeedsActorRecord(WorldObject body)
        {
            if (_worldActors.TryGetValue(body.Oid, out var saved)) return !saved.Removed;
            if (body.IsSummoned || _worldDeltas.AuthoredTile(body) is not Vector2Int home) return false;
            Vector2Int tile = LiveTileOf(body);
            return WorldState.SectorOf(home.x, home.y) != WorldState.SectorOf(tile.x, tile.y);
        }

        /// <summary>Returns a departing party member or moving NPC to streamed-world ownership. Missing
        /// sectors use the existing pinned-object cleanup, including its map-transition flush.</summary>
        private void ReturnNpcToSector(WorldObject body)
        {
            if (!body || body.IsFollower || TravelsWithParty(body) || body.IsSummoned
                || _permanentSpellObjects.Contains(body)) return;

            // Keep nested equipment with the holder even if the destination is missing.
            TrackWorldActor(body);
            var visited = new HashSet<WorldObject>();
            RetainInventory(body);
            body.transform.SetParent(transform, true);
            AttachWorldObject(body, LiveTileOf(body));
            if (!body.IsDead) _sim?.Register(body.Critter);

            void RetainInventory(WorldObject holder)
            {
                if (!holder || !visited.Add(holder)) return;
                foreach (SectorHandle previous in _map.Sectors.Values) previous.Objects.Remove(holder);
                _map.Arriving?.Objects.Remove(holder);
                if (holder.Inventory == null) return;
                foreach (WorldObject item in holder.Inventory)
                {
                    if (!item || visited.Contains(item)) continue;
                    item.transform.SetParent(holder.transform, false);
                    RetainInventory(item);
                }
            }
        }
    }
}
