using System.Collections.Generic;
using System.Threading.Tasks;
using Arcanum.Formats.Objects;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private const int ScanChunk = 48;

        private enum HeldItems : byte { Look, None, Current }

        /// <summary>What a save has to do about one object of the world. The default asks for everything.</summary>
        private struct ScannedObject
        {
            public bool IsUntouched;  // it is as the map data made it and nothing is stored for it
            public bool IsTimeless;   // no clock of its own runs, nor one of anything in it
            public HeldItems Held;    // Current: every item in it is as placed or as the store has it, and the store has them at the place below
            public bool HasPlaced, HasStored;
            public bool Carried;
            public string Map;
            public Vector2Int Tile;
        }

        private ScannedObject[] _scan = System.Array.Empty<ScannedObject>();
        private int _scanned;

        /// <summary>
        /// Finds what has changed since the last save. Thousands of walls and pieces of scenery and hundreds
        /// of items have not, and a minute later reading them comes down to waiting for memory, so several
        /// threads look at them at once. They only read, and the main thread waits for them: the save is
        /// still the state of one moment.
        /// </summary>
        private void ScanForSave(IReadOnlyList<WorldObject> objects)
        {
            _scanned = 0;
            if (_creation.IsOn) return;
            if (_scan.Length < objects.Count) _scan = new ScannedObject[objects.Count + objects.Count / 4];
            int chunks = (objects.Count + ScanChunk - 1) / ScanChunk;
#if UNITY_WEBGL && !UNITY_EDITOR
            for (int chunk = 0; chunk < chunks; chunk++) ScanObjects(objects, chunk);
#else
            Parallel.For(0, chunks, chunk => ScanObjects(objects, chunk));
#endif
            _scanned = objects.Count;
        }

        private void ScanObjects(IReadOnlyList<WorldObject> objects, int chunk)
        {
            int end = Mathf.Min(objects.Count, (chunk + 1) * ScanChunk);
            for (int i = chunk * ScanChunk; i < end; i++) _scan[i] = ScanObject(objects[i]);
        }

        // Runs on worker threads: plain fields and dictionaries only, nothing of Unity's and nothing written.
        private ScannedObject ScanObject(WorldObject obj)
        {
            var seen = new ScannedObject();
            if (ReferenceEquals(obj, null)) return seen;
            bool isEmpty = obj.Inventory == null || obj.Inventory.Count == 0;
            seen.IsUntouched = _worldDeltas.IsUnchanged(obj)
                && (!Interaction.IsItemType(obj.Type) || IsAsPlaced(obj, obj.ParentOid, obj.Tile + _worldDeltas.RenderOrigin));
            seen.IsTimeless = isEmpty && obj.Type != ObjectType.Npc && obj.WaitUntilMs < 0 && obj.ManaRechargeDebt <= 0 && obj.CombatMemory == null;
            if (isEmpty) seen.Held = HeldItems.None;
            else if (!string.IsNullOrEmpty(obj.Oid)) ScanHeldItems(obj, ref seen);
            return seen;
        }

        private void ScanHeldItems(WorldObject holder, ref ScannedObject seen)
        {
            for (int i = 0; i < holder.Inventory.Count; i++)
            {
                WorldObject item = holder.Inventory[i];
                if (ReferenceEquals(item, null) || item.ParentOid != holder.Oid || item.Inventory?.Count > 0
                    || !(_worldDeltas.IsUnchanged(item) || !_worldDeltas.HasBaseline(item.Oid))
                    || !ReferenceEquals(_map.State.ByOid(item.Oid), item)) return;
                if (item.Placement != null)
                {
                    if (!WorldItemStore.IsAsPlaced(item, _map.Folder, holder.Oid, default)) return;
                    seen.HasPlaced = true;
                    continue;
                }

                if (!_worldItems.IsCurrent(item, out WorldItemRecord record) || record.ParentOid != holder.Oid) return;
                var tile = new Vector2Int(record.GlobalX, record.GlobalY);
                if (!seen.HasStored)
                {
                    seen.HasStored = true;
                    seen.Carried = record.Carried;
                    seen.Map = record.Map;
                    seen.Tile = tile;
                }
                else if (record.Carried != seen.Carried || record.Map != seen.Map || tile != seen.Tile) return;
            }

            seen.Held = HeldItems.Current;
        }

        private void FlushWorld(IReadOnlyList<WorldObject> objects)
        {
            ScanForSave(objects);
            foreach (KeyValuePair<string, WorldPropRecord> prop in _worldProps)
                if (_map.State.ByOid(prop.Key) is WorldObject body && body) PlaceProp(prop.Value, body);
            for (int i = 0; i < objects.Count; i++)
            {
                ScannedObject seen = i < _scanned ? _scan[i] : default;
                if (seen.IsUntouched && seen.Held == HeldItems.None) continue;
                WorldObject obj = objects[i];
                if (!obj) continue;
                if (!seen.IsUntouched) FlushAlone(obj, null);
                if (seen.Held == HeldItems.None || (seen.Held == HeldItems.Current && IsHeldWhereSaved(obj, seen))) continue;
                FlushHeldItems(obj);
            }
        }

        /// <summary>One of the frames before a timed save: a part of the world is brought up to date in the
        /// stores, as when its sector unloads. In a city just entered the save itself would otherwise make
        /// the first record of every item of every shop at once. It goes through everything again and
        /// replaces whatever has changed since.</summary>
        private void PrepareWorldForSave(int frame, int frames)
        {
            if (_map.State == null || !_playerObject || _creation.IsOn) return;
            IReadOnlyList<WorldObject> objects = _map.State.Objects;
            int end = objects.Count * (frame + 1) / frames;
            for (int i = objects.Count * frame / frames; i < end; i++) FlushWithInventory(objects[i]);
        }

        // Where a holder stands is Unity's to say, so this half of the comparison is the main thread's.
        private bool IsHeldWhereSaved(WorldObject holder, in ScannedObject seen)
        {
            bool carried = CarriesForParty(holder);
            if (seen.HasPlaced && (carried || !ComesWithMap(holder.Oid))) return false;
            return !seen.HasStored || (carried == seen.Carried && seen.Map == (carried ? null : _map.Folder)
                && seen.Tile == LiveTileOf(holder) + _worldDeltas.RenderOrigin);
        }
    }
}
