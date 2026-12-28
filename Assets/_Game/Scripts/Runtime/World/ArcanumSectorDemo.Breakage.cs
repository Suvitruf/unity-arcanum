using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.Script;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        // combat.c:1929 and object.c:2536. A use or bust script can deal more damage to its own
        // attachee. Complete the outer transition exactly once.
        private readonly HashSet<WorldObject> _breakingObjects = new HashSet<WorldObject>();

        private void BreakFromDamage(WorldObject target, WorldObject attacker, WorldObject responsible, bool ranged)
        {
            if (!_breakingObjects.Add(target)) return;
            try
            {
                InvokeAttachedTrap(ranged ? null : attacker, target);
                if (target && (target.ObjectFlags & 1u) == 0) BustObject(target, attacker);
                // After object_bust: the object has left the sector index, but its fields and tile
                // remain readable until Unity disposes the handle at the end of the frame.
                if (target) NotifyPropertyGuards(responsible, target, false);
            }
            finally { _breakingObjects.Remove(target); }
        }

        private void BustObject(WorldObject target, WorldObject attacker)
        {
            if (!target || (target.ObjectFlags & 1u) != 0) return;
            switch (target.Type)
            {
                case ObjectType.Portal:
                    if (!Interaction.IsWindow(target)) { RemoveBrokenObject(target); return; }
                    target.PortalFlags |= 0x80;
                    if ((target.ArtId & 0x200) == 0) target.SetArt((target.ArtId | 0x200u) & ~(31u << 14));
                    target.IsOpen = target.ClosesItself = false;
                    if (target.PortalAnimating && target.View && target.View.TryGetComponent(out PortalAnimator animator))
                        animator.enabled = false;
                    RunAttachedScript(attacker, target, Sap.Bust);
                    return;
                case ObjectType.Container:
                    if (target.PrototypeNumber == WorldObject.JunkPilePrototype) { target.HpDamage = 0; return; }
                    SpillBrokenContainer(target);
                    Vector2Int tile = target.Tile;
                    RemoveBrokenObject(target);
                    List<WorldObject> remaining = _map.State?.ObjectsAt(tile);
                    if (remaining != null)
                        foreach (WorldObject obj in remaining)
                            if (obj && !obj.Off && (obj.ObjectFlags & 1u) == 0 && (Interaction.IsItemType(obj.Type) || obj.Type == ObjectType.Container))
                            { _scriptEffects.PlayOfSpell(obj, 1203); break; }
                    return;
                case ObjectType.Scenery:
                    if ((target.SceneryFlags & 0x20) != 0)
                    {
                        RunAttachedScript(attacker, target, Sap.Bust);
                        if (!target || (target.ObjectFlags & 1u) != 0) return;
                        target.SceneryFlags |= 0x400;
                        target.HpDamage = 0;
                        target.RespawnAtMs = (_timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L) + ObjectBreakage.RespawnDelayMs(target.SceneryRespawnDelay);
                        SetObjectOff(target, true);
                        TrackSceneryRespawn(target);
                        return;
                    }
                    if ((target.SceneryFlags & 2) != 0) { RemoveBrokenObject(target); return; }
                    if (target.DestroyedArtId != uint.MaxValue) target.SetArt(target.DestroyedArtId);
                    target.SceneryFlags |= 2;
                    target.HpDamage = target.HpPoints + target.HpAdjustment;
                    target.ObjectFlags |= 0x400000;
                    target.Invulnerable = true;
                    RunAttachedScript(attacker, target, Sap.Bust);
                    PlayBreakSound(target, false);
                    return;
                case ObjectType.Trap:
                    if (target.DestroyedArtId == uint.MaxValue || (target.TrapFlags & 2u) != 0) { RemoveBrokenObject(target); return; }
                    target.SetArt(target.DestroyedArtId);
                    target.HpDamage = 0;
                    target.TrapFlags |= 2;
                    RunAttachedScript(attacker, target, Sap.Bust);
                    PlayBreakSound(target, false);
                    return;
                default:
                    if (!Interaction.IsItemType(target.Type)) return;
                    if (ObjectBreakage.IsItemArtDestroyed(target.ArtId)) { RemoveBrokenObject(target); return; }
                    target.SetArt(ObjectBreakage.WithItemArtDestroyed(target.ArtId, true));
                    if (target.InventoryArtId.HasValue)
                        target.InventoryArtId = ObjectBreakage.WithItemArtDestroyed(target.InventoryArtId.Value, true);
                    target.HpDamage = 0;
                    WorldObject holder = FindSpellObject(target.ParentOid);
                    if (holder && target.InvLocation >= 1000 && target.InvLocation <= 1008 && !_packs.SetLocation(target, holder, -1))
                        NotifyItemDropped(target, holder.Tile);
                    target.Icon = null;
                    _itemPictures.InPack(target);
                    CaptureItemLocation(target, FindSpellObject(target.ParentOid));
                    PlayBreakSound(target, false);
                    RunAttachedScript(attacker, target, Sap.Bust);
                    return;
            }
        }

        private void PlayBreakSound(WorldObject obj, bool destroying)
        {
            if (!obj || obj.SoundEffect <= 0 || obj.Type == ObjectType.Portal || obj.Type == ObjectType.Container ||
                (Interaction.IsItemType(obj.Type) && obj.Type != ObjectType.Weapon)) return;
            _audio?.PlayAt(obj.SoundEffect + (obj.Type == ObjectType.Weapon ? 1 : 0) + (destroying ? 1 : 0), obj.transform.position);
        }

        private void RemoveBrokenObject(WorldObject obj)
        {
            PlayBreakSound(obj, true);
            bool wasBlocker = obj.Blocks || obj.Type == ObjectType.Portal;
            Vector2Int tile = obj.Tile;
            ConsumePersistedObject(obj);
            if (wasBlocker && (!obj || (obj.ObjectFlags & 1u) != 0)) RefreshSpellObjectBlocking(tile, null);
        }

        private void SpillBrokenContainer(WorldObject container)
        {
            // Retail 0x463790 (arcanum-ce lost the call): a chest that spawns its loot once and was never
            // opened rolls it now, so breaking it open drops what opening it would have shown.
            if ((container.ContainerFlags & SpawnOnce) != 0) GenerateInventory(container);
            if (container.Inventory == null) return;
            var contents = new List<WorldObject>(container.Inventory);
            for (int i = contents.Count - 1; i >= 0; i--)
            {
                WorldObject item = contents[i];
                if (!item || !container.Inventory.Contains(item)) continue;
                _packs.Remove(item, container);
                if (!item || (item.ObjectFlags & 1u) != 0 || item.ParentOid != container.Oid) continue;
                item.ParentOid = null;
                ScatterBrokenContainerItem(item, container.Tile);
            }
        }

        // item.c:3906/3927. A single item lies loose. A second item creates a junk pile
        // and gathers all loose items, or uses the existing pile at this location. Only the
        // item laid down is given two days: the gathered ones keep the hour they had, or none.
        private void ScatterBrokenContainerItem(WorldObject item, Vector2Int tile)
        {
            List<WorldObject> at = _map.State?.ObjectsAt(tile);
            WorldObject pile = null;
            List<WorldObject> loose = null;
            if (at != null)
                foreach (WorldObject obj in at)
                {
                    if (!obj || obj.Off || (obj.ObjectFlags & 1) != 0) continue;
                    if (obj.Type == ObjectType.Container && obj.PrototypeNumber == WorldObject.JunkPilePrototype) { pile = obj; break; }
                    if (Interaction.IsItemType(obj.Type)) (loose ??= new List<WorldObject>()).Add(obj);
                }
            if (!pile && loose != null)
            {
                pile = SpawnSpellObject(WorldObject.JunkPilePrototype, tile);
                if (pile)
                {
                    _permanentSpellObjects.Add(pile);
                    foreach (WorldObject groundItem in loose) _packs.Transfer(groundItem, pile);
                }
            }
            if (!pile || !_packs.Insert(item, pile)) NotifyItemDropped(item, tile);
            ScheduleSpilledItemDecay(item);
        }

        // item.c:463540. Removing the penultimate item exposes the last one on the ground.
        // The pile the loot window is open on: it is left alone until the window closes
        // (inven_ui_destroy → sub_4ED6C0 → sub_463540, inven_ui.c:1132, item.c:1747).
        private WorldObject _pileLookedInto;

        private void CollapseJunkPile(WorldObject pile)
        {
            if (pile && pile == _pileLookedInto) return;
            if (!pile || pile.PrototypeNumber != WorldObject.JunkPilePrototype || _consumingObjects.Contains(pile)
                || pile.Inventory == null || pile.Inventory.Count > 1 || !_breakingObjects.Add(pile)) return;
            try
            {
                WorldObject last = pile.Inventory.Count > 0 ? pile.Inventory[0] : null;
                if (last) _packs.Remove(last, pile);
                Vector2Int tile = pile.Tile;
                ConsumePersistedObject(pile);
                if (last && last.ParentOid == pile.Oid && (last.ObjectFlags & 1u) == 0)
                {
                    last.ParentOid = null;
                    ScatterBrokenContainerItem(last, tile);
                }
            }
            finally { _breakingObjects.Remove(pile); }
        }

        private readonly List<WorldObject> _decayingItems = new List<WorldObject>();

        // item_decay / item_can_decay (item.c:4487). The save stores absolute game time.
        private void ScheduleSpilledItemDecay(WorldObject item)
        {
            if (!item || (item.ObjectFlags & 1u) != 0 || (item.ItemFlags & 0x20000) != 0) return;
            WorldObject holder = FindSpellObject(item.ParentOid);
            if (!string.IsNullOrEmpty(item.ParentOid) && (!holder || holder.PrototypeNumber != WorldObject.JunkPilePrototype)) return;
            item.ItemDecayAtMs = EventNowMs + 2 * GameCalendar.MsPerDay;
            if (!_decayingItems.Contains(item)) _decayingItems.Add(item);
            CaptureItemLocation(item, holder);
        }

        private void ProcessSpilledItemDecay(long gameMs)
        {
            for (int i = _decayingItems.Count - 1; i >= 0; i--)
            {
                WorldObject item = _decayingItems[i];
                if (item && item.ItemDecayAtMs > gameMs) continue;
                if (item && item.ItemDecayAtMs > 0 && (item.ObjectFlags & 1u) == 0
                    && _windows && _windows.TryGetOpenWindow(out UI.InventoryWindow _))
                {
                    item.ItemDecayAtMs = gameMs + 60000L;
                    CaptureItemLocation(item, FindSpellObject(item.ParentOid));
                    continue;
                }
                _decayingItems.RemoveAt(i);
                if (!item || item.ItemDecayAtMs <= 0 || (item.ObjectFlags & 1u) != 0) continue;
                // The last thing of a pile is laid out anew and gets two more days (sub_463540 →
                // sub_466E50, item.c:1770) — from the hour this one went at.
                long before = _firingAtMs;
                _firingAtMs = FiredAt(item.ItemDecayAtMs, gameMs);
                item.ItemDecayAtMs = 0;
                try
                {
                    WorldObject holder = FindSpellObject(item.ParentOid);
                    if ((item.ItemFlags & 0x20000) == 0 && (string.IsNullOrEmpty(item.ParentOid) || (holder && holder.PrototypeNumber == WorldObject.JunkPilePrototype)))
                        ConsumePersistedObject(item);
                    if (item && (item.ObjectFlags & 1u) == 0) CaptureItemLocation(item, holder);
                }
                catch (System.Exception e)
                {
                    ReportFault("The decay", item, e);
                }
                finally { _firingAtMs = before; }
            }
        }

        private readonly List<WorldObject> _respawningScenery = new List<WorldObject>();

        private void TrackSceneryRespawn(WorldObject scenery)
        {
            if (scenery.RespawnAtMs > 0 && !_respawningScenery.Contains(scenery)) _respawningScenery.Add(scenery);
        }

        private void ProcessSceneryRespawns()
        {
            if (!_timeOfDay) return;
            ProcessSceneryRespawns(_timeOfDay.Calendar.TotalMs);
            ProcessSpilledItemDecay(_timeOfDay.Calendar.TotalMs);
        }

        public void ProcessSceneryRespawns(long gameMs)
        {
            for (int i = _respawningScenery.Count - 1; i >= 0; i--)
            {
                WorldObject scenery = _respawningScenery[i];
                if (scenery && scenery.RespawnAtMs > gameMs) continue;
                _respawningScenery.RemoveAt(i);
                if (!scenery || (scenery.SceneryFlags & 0x400) == 0) continue;
                scenery.RespawnAtMs = 0;
                scenery.SceneryFlags &= ~0x400u;
                try
                {
                    SetObjectOff(scenery, false);
                }
                catch (System.Exception e)
                {
                    ReportFault("The return", scenery, e);
                }
            }
        }
    }
}
