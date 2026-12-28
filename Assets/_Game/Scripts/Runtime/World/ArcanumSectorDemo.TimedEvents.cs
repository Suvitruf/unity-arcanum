using System.Collections.Generic;
using Arcanum.Formats.Objects;
using Arcanum.Formats.World;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // The hour an event is run at (documentation_unity/timed-systems.md, "Events of objects that are away").
    //
    // The engine's events are global: one fires at its hour wherever its object is on the current map.
    // A creature, an item, a chest stay in the object pool for as long as the map is open, whether their
    // sector is in the cache or not; a door's or a piece of scenery's sector is loaded for the event
    // (timeevent_ping 0x45B370, timeevent_recover_handles 0x45B620, sub_443F80). The events of a map
    // that is left are put away with it and all fire in the first ping after the return
    // (timeevent_save_nodes_to_map 0x45C2F0, sub_45C580 0x45C580).
    //
    // A deferred decay or restock that came due while its sector was unloaded is run
    // when its object is back — but as of the hour the engine would have run it at. What the handler
    // starts in its turn (the two days of the things a body held, a restock put off) is counted from
    // that hour and not from the return: a body that lay unseen for four days leaves nothing.
    public sealed partial class ArcanumSectorDemo
    {
        // Mobile objects outlive their sector in retail. Retain the smallest complete ownership
        // tree while its clocks run, using the same release and reattachment path as spell targets.
        private bool HasRunningClock(WorldObject obj)
        {
            if (obj.WaitUntilMs >= 0 || obj.ManaRechargeDebt > 0 || obj.CombatMemory?.WipeAtMs > 0) return true;
            if (!obj.IsDead && obj.Type == ObjectType.Npc && obj.Critter != null)
            {
                var stats = obj.Critter.Stats;
                if (stats.FatigueRecoverySeconds >= 0 || stats.PoisonLevel > 0 || stats.EncumbranceDamageSeconds >= 0
                    || (stats.HpDamage > 0 && !obj.IsFollower && !CombatPcLeader(obj))) return true;
            }
            if (obj.Inventory != null)
                foreach (WorldObject item in obj.Inventory)
                    if (item && HasRunningClock(item)) return true;
            return false;
        }

        private bool KeepForEvent(WorldObject obj)
        {
            if (HasRunningClock(obj)) return true;
            if (_scriptTimeEvents.Pending.Count == 0) return false;
            if (obj.Type == ObjectType.Portal || obj.Type == ObjectType.Scenery) return false;
            return HasScriptCall(obj);
        }

        private bool HasScriptCall(WorldObject obj)
        {
            if (!string.IsNullOrEmpty(obj.Oid))
                for (int i = 0; i < _scriptTimeEvents.Pending.Count; ++i)
                {
                    ScriptTimeEvents.Entry call = _scriptTimeEvents.Pending[i];
                    if (call.ParkedMap == null && (call.TriggererOid == obj.Oid || call.AttacheeOid == obj.Oid)) return true;
                }
            if (obj.Inventory != null)
                foreach (WorldObject item in obj.Inventory)
                    if (item && HasScriptCall(item)) return true;
            return false;
        }

        // A map teardown or a cold load also releases the mobile pool. Retain absolute sector IDs
        // only for owners with active clocks. The object and its inventory still have one save record.
        private readonly Dictionary<string, HashSet<long>> _clockSectors = new Dictionary<string, HashSet<long>>();

        private string LegacyCallMap(ScriptCallRecord call, string currentMap)
        {
            if (call.ParkedMap != null || call.TriggerSector.HasValue || call.AttacheeSector.HasValue) return call.ParkedMap;
            string trigger = SavedMap(call.TriggererOid);
            string attached = SavedMap(call.AttacheeOid);
            if (trigger != null && attached != null && trigger != attached) return null;
            string map = trigger ?? attached;
            return map == currentMap ? null : map;

            string SavedMap(string oid)
            {
                if (string.IsNullOrEmpty(oid) || oid == PlayerOid) return null;
                if (_worldActors.TryGetValue(oid, out WorldActorRecord actor)) return actor.Removed ? null : actor.Map;
                if (_worldProps.TryGetValue(oid, out WorldPropRecord prop)) return prop.Map;
                return _worldItems.Records.TryGetValue(oid, out WorldItemRecord item) && !item.Removed && !item.Carried ? item.Map : null;
            }
        }

        // Early saves only recorded OIDs. Reuse the map's temporary mobile index before it is
        // discarded. A saved relocation or item transfer takes precedence over the original .mob.
        private void RecoverEventLocations(Dictionary<string, Vector2Int> mobiles)
        {
            bool indexedInventory = false;
            long? Locate(string oid)
            {
                if (string.IsNullOrEmpty(oid) || oid == PlayerOid) return null;
                int remaining = _worldItems.Records.Count;
                while (_worldItems.Records.TryGetValue(oid, out WorldItemRecord item))
                {
                    if (remaining-- == 0 || item.Removed || item.Carried || item.Map != _map.Folder) return null;
                    if (string.IsNullOrEmpty(item.ParentOid)) return GlobalSector(item.GlobalX, item.GlobalY);
                    oid = item.ParentOid;
                }
                if (_worldActors.TryGetValue(oid, out WorldActorRecord actor))
                    return !actor.Removed && actor.Map == _map.Folder ? GlobalSector(actor.X, actor.Y) : null;
                if (_worldProps.TryGetValue(oid, out WorldPropRecord prop))
                    return prop.Map == _map.Folder ? GlobalSector(prop.X, prop.Y) : null;
                if (WorldDeltas.SectorFromObjectKey(oid) is long placement) return placement;
                if (!indexedInventory && !mobiles.ContainsKey(oid))
                {
                    // Pre-ownership saves can refer directly to an authored inventory item.
                    // Extend the temporary index only on a miss, without re-reading any files.
                    indexedInventory = true;
                    foreach (var group in _map.Mobiles)
                        foreach (ObjectInstance obj in group.Value)
                            if (obj.IsInInventory && ObjectInstance.OidKey(obj.Oid) is string key)
                                mobiles[key] = group.Key;
                }
                return mobiles.TryGetValue(oid, out Vector2Int sector) ? SectorIdOf(sector * SectorTiles) : null;
            }

            foreach (ScriptTimeEvents.Entry call in _scriptTimeEvents.Pending)
            {
                if (call.ParkedMap != null) continue;
                call.TriggerSector ??= Locate(call.TriggererOid);
                call.AttacheeSector ??= Locate(call.AttacheeOid);
            }

            if (_clockSectors.ContainsKey(_map.Folder)) return;
            var sectors = new HashSet<long>();
            _clockSectors[_map.Folder] = sectors;
            foreach (WorldActorRecord actor in _worldActors.Values)
            {
                if (actor.Removed || actor.Map != _map.Folder || actor.Actor == null) continue;
                FollowerRecord saved = actor.Actor;
                if (actor.WaitUntilMs >= 0 || saved.CombatMemory?.WipeAtMs > 0
                    || (!actor.Dead && (saved.HpDamage > 0 || HasSavedRecovery(saved.Status, saved.FatigueDamage, saved.PoisonLevel))))
                    sectors.Add(GlobalSector(actor.X, actor.Y));
            }
            foreach (WorldItemRecord item in _worldItems.Records.Values)
                if (item.Item?.ManaRechargeDebt > 0 && Locate(item.Oid) is long id) sectors.Add(id);

            var records = _worldDeltas.RecordsFor(_map.Folder);
            if (records == null) return;
            foreach (var pair in records)
            {
                ObjectDelta delta = pair.Value;
                if (delta == null || delta.Removed == true || _worldActors.ContainsKey(pair.Key)) continue;
                // Damaged doors and containers also have HpDamage, but never start a rest clock.
                if (delta.WaitUntilMs >= 0 || delta.CombatMemory?.WipeAtMs > 0 || delta.ManaRechargeDebt > 0
                    || (delta.Dead != true && (HasSavedRecovery(delta.Status, delta.FatigueDamage, delta.PoisonLevel)
                        || (delta.HpDamage > 0 && IsAuthoredNpc(pair.Key)))))
                {
                    if (Locate(pair.Key) is long id) sectors.Add(id);
                }
            }

            bool IsAuthoredNpc(string oid)
            {
                if (!mobiles.TryGetValue(oid, out var sector) || !_map.Mobiles.TryGetValue(sector, out var objects)) return false;
                foreach (ObjectInstance obj in objects)
                    if (obj.Type == ObjectType.Npc && ObjectInstance.OidKey(obj.Oid) == oid) return true;
                return false;
            }
        }

        private static bool HasSavedRecovery(CritterStatusRecord status, int? fatigue, int? poison)
            => fatigue > 0 || poison > 0 || status?.EncumbranceRemaining >= 0 || status?.FatigueRecoveryRemaining >= 0;

        private static long GlobalSector(int x, int y) => SectorBlockList.Id(x / SectorTiles, y / SectorTiles);

        // scanned: a save has just gone through the world (ScanForSave) and knows which objects keep no time.
        private void RememberClockSectors(bool scanned = false)
        {
            if (!_clockSectors.TryGetValue(_map.Folder, out var sectors))
                _clockSectors[_map.Folder] = sectors = new HashSet<long>();
            sectors.Clear();
            foreach (Vector2Int sector in _map.EventLoads)
                sectors.Add(SectorIdOf(sector * SectorTiles));
            IReadOnlyList<WorldObject> objects = _map.State.Objects;
            for (int i = 0; i < objects.Count; i++)
            {
                if (scanned && i < _scanned && _scan[i].IsTimeless) continue;
                WorldObject obj = objects[i];
                if (obj && HasRunningClock(obj) && !TravelsWithParty(obj)) sectors.Add(OwnerSector(obj));
            }

            foreach (ScriptTimeEvents.Entry call in _scriptTimeEvents.Pending)
            {
                if (call.ParkedMap != null) continue;
                call.TriggerSector = ScriptSector(call.TriggererOid) ?? call.TriggerSector;
                call.AttacheeSector = ScriptSector(call.AttacheeOid) ?? call.AttacheeSector;
            }
        }

        private long OwnerSector(WorldObject obj)
        {
            if (obj.Type == ObjectType.Npc && !string.IsNullOrEmpty(obj.Oid) && _worldActors.ContainsKey(obj.Oid))
                return SectorIdOf(LiveTileOf(obj));
            return SectorIdOf(_worldDeltas.AuthoredTile(obj) ?? obj.Tile);
        }

        private long? ScriptSector(string oid)
        {
            WorldObject obj = ResolveScriptOid(oid, out _);
            if (!obj || obj == _playerObject) return null;
            while (!string.IsNullOrEmpty(obj.ParentOid))
            {
                WorldObject parent = FindSpellObject(obj.ParentOid);
                if (!parent || parent == obj) break;
                obj = parent;
            }
            return OwnerSector(obj);
        }

        private Vector2Int EventSector(long id) => new Vector2Int((int)(id & 0x3FFFFFF) - _map.Centre.x, (int)(id >> 26) - _map.Centre.y);

        private void RequestEventSector(Vector2Int sector)
        {
            if (!_map.State.IsSectorLoaded(sector) && !_map.FailedSectors.Contains(sector)) _map.EventLoads.Add(sector);
        }

        private void RestoreClockSectors()
        {
            if (!_clockSectors.TryGetValue(_map.Folder, out var sectors)) return;
            foreach (long id in sectors) RequestEventSector(EventSector(id));
        }

        private Vector2Int? NextEventSector()
        {
            foreach (Vector2Int sector in _map.EventLoads) return sector;
            return null;
        }

        // Discover the whole due batch before dispatch. StreamLoop publishes one sector at a time,
        // but the first missing participant must not hide requests from the rest of the batch.
        private void RequestDueScriptSectors(long nowMs)
        {
            var pending = _scriptTimeEvents.Pending;
            for (int i = 0; i < pending.Count && pending[i].FireAtMs <= nowMs; ++i)
            {
                ScriptTimeEvents.Entry call = pending[i];
                if (call.ParkedMap != null) continue;
                ResolveScriptOid(call.TriggererOid, out bool triggerMissing);
                ResolveScriptOid(call.AttacheeOid, out bool attacheeMissing);
                if (!triggerMissing && !attacheeMissing) continue;

                // Do not keep reloading one participant while the other cannot be located.
                if ((triggerMissing && CannotLoadParticipant(call.TriggerSector))
                    || (attacheeMissing && CannotLoadParticipant(call.AttacheeSector))) continue;
                if (triggerMissing) RequestEventSector(EventSector(call.TriggerSector.Value));
                if (attacheeMissing) RequestEventSector(EventSector(call.AttacheeSector.Value));
            }
        }

        private bool CannotLoadParticipant(long? id) => !id.HasValue || _map.FailedSectors.Contains(EventSector(id.Value));

        private bool ParticipantSectorReady(long? id) => id.HasValue && _map.State.IsSectorLoaded(EventSector(id.Value));

        private const long ArrivalUnknown = long.MaxValue; // a save from before the arrival was recorded

        // The game hour the party came onto the current map: no event of this map fires before it.
        private long _mapEnteredAtMs;

        // The hour of the event being run (-1: none is — the clock itself).
        private long _firingAtMs = -1;

        /// <summary>The clock as an event's handler sees it: the hour the event fires at while one is
        /// being run, the game clock otherwise. Everything a handler schedules is counted from here
        /// (<c>timeevent_add_delay</c>).</summary>
        private long EventNowMs => _firingAtMs >= 0 ? _firingAtMs : _timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L;

        /// <summary>The hour the engine runs an event at that was due at <paramref name="dueMs"/>: its
        /// own hour, or the arrival on this map when it was already overdue then.</summary>
        private long FiredAt(long dueMs, long nowMs) => System.Math.Min(nowMs, System.Math.Max(dueMs, MapArrival(nowMs)));

        /// <summary>Whether an event due at <paramref name="dueMs"/> came due on this map — while the
        /// party was on it, and so at an hour of its own rather than in the burst of the arrival.</summary>
        private bool CameDueOnThisMap(long dueMs, long nowMs) => dueMs > MapArrival(nowMs);

        // A save from before the arrival was kept does not say when the party came here: the load is
        // taken for it, so that nothing of such a save is deemed to have run out longer ago than the
        // game it was made by would have had it. Settled on the first beat of the simulation.
        private long MapArrival(long nowMs)
        {
            if (_mapEnteredAtMs == ArrivalUnknown) _mapEnteredAtMs = nowMs;
            return _mapEnteredAtMs;
        }

        /// <summary>Whether an object is still being put together: its sector's objects come in over
        /// several frames, and what it holds only after the last of them. An event that is run on it
        /// before that would find a body without its things.</summary>
        private bool IsArriving(WorldObject obj) => _map.Arriving != null && _map.Arriving.Objects.Contains(obj);

        // Everything known of the map before goes with it.
        private void EnterMap(string folder, Vector2Int centre)
        {
            LoadedMap before = _map;
            _map = MakeMap(folder, centre);
            if (string.Equals(folder, before.Folder, System.StringComparison.OrdinalIgnoreCase))
                _map.HeardSector = before.HeardSector; // a jump within the map is not heard
            else if (_timeOfDay) _mapEnteredAtMs = _timeOfDay.Calendar.TotalMs;
        }

        private LoadedMap MakeMap(string folder, Vector2Int centre)
        {
            var state = new WorldState { PixelsPerUnit = PixelsPerUnit, StatAdjustment = EnvironmentStatAdjustment, Shapes = _art.Shapes };
            // Positions in the save are global tiles, those of the scene count from the centre.
            _worldDeltas.RenderOrigin = new Vector2Int(centre.x * SectorTiles, centre.y * SectorTiles);
            return new LoadedMap(folder, state)
            {
                Centre = centre,
                SectorsWide = ReadSectorsWide(folder),
                Houses = new HouseView(state, IsOutdoors, _texts.Read("art/roof/roofshade.mes")),
                Water = new ShallowWater(state, tile => (TileFlagsAt(tile) & Formats.Tiles.TileFlags.Sinkable) != 0),
            };
        }

        private void RestoreMapArrival(Saves.WorldSaveData session)
            => _mapEnteredAtMs = session != null && session.MapEnteredAtMs >= 0 ? session.MapEnteredAtMs : ArrivalUnknown;

        private long MapArrivalForSave() => MapArrival(_timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L);
    }
}
