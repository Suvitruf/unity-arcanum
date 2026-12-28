using System.Collections;
using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // Which sectors are in, what becomes of the things of one that comes or goes, and what SectorLoader asks for.
    public sealed partial class ArcanumSectorDemo : ISectorWorld
    {
        /// <summary>A sector is on its way in or out.</summary>
        public bool IsSectorStreaming => _sectors.IsStreaming;

        // ── the window around the party ───────────────────────────────────────────────────────────────

        // The world depends on it for as long as it stands: whatever breaks it off, it begins anew.
        private IEnumerator StreamLoop()
        {
            while (_playerObject)
            {
                yield return GuardedRoutine.Run(StreamSectors(), error => Debug.LogException(error, this));
                yield return new WaitForSecondsRealtime(0.5f); // a fault that lasts does not fill the log
            }
        }

        // Keeps a window of sectors loaded around the player: fills the nearest missing in-window sector
        // (one at a time, each spread over frames by SectorLoader), then unloads sectors that have
        // drifted beyond the keep window (one ring of hysteresis so boundary-walking doesn't thrash).
        private IEnumerator StreamSectors()
        {
            int keepR = SectorRadius + 1;
            while (_playerObject)
            {
                // A jump point was triggered: perform the map transition here (serialized with streaming
                // so it can't race an in-flight sector), then resume the loop on the new map.
                if (_pendingJump.HasValue)
                {
                    _pendingNpcTeleport = default;
                    JumpPoint jp = _pendingJump.Value;
                    _pendingJump = null;
                    bool keepUnconscious = _keepUnconsciousOnJump;
                    _keepUnconsciousOnJump = false;
                    yield return TransitionTo(jp, keepUnconscious);
                    continue;
                }

                if (_pendingNpcTeleport.Actor) CompleteNpcTeleport();

                Vector2Int pc = _playerCtrl != null
                    ? WorldState.SectorOf(_playerCtrl.Tile.x, _playerCtrl.Tile.y)
                    : Vector2Int.zero;

                // Serialize out-of-window event loads with ordinary streaming and map changes.
                Vector2Int? requested = NextEventSector();
                if (requested.HasValue)
                {
                    Vector2Int sector = requested.Value;
                    _sectors.IsStreaming = true;
                    yield return _sectors.Load(sector.x, sector.y, forEvent: true);
                    _map.EventLoads.Remove(sector);
                    if (!_map.State.IsSectorLoaded(sector) && !IsChangingMap) _map.FailedSectors.Add(sector);
                    if (!IsChangingMap && !Combat.TurnBasedActive)
                    {
                        TickWaitingFollowers();
                        RegenWildNpcs();
                        PumpScriptTimeEvents();
                        ProcessBlasts();
                    }
                    yield return null;
                    continue;
                }

                Vector2Int? load = _sectors.NearestMissing(pc, SectorRadius);
                if (load.HasValue)
                {
                    _sectors.IsStreaming = true;
                    yield return _sectors.Load(load.Value.x, load.Value.y);
                    RefreshCameraBounds();
                    RefreshWalkabilityOverlay(); // keep the debug overlay in sync with newly-streamed blocking
                    // A completed nested coroutine can resume us in its final publication frame.
                    yield return null;
                    continue;
                }

                Vector2Int? drop = _sectors.FarthestOutside(pc, keepR);
                _sectors.IsStreaming = drop.HasValue;
                if (drop.HasValue)
                {
                    UnloadSector(drop.Value);
                    RefreshWalkabilityOverlay();
                }
                else if (_playerCtrl) _sectors.Forecast(pc, _playerCtrl.StreamingTarget);

                yield return null;
            }
        }

        // ── a sector comes ────────────────────────────────────────────────────────────────────────────

        LoadedMap ISectorWorld.Map => _map;
        Transform ISectorWorld.Root => transform;
        bool ISectorWorld.IsBetweenMaps => _transitioning;
        int ISectorWorld.SectorRadius => SectorRadius;
        bool ISectorWorld.JoinsGround => BatchTerrain;
        bool ISectorWorld.ShowsObjects => ShowObjects;
        bool ISectorWorld.ShowsRoofs => ShowRoofs;
        bool ISectorWorld.HidesMissiles => HideProjectiles;
        bool ISectorWorld.LogsPortals => LogPortals;
        bool ISectorWorld.LogsHeartbeats => LogHeartbeats;
        void ISectorWorld.PatchSavedChanges() => PatchSavedChanges();
        void ISectorWorld.Correct(string path, byte[] bytes, ObjectInstance record) => _scriptDb?.ApplyPlacementCorrections(path, bytes, record);
        void ISectorWorld.Patch(ObjectInstance record) => PatchRecord(record);
        void ISectorWorld.PlaceEvents(Dictionary<string, Vector2Int> sectorOf) => RecoverEventLocations(sectorOf);
        void ISectorWorld.RegisterScripts(SectorReader.PreparedSector data, long sectorId, Vector2Int sector)
            => RegisterSectorScripts(data, sectorId, sector.x, sector.y);
        void ISectorWorld.Publish(WorldObject body, ObjectInstance record) => PublishWorldObject(body, record);
        void ISectorWorld.CloseDoorway(Vector2Int tile, SectorHandle sector) => RefreshSpellObjectBlocking(tile, sector);

        bool ISectorWorld.MayBePacked(ObjectInstance record)
        {
            string oid = ObjectInstance.OidKey(record.Oid);
            return !_map.State.ByOid(oid) && _worldItems.MayBeAsPlaced(oid, _map.Folder, ObjectInstance.OidKey(record.ParentOid));
        }

        bool ISectorWorld.PublishPacked(WorldObject item)
        {
            // A save change or earlier duplicate may have claimed this ID during staging.
            if (_map.State.ByOid(item.Oid) || !IsLeftToMap(item) || !_worldDeltas.OnMaterialized(item, _map.Folder))
            {
                Destroy(item.gameObject);
                return false;
            }

            Character.SpellResources.Track(item);
            _map.State.RegisterByOid(item);
            return true;
        }

        void ISectorWorld.RestoreFollowers()
        {
            RestoreFollowers();
            RebindFollowerControllers();
        }

        void ISectorWorld.Complete(SectorHandle sector, long sectorId)
        {
            RestoreSectorProps(sector);
            RestoreSectorActors(sector);
            if (_clockSectors.TryGetValue(_map.Folder, out var clockSectors)) clockSectors.Remove(sectorId);
            _map.State.MarkSectorLoaded(sector.Sector);  // now walkable + pathable
            if (_worldReady && !_transitioning) GuardedRoutine.Try(() => RestoreMadeObjects(), this);
            using (SectorMarkers.RestoreItems.Auto()) GuardedRoutine.Try(RestoreLoadedWorldItems, this);
        }

        void ISectorWorld.Withdraw(WorldObject body)
        {
            _sim?.Unregister(body.Critter);
            TakeOut(body);
        }

        void ISectorWorld.Drop(SectorHandle sector)
        {
            foreach (WorldObject o in sector.Objects)
                if (o && !TravelsWithParty(o)) TakeOut(o);
            RemoveSector(sector);
        }

        private void PublishWorldObject(WorldObject wo, ObjectInstance obj)
        {
            SpriteRenderer sr = wo.View;
            uint artId = wo.ArtId;
            int gx = wo.Tile.x, gy = wo.Tile.y;
            if (wo.Type == ObjectType.Npc && !string.IsNullOrEmpty(wo.Oid) && _worldActors.ContainsKey(wo.Oid))
            {
                Destroy(sr.gameObject);
                return;
            }
            if (Interaction.IsItemType(obj.Type) && (_map.State.ByOid(ObjectInstance.OidKey(obj.Oid)) || !IsLeftToMap(wo)))
            {
                Destroy(sr.gameObject);
                return;
            }
            // Fire the first heartbeat ASAP so already-dead crash bodies resolve to corpses essentially at load
            // (the engine's random 0–5s jitter just spreads AI load; objects already stream in across frames).
            if (wo.HeartbeatScriptNum != 0 || wo.FirstHeartbeatScriptNum != 0)
                wo.NextHeartbeat = Time.time;
            if (wo.LightArtId != 0) wo.LightStartTime = Time.time;
            WorldObject existingSpellObject = _map.State.ByOid(wo.Oid);
            if (existingSpellObject && _pinnedSpellObjects.Contains(existingSpellObject))
            {
                RebindPinnedSpellObject(existingSpellObject, _map.Arriving, new Vector2Int(gx, gy));
                Destroy(sr.gameObject);
                return;
            }
            // Save overlay (documentation_unity/saves.md — engine base-then-save): snapshot the authored baseline,
            // then apply any saved delta; a consumed / player-carried object doesn't materialize at all.
            bool authoredOff = wo.Off;
            if (!_worldDeltas.OnMaterialized(wo, _map.Folder)) { Destroy(sr.gameObject); return; }
            if (wo.Off != authoredOff) _light.Switch(wo);
            QueueStoredCombatFocus(wo);
            TrackSceneryRespawn(wo);
            TrackLockTimer(wo);
            TrackRestock(wo);
            TrackDecay(wo);
            RelinkBedOccupant(wo);
            if (wo.View && (wo.ObjectFlags & 0x100u) != 0) wo.View.enabled = false; // OF_DONTDRAW (a sleeper in its bed)
            Character.SpellResources.Track(wo);
            _look.ShowFlags(wo);
            if ((wo.ObjectFlags & SpottedTrapFlag) != 0) ShowTrapMarker(wo);
            if (wo.Type == ObjectType.Npc && !wo.IsDead) _sim?.Register(wo.EnsureCritter());
            if (wo.ArtId != artId)
            {
                artId = wo.ArtId; // the delta carried an art change (an opened door, a swapped frame, …)
                Sprite deltaSprite = _objects.PictureOf(wo);
                if (deltaSprite != null) sr.sprite = deltaSprite;
                wo.IsOpen = wo.Type == ObjectType.Portal && ((wo.ArtId >> 14) & 0x1F) != 0; // recompute post-delta
            }
            if (wo.ClosesItself) DoorCloser.Await(wo, this);
            if (wo.Tile.x != gx || wo.Tile.y != gy)
            {
                // The delta moved it — a corpse rests where it fell, a follower holds its spot.
                sr.transform.position = IsoProjection.TileToWorld(wo.Tile.x, wo.Tile.y, PixelsPerUnit);
            }

            _map.State.Register(wo, isAsStored: true);
            _hazards.Track(wo);
            _map.State.RegisterByOid(wo);
            _map.Arriving?.Objects.Add(wo);
            if (wo.FollowsTheHour) _nocturnal?.Add(wo);

            // Crash-site bodies are placed dead in the data (OBJ_F_HP_DAMAGE ≥ max HP — the 32000 kill sentinel),
            // not killed by a script — and saved kills arrive the same way via the delta. The engine renders
            // them as corpses from that dead state (critter_is_dead = hp_current ≤ 0). Mark + pose them so
            // they read as lootable bodies (e.g. Isaac Zapruder + the camera).
            if ((obj.Type == ObjectType.Npc || obj.Type == ObjectType.Pc) && (wo.IsDead || wo.HpDamage >= DeadHpDamage))
            {
                wo.IsDead = true;
                LayCorpse(wo);
            }
            else if (wo.Type == ObjectType.Npc)
            {
                // A follower travels detached from its home sector, so revisiting that map streams its authored
                // mob back in as a SECOND copy beside the carried one — drop the duplicate (else two Virgils).
                if (IsCarriedFollowerDuplicate(wo)) DespawnDuplicate(wo);
                // Otherwise a saved follower re-joins the party as its map object appears; his saved inventory
                // overlay replaces the authored mob gear AFTER this sector's items are grouped (below).
                else if (wo.IsFollower && wo.EnsureCritter() is Character.NpcCharacter follower)
                {
                    RecruitFollower(follower, restoring: true);
                    _followersToRestore.Add(wo);
                }
            }

            // A saved-off object (OnMaterialized set wo.Off from the delta) must DEACTIVATE its GameObject
            // too — the engine's SetObjectOff does both. Without this the object keeps Off set but renders:
            // the "present after reload" asymmetry. Live hides already go through SetObjectOff; this makes
            // reload match (documentation_unity/saves.md). (Off objects still TICK heartbeats — that's how authored-off
            // NPCs reveal themselves; see TickObjectHeartbeats.)
            if (wo.Off && wo.gameObject.activeSelf) wo.gameObject.SetActive(false);
        }

        private void RestoreSectorProps(SectorHandle handle)
        {
            foreach (Saves.WorldPropRecord record in _worldProps.Values)
            {
                if (record.Map != _map.Folder) continue;
                Vector2Int tile = new Vector2Int(record.X, record.Y) - _worldDeltas.RenderOrigin;
                if (WorldState.SectorOf(tile.x, tile.y) != handle.Sector || _map.State.ByOid(record.Oid)) continue;
                try
                {
                    WorldObject body = MaterializeDynamic(record.Proto, tile, placement: record);
                    if (!body) continue;
                    AttachSpellPinToSector(body, handle, body.Tile);
                    TrackRestock(body);
                    TrackSceneryRespawn(body);
                    TrackLockTimer(body);
                }
                catch (System.Exception e)
                {
                    LeaveOutSaved(record.Oid, e);
                }
            }
        }

        // ── a sector goes ─────────────────────────────────────────────────────────────────────────────

        // Reverses SectorLoader.Load: deregister its objects, release its blocked tiles, destroy its subtree.
        // Object changes are flushed into the delta store first (the engine flushes sector .difs on unload) —
        // their GameObjects die here, but their state survives for the save and the next visit.
        private void UnloadSector(Vector2Int sec)
        {
            using var sample = SectorMarkers.Unload.Auto();
            if (!_map.Sectors.TryGetValue(sec, out SectorHandle handle)) return;
            if (!_transitioning) TransferDepartedNpcs(handle);
            using var removals = new WorldState.RemovalBatch(_map.State);
            try
            {
                foreach (WorldObject o in handle.Objects)
                    if (o) RetireObject(o);
            }
            finally
            {
                RemoveSector(handle); // never to stand on the next map
            }
        }

        private void RetireObject(WorldObject o)
        {
            bool travels = TravelsWithParty(o);
            if (!travels && !_transitioning && (IsActiveSpellObject(o) || _controllers.FighterOf(o) || o.IsInCombat || IsTemporaryEncounter(o) || KeepForEvent(o)))
            {
                o.transform.SetParent(transform, true);
                _pinnedSpellObjects.Add(o);
                return;
            }

            try { FlushWithInventory(o); }
            catch (System.Exception e) { Debug.LogException(e, this); } // it keeps the record it had, and the sector still goes
            if (!travels) TakeOut(o);
        }

        private void TakeOut(WorldObject o)
        {
            _worldDeltas.Release(o);
            DeregisterInventoryItems(o);
            _map.State.Deregister(o);
        }

        private void RemoveSector(SectorHandle handle)
        {
            Vector2Int sec = handle.Sector;
            foreach (Vector2Int t in handle.Blocked)
            {
                _map.State.Unblock(t);
                _map.State.UnblockTerrain(t);
            }
            _map.State.MarkSectorUnloaded(sec);
            _map.Sectors.Remove(sec);
            _light.Refresh();
            _sunShadows.Drop(sec);
            _map.Ground.Remove(sec); // its 16 KB footstep-surface grid goes with it
            if (handle.Root)
            {
                if (_nocturnal) _nocturnal.ReleaseSector(handle.Root.transform);
                Destroy(handle.Root);
            }

            handle.Terrain?.Dispose();
            using (SectorMarkers.Houses.Auto()) _map.Houses.Remove(handle.Roofs);
            _controllers.Prune();
        }

        // ── its houses and waters ────────────────────────────────────────────────────────────────────────────────

        /// <summary>For the play-throughs: <see cref="HouseView.Describe"/>.</summary>
        internal string DescribeHouses() => _map.Houses != null ? _map.Houses.Describe() : "no world";

        // Not while the map changes: until the player is set down on the new one, the tile is still that of the old.
        private void ShowHousesAndWater()
        {
            if (_map.Houses == null || !_playerCtrl || _transitioning) return;
            using var sample = SectorMarkers.Houses.Auto();
            _map.Houses.Follow(_playerCtrl.Tile, Gameplay.SmoothRoofs, Time.deltaTime);
            _map.Water.Step(_playerObject, _playerCtrl.Tile);
        }
    }
}
