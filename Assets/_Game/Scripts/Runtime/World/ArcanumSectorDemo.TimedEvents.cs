using System.Collections.Generic;
using Arcanum.Formats.Objects;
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
        private readonly HashSet<Vector2Int> _eventLoads = new HashSet<Vector2Int>();

        private void RememberClockSectors()
        {
            if (!_clockSectors.TryGetValue(_mapFolder, out var sectors))
                _clockSectors[_mapFolder] = sectors = new HashSet<long>();
            sectors.Clear();
            foreach (Vector2Int sector in _eventLoads)
                sectors.Add(SectorIdOf(sector * SectorTiles));
            foreach (WorldObject obj in _worldState.Objects)
                if (obj && HasRunningClock(obj) && !TravelsWithParty(obj))
                    sectors.Add(OwnerSector(obj));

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

        private Vector2Int EventSector(long id) => new Vector2Int((int)(id & 0x3FFFFFF) - _centerCx, (int)(id >> 26) - _centerCy);

        private void RequestEventSector(Vector2Int sector)
        {
            if (!_worldState.IsSectorLoaded(sector) && !_failedSectors.Contains(sector)) _eventLoads.Add(sector);
        }

        private void RestoreClockSectors()
        {
            if (!_clockSectors.TryGetValue(_mapFolder, out var sectors)) return;
            foreach (long id in sectors) RequestEventSector(EventSector(id));
        }

        private Vector2Int? NextEventSector()
        {
            foreach (Vector2Int sector in _eventLoads) return sector;
            return null;
        }

        private bool AwaitScriptSector(long? id)
        {
            if (!id.HasValue) return true; // legacy save without a location
            Vector2Int sector = EventSector(id.Value);
            if (_worldState.IsSectorLoaded(sector)) return false;
            RequestEventSector(sector);
            return true;
        }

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
        private bool IsArriving(WorldObject obj) => _loadingHandle != null && _loadingHandle.Objects.Contains(obj);

        private void EnterMap(string folder)
        {
            if (!string.Equals(folder, _mapFolder, System.StringComparison.OrdinalIgnoreCase) && _timeOfDay)
                _mapEnteredAtMs = _timeOfDay.Calendar.TotalMs;
            _mapFolder = folder;
        }

        private void RestoreMapArrival(Saves.WorldSaveData session)
            => _mapEnteredAtMs = session != null && session.MapEnteredAtMs >= 0 ? session.MapEnteredAtMs : ArrivalUnknown;

        private long MapArrivalForSave() => MapArrival(_timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L);
    }
}
