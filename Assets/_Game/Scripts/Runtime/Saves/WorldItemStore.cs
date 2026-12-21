using System;
using System.Collections.Generic;
using Arcanum.Runtime.World;
using UnityEngine;

namespace Arcanum.Runtime.Saves
{
    /// <summary>Durable item identities independent of authored map baselines. A recorded item is
    /// reconstructed at its current owner/location, or suppressed forever if consumed.</summary>
    public sealed class WorldItemStore
    {
        private readonly Dictionary<string, WorldItemRecord> _items = new Dictionary<string, WorldItemRecord>();

        // Ground items follow an absolute sector. Held items follow their owner even if the
        // saved tile is stale. Keep insertion rank across moves for deterministic restoration.
        private readonly Dictionary<(string Map, Vector2Int Sector, string Owner, bool Carried), HashSet<string>> _destinations =
            new Dictionary<(string, Vector2Int, string, bool), HashSet<string>>();
        private readonly Dictionary<string, int> _order = new Dictionary<string, int>();

        private static (string, Vector2Int, string, bool) Destination(WorldItemRecord record)
        {
            string owner = string.IsNullOrEmpty(record.ParentOid) ? null : record.ParentOid;
            return (record.Map, owner == null ? WorldState.SectorOf(record.GlobalX, record.GlobalY) : default, owner, record.Carried);
        }

        private void Store(WorldItemRecord record)
        {
            string id = record.Oid;
            var destination = Destination(record);
            if (_items.TryGetValue(id, out WorldItemRecord old))
            {
                var previous = Destination(old);
                if ((previous != destination || record.Removed || record.Item == null) && _destinations.TryGetValue(previous, out var bucket))
                {
                    bucket.Remove(id);
                    if (bucket.Count == 0) _destinations.Remove(previous);
                }
            }
            else _order.Add(id, _order.Count);

            _items[id] = record;
            if (record.Removed || record.Item == null) return;
            if (!_destinations.TryGetValue(destination, out var ids))
                _destinations.Add(destination, ids = new HashSet<string>());
            ids.Add(id);
        }

        public bool Owns(string oid) => !string.IsNullOrEmpty(oid) && _items.ContainsKey(oid);

        public bool IsRemoved(string oid) => Owns(oid) && _items[oid].Removed;

        public bool CanRestoreInventoryItem(string oid, string parentOid)
            => !Owns(oid) || (!_items[oid].Removed && _items[oid].ParentOid == parentOid);

        public ItemRecord ResolveInventoryRecord(ItemRecord saved, string parentOid)
        {
            if (saved == null || !CanRestoreInventoryItem(saved.Oid, parentOid)) return null;
            if (string.IsNullOrEmpty(saved.Oid))
            {
                // Legacy items with the same prototype and slot must not share a starting-gear ID.
                ItemRecord recovered = saved.Clone();
                recovered.Oid = NewIdentity();
                return recovered;
            }
            return Owns(saved.Oid) && _items[saved.Oid].Item != null ? _items[saved.Oid].Item.Clone() : saved;
        }

        public void LoadFrom(WorldSaveData world)
        {
            _items.Clear();
            _destinations.Clear();
            _order.Clear();
            if (world == null) return;
            if (world.WorldItems != null)
            {
                foreach (WorldItemRecord record in world.WorldItems)
                {
                    if (record == null) continue;
                    string oid = string.IsNullOrEmpty(record.Oid) ? record.Item?.Oid : record.Oid;
                    if (string.IsNullOrEmpty(oid)) continue;
                    if (_items.TryGetValue(oid, out WorldItemRecord earlier) && earlier.Removed) continue;
                    WorldItemRecord copy = record.Clone();
                    copy.Oid = oid;
                    // The outer key owns the identity. Applying a conflicting inner OID would
                    // register the same object twice and could overwrite a different live object.
                    if (copy.Item != null) copy.Item.Oid = oid;
                    else if (!copy.Removed) copy.Item = earlier?.Item;
                    Store(copy);
                }
            }
            // Older saves already own these identities even if their authored source map is not loaded.
            SeedCarried(world.PlayerItems, "PLAYER");
            if (world.Followers != null)
                foreach (FollowerRecord follower in world.Followers)
                    if (follower != null) SeedCarried(follower.Items, follower.Oid);
        }

        private void SeedCarried(List<ItemRecord> items, string parentOid)
        {
            if (items == null || string.IsNullOrEmpty(parentOid)) return;
            foreach (ItemRecord item in items)
            {
                if (item == null || string.IsNullOrEmpty(item.Oid)) continue;
                if (!_items.TryGetValue(item.Oid, out WorldItemRecord record))
                {
                    record = new WorldItemRecord
                    {
                        Oid = item.Oid,
                        ParentOid = parentOid,
                        Carried = true,
                    };
                }
                // An interrupted transfer may leave the only payload in the old owner's
                // inventory. Recover the payload without reversing the move or a deletion.
                if (record.Removed || record.Item != null) continue;
                record.Item = item.Clone();
                Store(record);
            }
        }

        public void WriteTo(WorldSaveData world)
        {
            world.WorldItems = new List<WorldItemRecord>(_items.Count);
            foreach (WorldItemRecord item in _items.Values) world.WorldItems.Add(item.Clone());
        }

        public void Capture(WorldObject item, string map, string parentOid, Vector2Int globalTile, bool carried)
        {
            if (!item) return;
            EnsureIdentity(item);
            if (_items.TryGetValue(item.Oid, out WorldItemRecord previous) && previous.Removed) return;
            ItemRecord state = ItemSaveMapper.Capture(item);
            // Flight advances in place. WriteTo and ForMap clone it when a snapshot is requested.
            state.PendingThrow = item.PendingThrow;
            Store(new WorldItemRecord
            {
                Oid = item.Oid,
                Map = carried ? null : map,
                ParentOid = parentOid,
                GlobalX = globalTile.x,
                GlobalY = globalTile.y,
                Carried = carried,
                Item = state,
            });
        }

        public void MarkRemoved(WorldObject item)
        {
            if (!item) return;
            EnsureIdentity(item);
            Store(new WorldItemRecord { Oid = item.Oid, Removed = true });
        }

        /// <summary>Returns snapshots so restoration may safely register or move objects while iterating.
        /// Unavailable holders and sectors never consume records; subsequent saves retain them.</summary>
        public List<WorldItemRecord> ForMap(string map)
        {
            var result = new List<WorldItemRecord>();
            foreach (WorldItemRecord item in _items.Values)
                if (!item.Removed && item.Item != null && (item.Carried || item.Map == map)) result.Add(item.Clone());
            return result;
        }

        /// <summary>Restores only when the destination exists. A later pass can resolve nested holders;
        /// failed factories and unavailable destinations retain their records for the next load/save.</summary>
        public int RestoreAvailable(string map, Vector2Int renderOrigin, Func<string, WorldObject> findObject,
            Func<Vector2Int, bool> sectorLoaded, Func<WorldItemRecord, WorldObject, Vector2Int, WorldObject> create)
        {
            // Records are replaced on capture, so this reference snapshot stays stable during callbacks.
            // Clone only when constructing an object, not every loaded/unavailable item on each retry.
            var pending = new List<WorldItemRecord>();
            bool aligned = renderOrigin.x % WorldState.SectorSize == 0 && renderOrigin.y % WorldState.SectorSize == 0;
            Vector2Int origin = WorldState.SectorOf(renderOrigin.x, renderOrigin.y);
            foreach (var pair in _destinations)
            {
                var key = pair.Key;
                if (!key.Carried && key.Map != map) continue;
                if (key.Owner != null)
                {
                    // A bag can itself be created during this pass. Its children must stay pending.
                    if (!_items.ContainsKey(key.Owner) && !findObject(key.Owner)) continue;
                }
                else if (key.Carried || (aligned && !sectorLoaded(key.Sector - origin))) continue;
                foreach (string id in pair.Value)
                    if (!findObject(id)) pending.Add(_items[id]);
            }
            if (pending.Count > 1) pending.Sort((a, b) => _order[a.Oid].CompareTo(_order[b.Oid]));
            int restored = 0;
            bool progress;
            do
            {
                progress = false;
                for (int i = pending.Count - 1; i >= 0; i--)
                {
                    WorldItemRecord record = pending[i];
                    if (findObject(record.Oid)) { pending.RemoveAt(i); continue; }
                    Vector2Int tile = new Vector2Int(record.GlobalX, record.GlobalY) - renderOrigin;
                    WorldObject parent = null;
                    if (!string.IsNullOrEmpty(record.ParentOid))
                    {
                        parent = findObject(record.ParentOid);
                        if (!parent) continue;
                    }
                    else if (record.Carried || !sectorLoaded(WorldState.SectorOf(tile.x, tile.y))) continue;
                    if (!create(record.Clone(), parent, tile)) continue;
                    pending.RemoveAt(i);
                    restored++;
                    progress = true;
                }
            } while (progress && pending.Count > 0);
            return restored;
        }

        private static string NewIdentity() => "ITEM:" + Guid.NewGuid().ToString("N");

        private static void EnsureIdentity(WorldObject item)
        {
            if (string.IsNullOrEmpty(item.Oid)) item.Oid = NewIdentity();
        }
    }
}
