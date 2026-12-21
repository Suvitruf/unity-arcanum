using System.Collections.Generic;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The pending delayed-script-call queue — our slice of the engine's time-event system
    /// (timeevent.c, <c>TIMEEVENT_TYPE_SCRIPT</c> on the GAME clock). <c>SAT_CALL_SCRIPT_IN/_AT</c>
    /// enqueue; the world pumps due entries against <see cref="GameCalendar.TotalMs"/> (which freezes in
    /// turn-based combat, so pending calls freeze with it — engine <c>timeevent_ping</c> skips the game
    /// clock while <c>combat_tb</c> is active). Object references are stored as OIDs, the analog of the
    /// engine's saved <c>ObjectID</c> snapshots (<c>Ryan</c>), and resolved at FIRE time: unavailable objects can retry.
    /// Destruction cancels calls, and calls left on another map wait until the party returns.
    /// Persisted whole in the save, like <c>timeevent_save</c>.
    /// </summary>
    public sealed class ScriptTimeEvents
    {
        public sealed class Entry
        {
            public long FireAtMs;       // absolute game time (GameCalendar.TotalMs)
            public int ScriptNum;
            public int Line;
            public string TriggererOid; // null = scheduled with no object (fires with null)
            public string AttacheeOid;
            public string ParkedMap;
            public long? TriggerSector, AttacheeSector;
            internal long Order;
        }

        private readonly List<Entry> _pending = new List<Entry>();
        private readonly List<Entry> _due = new List<Entry>();     // Pump's snapshot, kept between pumps
        private bool _isPumping;
        private long _order;

        public IReadOnlyList<Entry> Pending => _pending;

        /// <summary>Insert sorted by fire time (engine <c>timeevent_add_base_at_func</c> keeps the list
        /// ordered; equal times fire newest first, retail 0x45B959).</summary>
        public Entry Schedule(long fireAtMs, int scriptNum, int line, string triggererOid, string attacheeOid)
        {
            Entry entry = new Entry
            {
                Order = ++_order,
                FireAtMs = fireAtMs,
                ScriptNum = scriptNum,
                Line = line,
                TriggererOid = triggererOid,
                AttacheeOid = attacheeOid,
            };
            Insert(entry);
            return entry;
        }

        private void Insert(Entry e)
        {
            int i = _pending.Count;
            while (i > 0)
            {
                Entry prev = _pending[i - 1];
                if (prev.FireAtMs < e.FireAtMs || (prev.FireAtMs == e.FireAtMs && prev.Order > e.Order)) break;
                i--;
            }
            _pending.Insert(i, e);
        }

        /// <summary>Cancel the FIRST pending entry matching (script num, attachee) — engine
        /// <c>SAT_REMOVE_SCRIPT_CALL</c> → <c>timeevent_clear_one_ex</c> removes one node only.</summary>
        public bool RemoveFirst(int scriptNum, string attacheeOid)
        {
            for (int i = 0; i < _pending.Count; i++)
            {
                Entry e = _pending[i];
                if (e.ParkedMap == null && e.ScriptNum == scriptNum && e.AttacheeOid == attacheeOid)
                {
                    _pending.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        public void RemoveObject(string oid)
        {
            if (string.IsNullOrEmpty(oid)) return;
            for (int i = _pending.Count - 1; i >= 0; --i)
                if (_pending[i].AttacheeOid == oid || _pending[i].TriggererOid == oid)
                    _pending.RemoveAt(i);
        }

        // sub_45C500 requires BOTH object handles to travel. A missing slot stays on the source map.
        public void ChangeMap(string from, string to, System.Func<string, bool> travels)
        {
            if (string.Equals(from, to, System.StringComparison.OrdinalIgnoreCase)) return;
            foreach (Entry e in _pending)
            {
                if (e.ParkedMap != null)
                {
                    if (string.Equals(e.ParkedMap, to, System.StringComparison.OrdinalIgnoreCase)) e.ParkedMap = null;
                }
                else if (string.IsNullOrEmpty(e.TriggererOid) || string.IsNullOrEmpty(e.AttacheeOid)
                    || !travels(e.TriggererOid) || !travels(e.AttacheeOid)) e.ParkedMap = from;
            }
        }

        /// <summary>
        /// Fire everything due at <paramref name="nowMs"/>. <paramref name="execute"/> returns true when the
        /// entry ran (or must be dropped); false = its objects aren't materialized yet — keep it queued and
        /// retry on a later pump. Entries scheduled DURING execution are collected next pump (they land
        /// sorted; a same-tick self-reschedule can't loop this pump).
        /// </summary>
        public void Pump(long nowMs, System.Func<Entry, bool> execute)
        {
            if (_pending.Count == 0 || execute == null || _pending[0].FireAtMs > nowMs) return;

            // Snapshot the due prefix first — execution may schedule new entries into _pending. The
            // pump runs many times a second, and an entry whose object is not in the world stays due:
            // the snapshot is taken into a list kept for it.
            if (_isPumping) return;
            _isPumping = true;
            try
            {
                _due.Clear();
                for (int i = 0; i < _pending.Count && _pending[i].FireAtMs <= nowMs; i++)
                {
                    if (_pending[i].ParkedMap == null) _due.Add(_pending[i]);
                }

                foreach (Entry e in _due)
                {
                    if (!_pending.Remove(e)) continue; // an executed script cancelled it (RemoveScriptCall)
                    if (!execute(e)) Insert(e); // unresolvable — back in its place (still due), retried next pump
                }
            }
            finally
            {
                _due.Clear();
                _isPumping = false;
            }
        }

        /// <summary>Replace the queue from a save (see the persistence records in WorldSaveData).</summary>
        public void Restore(IEnumerable<Entry> entries)
        {
            _pending.Clear();
            if (entries == null) return;
            // The save is already in firing order. Preserve ties even when the input needs sorting.
            _order = 0;
            long savedOrder = 0;
            foreach (Entry e in entries)
            {
                if (e == null) continue;
                e.Order = --savedOrder;
                Insert(e);
            }
        }
    }
}
