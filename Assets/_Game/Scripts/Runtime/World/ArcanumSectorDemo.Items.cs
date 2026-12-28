using System.Collections.Generic;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {

        private readonly WorldItemStore _worldItems = new WorldItemStore();
        private readonly HashSet<WorldObject> _consumingObjects = new HashSet<WorldObject>();

        private void CaptureItemLocation(WorldObject item, WorldObject holder)
        {
            if (!item || !Interaction.IsItemType(item.Type)) return;
            if (holder) item.ParentOid = holder.Oid;
            // Shop stock and provisional PCs need live object lookup only. The first
            // world snapshot walks the accepted pack once the menu has released it.
            if (_creation.IsOn)
            {
                _map.State?.RegisterByOid(item);
                return;
            }
            bool carried = holder && CarriesForParty(holder);
            Vector2Int tile = (holder ? LiveTileOf(holder) : item.Tile) + _worldDeltas.RenderOrigin;
            string parent = holder ? holder.Oid : item.ParentOid;
            if (carried || !IsAsPlaced(item, parent, tile)) _worldItems.Capture(item, _map.Folder, parent, tile, carried);
            _map.State?.RegisterByOid(item);
        }

        // Such an item comes with its sector again, as it is, and needs no record. The scan of a save asks this too, on
        // its worker threads.
        private bool IsAsPlaced(WorldObject item, string parentOid, Vector2Int globalTile)
            => WorldItemStore.IsAsPlaced(item, _map.Folder, parentOid, globalTile) && ComesWithMap(parentOid);

        // One who has a record of his own, or a bag that has one, is made anew from it, and that without what the map
        // data gave him.
        private bool ComesWithMap(string holderOid)
            => string.IsNullOrEmpty(holderOid) || (!_worldActors.ContainsKey(holderOid) && !_worldItems.Owns(holderOid));

        // Whether an item made of the map data may enter the world, or a record has it elsewhere or otherwise.
        private bool IsLeftToMap(WorldObject item)
            => !_worldItems.Owns(item.Oid) || (ComesWithMap(item.ParentOid) && !_worldDeltas.HasRecord(_map.Folder, item.Oid)
                && _worldItems.ForgetIfAsPlaced(item));

        private bool CarriesForParty(WorldObject holder) => holder == _playerObject || holder.IsFollower || TravelsWithParty(holder);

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
            using var sample = SectorMarkers.DetachItem.Auto();
            foreach (SectorHandle sector in _map.Sectors.Values) sector.Objects.RemoveAll(obj => obj == item);
            _map.Arriving?.Objects.Remove(item);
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
            _map.State?.Deregister(item);
            // An item knows its holder by the holder's id: a creature made at run time (a script's, an
            // encounter's) has none until something needs one — without it the item would count as
            // lying loose, and taking it would leave it in the creature's list as well.
            item.ParentOid = string.IsNullOrEmpty(holder.Oid) ? SpellObjectIdentity(holder) : holder.Oid;
            if (item.ItemDecayAtMs > 0 && holder.PrototypeNumber != WorldObject.JunkPilePrototype) item.ItemDecayAtMs = 0;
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
            if (!item || !Interaction.IsItemType(item.Type)) return;
            WorldObject previous = FindSpellObject(item.ParentOid);
            if (previous)
            {
                previous.Inventory?.Remove(item);
                GoldPurses.Detach(item, previous);
                item.IsGoldPurse = false;
            }
            if (!isNew) DetachItemFromSectors(item);
            _map.State?.Deregister(item);
            item.ParentOid = null;
            item.ObjectFlags &= ~0x1000u;
            item.Pictures = _objects.Pictures;
            item.InvLocation = -1;
            item.Tile = tile;
            item.TileKey = 0; // in the middle, also on the tile it was taken from (object_drop, 0x4415C0)
            SectorHandle sector = null;
            _map.Sectors.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out sector);
            item.transform.SetParent(sector != null && sector.Root ? sector.Root.transform : transform, false);
            item.transform.localPosition = IsoProjection.TileToWorld(tile.x, tile.y, PixelsPerUnit);
            if (!item.View) item.View = item.GetComponent<SpriteRenderer>();
            if (!item.View) item.View = item.gameObject.AddComponent<SpriteRenderer>();
            if (_vfs != null) item.View.sprite = _objects.PictureOf(item);
            item.View.sharedMaterial = _materials.Of(item);
            item.transform.localScale = Vector3.one * item.DrawnScale;
            item.View.enabled = !item.Off && (item.ObjectFlags & 0x100) == 0;
            item.gameObject.SetActive(!item.Off);
            _map.State?.Register(item);
            // Where no sector stands nobody would take the item away again, not even with the map.
            if (sector == null) _pinnedSpellObjects.Add(item);
            else if (!sector.Objects.Contains(item)) sector.Objects.Add(item);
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
                    if (_controllers.FighterOf(obj)) _controllers.FighterOf(obj).enabled = false;
                    if (obj.Critter != null) Combat?.Leave(obj.Critter);
                    _sim?.Unregister(obj.Critter);
                }
                if (obj.Inventory != null)
                    foreach (WorldObject item in new List<WorldObject>(obj.Inventory)) ConsumePersistedObject(item);
                if (obj.Type == Formats.Objects.ObjectType.Npc)
                    Casting.Maintenance?.InterruptForObjectChange(obj, _magickMemory.CurrentRun);
                else Casting.DetachSourceItem(obj);
                WorldObject parent = FindSpellObject(obj.ParentOid);
                GoldPurses.Detach(obj, parent);
                if (parent) _packs.Remove(obj, parent);
                obj.ObjectFlags |= 1u; // OF_DESTROYED; Unity's actual destruction is deferred
                if (obj == _dialogWith) CloseConversation();
                RemoveSpeech(obj);
                _scriptTimeEvents.RemoveObject(OidFor(obj));
                if (!_creation.IsOn && Interaction.IsItemType(obj.Type)) _worldItems.MarkRemoved(obj);
                bool createdProp = !string.IsNullOrEmpty(obj.Oid) && _worldProps.Remove(obj.Oid);
                if (createdProp) _worldDeltas.ForgetPlacement(obj.Oid);
                else _worldDeltas.MarkRemoved(obj);
                DetachItemFromSectors(obj);
                _permanentSpellObjects.Remove(obj);
                _map.State?.Deregister(obj);
                if (createdProp) RefreshSpellObjectBlocking(obj.Tile, null);
                Destroy(obj.gameObject);
                CollapseJunkPile(parent);
            }
            finally { _consumingObjects.Remove(obj); }
        }

        private void RestoreLoadedWorldItems()
        {
            using var sample = SectorMarkers.ItemSweep.Auto();
            if (_map.State == null) return;
            _worldItems.RestoreAvailable(_map.Folder, _worldDeltas.RenderOrigin, FindSpellObject,
                _map.State.IsSectorLoaded, RestoreWorldItem);
            // The first sector streams in before the player and the sectors around it: a flight that went
            // on then would find neither its thrower nor its target.
            if (_worldReady && !_transitioning) RestoreThrownItems();
        }

        private WorldObject RestoreWorldItem(WorldItemRecord record, WorldObject holder, Vector2Int tile)
        {
            if (holder?.Inventory != null)
                foreach (WorldObject existing in holder.Inventory)
                    if (existing && existing.Oid == record.Oid)
                    {
                        _map.State.RegisterByOid(existing);
                        return existing;
                    }
            if (_leftOut.Contains(record.Oid)) return null;
            WorldObject item = null;
            try
            {
                item = CreateItemFromProto(record.Item.Proto, record.Item.InvLocation, record.Oid,
                    holder ? holder.transform : transform);
                if (!item) return null; // retain the record if its prototype or licensed art is unavailable
                ApplySavedItem(item, record.Item);
                if (holder) MoveToHolder(item, holder, isNew: true);
                else MoveToGround(item, tile, isNew: true);
            }
            catch (System.Exception e)
            {
                LeaveOutItem(item, holder, record.Oid, e);
                return null;
            }

            if (!holder)
            {
                if (item.PendingThrow != null) _restoredThrows.Add(item);
                return item;
            }

            if (holder == _playerObject && _playerCtrl) _playerCtrl.Body.Wear(holder);
            if (holder.TryGetComponent(out FollowerController follower)) follower.RefreshArt();
            if (NpcCombatant.TryGet(holder, out NpcCombatant combatant)) combatant.RefreshArt();
            return item;
        }

        // What threw when it was brought back from the save, by its identity. The record stays as it was, and it is
        // not tried again before the next load.
        private readonly HashSet<string> _leftOut = new HashSet<string>();

        private void LeaveOutItem(WorldObject item, WorldObject holder, string oid, System.Exception error)
        {
            _leftOut.Add(oid);
            Debug.LogError($"The item {oid} cannot be brought back from the save and is left out: {error}", this);
            if (!item) return;
            if (holder && holder.Inventory != null) holder.Inventory.Remove(item);
            _decayingItems.Remove(item);
            DetachItemFromSectors(item);
            _map.State.Deregister(item);
            Destroy(item.gameObject);
        }

        private void ApplySavedItem(WorldObject item, ItemRecord record)
        {
            uint previousArt = item.ArtId;
            ItemSaveMapper.Apply(record, item);
            if (item.ItemDecayAtMs > 0 && !_decayingItems.Contains(item)) _decayingItems.Add(item);
            if (item.ArtId != previousArt && _vfs != null)
            {
                item.Icon = null;
                _itemPictures.InPack(item);
            }
            SpellResources.Track(item);
            _map.State?.RegisterByOid(item);
            PatchObject(item);
        }

        private void DeregisterInventoryItems(WorldObject holder)
        {
            if (!holder || holder.Inventory == null) return;
            foreach (WorldObject item in holder.Inventory)
                if (item)
                {
                    DeregisterInventoryItems(item);
                    // The object lives to the end of the frame. Its hour goes on in its record: due in this very
                    // tick, it would find no pile around it and lose that hour for good.
                    if (item.ItemDecayAtMs > 0) _decayingItems.Remove(item);
                    _map.State?.Deregister(item);
                }
        }

        /// <summary>Makes a thing on a tile and hands it over. Only the making can fail: a refused thing stays on the ground, and
        /// one that joins a stack may be gone when this returns.</summary>
        public bool TryCreateItemFor(int protoNum, WorldObject holder, Vector2Int tile, out WorldObject made)
        {
            made = CreateItemFromProto(protoNum, -1,
                oid: $"CRAFT_{protoNum}_{System.Guid.NewGuid():N}", parent: holder.transform);
            if (!made) return false;
            // object_create places the item loose before item_transfer runs GET. A veto leaves it there;
            // a callback may instead destroy or move it, so never drop it again afterward.
            NotifyItemDropped(made, tile);
            _packs.Transfer(made, holder);
            return true;
        }
    }
}
