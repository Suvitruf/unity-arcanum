using System.Collections.Generic;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using Unity.Profiling;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private static readonly ProfilerMarker DetachItemMarker = new ProfilerMarker("Arcanum.Sector.DetachItem");

        private readonly WorldItemStore _worldItems = new WorldItemStore();
        private readonly HashSet<WorldObject> _consumingObjects = new HashSet<WorldObject>();

        private void CaptureItemLocation(WorldObject item, WorldObject holder)
        {
            if (!item || !IsItem(item.Type)) return;
            if (holder) item.ParentOid = holder.Oid;
            // Shop stock and provisional PCs need live object lookup only. The first
            // world snapshot walks the accepted pack once the menu has released it.
            if (InCreationMenu)
            {
                _worldState?.RegisterByOid(item);
                return;
            }
            bool carried = holder && (holder == _playerObject || holder.IsFollower || TravelsWithParty(holder));
            Vector2Int tile = holder ? LiveTileOf(holder) : item.Tile;
            _worldItems.Capture(item, _mapFolder, holder ? holder.Oid : item.ParentOid,
                tile + _worldDeltas.RenderOrigin, carried);
            _worldState?.RegisterByOid(item);
        }

        private void CaptureInventoryItems(WorldObject holder)
        {
            if (!holder || holder.Inventory == null) return;
            foreach (WorldObject item in holder.Inventory)
            {
                if (!item) continue;
                CaptureItemLocation(item, holder);
                CaptureInventoryItems(item);
            }
        }

        private void DetachItemFromSectors(WorldObject item)
        {
            using var sample = DetachItemMarker.Auto();
            foreach (SectorHandle sector in _sectors.Values) sector.Objects.RemoveAll(obj => obj == item);
            _loadingHandle?.Objects.Remove(item);
            _pinnedSpellObjects.Remove(item);
        }

        /// <summary>Called after an inventory mutation. Ownership, scene lifetime, object lookup and
        /// persistence move together, even when the item's authored sector is still loaded.</summary>
        public void NotifyItemMoved(WorldObject item, WorldObject holder)
            => MoveToHolder(item, holder, isNew: false);

        private void MoveToHolder(WorldObject item, WorldObject holder, bool isNew)
        {
            if (!item || !holder) return;
            WorldObject previous = FindSpellObject(item.ParentOid);
            if (previous && previous != holder)
            {
                previous.Inventory?.Remove(item);
                GoldPurses.Detach(item, previous);
                item.IsGoldPurse = false; // a transferred pile joins the recipient's existing purse normally
            }
            if (!holder.EnsureInventory().Contains(item)) holder.Inventory.Add(item);
            if (!isNew) DetachItemFromSectors(item);
            _worldState?.Deregister(item);
            // An item knows its holder by the holder's id: a creature made at run time (a script's, an
            // encounter's) has none until something needs one — without it the item would count as
            // lying loose, and taking it would leave it in the creature's list as well.
            item.ParentOid = string.IsNullOrEmpty(holder.Oid) ? SpellObjectIdentity(holder) : holder.Oid;
            if (item.ItemDecayAtMs > 0 && holder.PrototypeNumber != JunkPilePrototype) item.ItemDecayAtMs = 0;
            GoldPurses.BindRestored(item, holder);
            item.ObjectFlags |= 0x1000u; // OF_INVENTORY (object.c inventory insertion)
            item.transform.SetParent(holder.transform, false);
            if (item.View) item.View.enabled = false;
            item.gameObject.SetActive(false);
            _permanentSpellObjects.Remove(item); // ordinary items have one canonical ownership record
            CaptureItemLocation(item, holder);
            CaptureInventoryItems(item);
            if (previous != holder) CollapseJunkPile(previous);
        }

        /// <summary>Moves an existing item onto the map without changing its identity or instance state.</summary>
        public void NotifyItemDropped(WorldObject item, Vector2Int tile)
            => MoveToGround(item, tile, isNew: false);

        private void MoveToGround(WorldObject item, Vector2Int tile, bool isNew)
        {
            if (!item || !IsItem(item.Type)) return;
            WorldObject previous = FindSpellObject(item.ParentOid);
            if (previous)
            {
                previous.Inventory?.Remove(item);
                GoldPurses.Detach(item, previous);
                item.IsGoldPurse = false;
            }
            if (!isNew) DetachItemFromSectors(item);
            _worldState?.Deregister(item);
            item.ParentOid = null;
            item.ObjectFlags &= ~0x1000u;
            item.ReRender = ReRenderObject;
            item.InvLocation = -1;
            item.Tile = tile;
            SectorHandle sector = null;
            _sectors.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out sector);
            item.transform.SetParent(sector != null && sector.Root ? sector.Root.transform : transform, false);
            item.transform.localPosition = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            if (!item.View) item.View = item.GetComponent<SpriteRenderer>();
            if (!item.View) item.View = item.gameObject.AddComponent<SpriteRenderer>();
            if (_vfs != null) item.View.sprite = ReRenderObject(item);
            if (_material) item.View.sharedMaterial = _material;
            item.View.sortingOrder = (tile.x + tile.y) * 2 + 1;
            item.View.enabled = !item.Off && (item.ObjectFlags & 0x100) == 0;
            item.gameObject.SetActive(!item.Off);
            _worldState?.Register(item);
            if (sector != null && !sector.Objects.Contains(item)) sector.Objects.Add(item);
            _permanentSpellObjects.Remove(item);
            CaptureItemLocation(item, null);
            CaptureInventoryItems(item);
            CollapseJunkPile(previous);
        }

        private void ConsumePersistedObject(WorldObject obj)
        {
            if (!obj || (obj.ObjectFlags & 1u) != 0 || !_consumingObjects.Add(obj)) return;
            try
            {
                if (!RunAttachedScript(obj, obj, Arcanum.Formats.Script.Sap.Destroy)) return;
                // object_destroy -> sub_45E180. A destroy script may veto all of this.
                if (obj.Type == Formats.Objects.ObjectType.Npc)
                {
                    if ((obj.NpcFlags & WorldObject.OnfAiWaitHere) != 0 && obj.EnsureCritter() is NpcCharacter npc)
                        UnwaitFollower(npc, force: true);
                    DisbandCritter(obj, force: true);
                    ReleaseDestroyedLeader(obj);
                    if (obj.ActiveCombatant) obj.ActiveCombatant.enabled = false;
                    if (obj.Critter != null) Combat?.Leave(obj.Critter);
                    _sim?.Unregister(obj.Critter);
                }
                if (obj.Inventory != null)
                    foreach (WorldObject item in new List<WorldObject>(obj.Inventory)) ConsumePersistedObject(item);
                if (obj.Type == Formats.Objects.ObjectType.Npc)
                    Casting.Maintenance?.InterruptForObjectChange(obj, Casting.CurrentRun);
                else Casting.DetachSourceItem(obj);
                WorldObject parent = FindSpellObject(obj.ParentOid);
                GoldPurses.Detach(obj, parent);
                if (parent) InventoryOperations.Remove(obj, parent);
                obj.ObjectFlags |= 1u; // OF_DESTROYED; Unity's actual destruction is deferred
                _scriptTimeEvents.RemoveObject(OidFor(obj));
                if (!InCreationMenu && IsItem(obj.Type)) _worldItems.MarkRemoved(obj);
                bool createdProp = !string.IsNullOrEmpty(obj.Oid) && _worldProps.Remove(obj.Oid);
                if (createdProp) _worldDeltas.ForgetPlacement(obj.Oid);
                else _worldDeltas.MarkRemoved(obj);
                DetachItemFromSectors(obj);
                _permanentSpellObjects.Remove(obj);
                _worldState?.Deregister(obj);
                if (createdProp) RefreshSpellObjectBlocking(obj.Tile, null);
                Destroy(obj.gameObject);
                CollapseJunkPile(parent);
            }
            finally { _consumingObjects.Remove(obj); }
        }

        private void RestoreLoadedWorldItems()
        {
            using var sample = ItemSweepMarker.Auto();
            if (_worldState == null) return;
            _worldItems.RestoreAvailable(_mapFolder, _worldDeltas.RenderOrigin, FindSpellObject,
                _worldState.IsSectorLoaded, RestoreWorldItem);
            RestoreThrownItems();
        }

        private WorldObject RestoreWorldItem(WorldItemRecord record, WorldObject holder, Vector2Int tile)
        {
            if (holder?.Inventory != null)
                foreach (WorldObject existing in holder.Inventory)
                    if (existing && existing.Oid == record.Oid)
                    {
                        _worldState.RegisterByOid(existing);
                        return existing;
                    }
            WorldObject item = CreateItemFromProto(record.Item.Proto, record.Item.InvLocation, record.Oid,
                holder ? holder.transform : transform);
            if (!item) return null; // retain the record if its prototype or licensed art is unavailable
            ApplySavedItem(item, record.Item);
            if (holder)
            {
                MoveToHolder(item, holder, isNew: true);
                if (holder == _playerObject && _playerCtrl) _playerCtrl.ApplyEquipment(holder);
                holder.GetComponent<FollowerController>()?.RefreshArt();
                holder.GetComponent<NpcCombatant>()?.RefreshArt();
            }
            else
            {
                MoveToGround(item, tile, isNew: true);
                if (item.PendingThrow != null) _restoredThrows.Add(item);
            }
            return item;
        }

        private void ApplySavedItem(WorldObject item, ItemRecord record)
        {
            uint previousArt = item.ArtId;
            ItemSaveMapper.Apply(record, item);
            if (item.ItemDecayAtMs > 0 && !_decayingItems.Contains(item)) _decayingItems.Add(item);
            if (item.ArtId != previousArt && _vfs != null)
            {
                item.Icon = null;
                EnsureInventoryIcon(item);
            }
            SpellResources.Track(item);
            _worldState?.RegisterByOid(item);
        }

        private void DeregisterInventoryItems(WorldObject holder)
        {
            if (!holder || holder.Inventory == null) return;
            foreach (WorldObject item in holder.Inventory)
                if (item)
                {
                    DeregisterInventoryItems(item);
                    _worldState?.Deregister(item);
                }
        }
    }
}
