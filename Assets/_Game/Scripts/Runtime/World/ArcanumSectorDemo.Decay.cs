using System.Collections.Generic;
using Arcanum.Formats.Objects;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // A dead body does not lie for ever (critter.c 0x45EB50-0x45EC80): a game day after the death it is
    // taken away, and what it held is left on its tile — where each thing then has two days of its own.
    // The pool of blood it died in goes after two days. Only deaths that happen in the game start the
    // clock: a body the map was made with stays.
    public sealed partial class ArcanumSectorDemo
    {
        private const uint NoDecay = 0x40;            // OCF2_NO_DECAY (critter flags 2)
        private const uint ItemSummoned = 0x4000;     // OSF_SUMMONED
        private const int ItemNoDisplay = 0x10;       // OIF_NO_DISPLAY
        private const long BodyDecayMs = 86400000;    // critter.c:1580, retail 0x45EC3A
        private const long ObjectDecayMs = 172800000; // … anything that is not a critter, 0x45EC46
        internal const int PoolOfBloodPrototype = 4048; // BP_POOL_OF_BLOOD 4028

        // magictech.c:6684. Loose possessions survive the summoned body's delayed dismissal.
        private void OnCritterLifeChange(WorldObject body, Character.MaintainedSpell current)
        {
            if ((body.SpellFlags & ItemSummoned) != 0 && !IsChangingMap) DropAllOf(body);
            Character.Casting.Maintenance?.InterruptForObjectChange(body, current);
        }

        private readonly List<WorldObject> _decaying = new List<WorldObject>();

        /// <summary><c>critter_decay_timeevent_schedule</c> (critter.c:1562): a game day for a critter,
        /// two for anything else.</summary>
        private void ScheduleDecay(WorldObject obj)
        {
            if (!obj || !_timeOfDay) return;
            obj.DecayAtMs = EventNowMs + (IsCritter(obj) ? BodyDecayMs : ObjectDecayMs);
            TrackDecay(obj);
        }

        private void TrackDecay(WorldObject obj)
        {
            if (obj && obj.DecayAtMs > 0 && !_decaying.Contains(obj)) _decaying.Add(obj);
        }

        private void ProcessDecay()
        {
            if (!_timeOfDay) return;
            MapArrival(_timeOfDay.Calendar.TotalMs);
            ProcessDecay(_timeOfDay.Calendar.TotalMs);
        }

        /// <summary>Takes away what is due. What came due while its sector or its map was away is
        /// tracked again when the object is materialized and goes then — as of the hour the engine
        /// took it at (<see cref="FiredAt"/>), so that the two days of what a body held are counted
        /// from there, and things whose own two days are over as well go in the same breath.</summary>
        public void ProcessDecay(long gameMs)
        {
            bool caughtUp = false;
            for (int i = _decaying.Count - 1; i >= 0; i--)
            {
                WorldObject obj = _decaying[i];
                if (obj && (obj.DecayAtMs > gameMs || IsArriving(obj))) continue;
                _decaying.RemoveAt(i);
                if (!obj || obj.DecayAtMs <= 0 || (obj.ObjectFlags & 1u) != 0) continue;
                long before = _firingAtMs;
                _firingAtMs = FiredAt(obj.DecayAtMs, gameMs);
                caughtUp |= _firingAtMs < gameMs;
                obj.DecayAtMs = 0;
                try
                {
                    Decay(obj);
                }
                finally { _firingAtMs = before; }
            }

            if (caughtUp) ProcessSpilledItemDecay(gameMs);
        }

        // critter_decay_timeevent_process (critter.c:1533, retail 0x45EB50): a critter must be dead — one
        // that was raised meanwhile is left alone, for good; its inventory is emptied onto its tile; then
        // the object is destroyed, which its SAP_DESTROY script may still refuse.
        private void Decay(WorldObject obj)
        {
            if (IsCritter(obj))
            {
                if (!obj.IsDead || obj == _playerObject) return;
                DropAllOf(obj);
            }

            NotifyObjectConsumed(obj);
        }

        // sub_463860(obj, true) (item.c:1867): from the last item to the first, each is taken out — its
        // WIELD_OFF and REMOVE_ITEM scripts run — and laid on the body's tile, into a junk pile once there
        // are two (which also starts its own two days). Everything goes: worn things, coins, what cannot
        // be dropped by hand. Only what was summoned or is never shown is destroyed.
        private void DropAllOf(WorldObject body)
        {
            if (body.Critter != null && body.Critter.Gold > 0) EnsureGoldPurse(body.Critter); // the coins as a pile
            if (body.Inventory == null) return;
            Vector2Int tile = LiveTileOf(body);
            var contents = new List<WorldObject>(body.Inventory);
            for (int i = contents.Count - 1; i >= 0; i--)
            {
                WorldObject item = contents[i];
                if (!item || !body.Inventory.Contains(item)) continue;
                bool hidden = (item.SpellFlags & ItemSummoned) != 0 || (item.ItemFlags & ItemNoDisplay) != 0;
                InventoryOperations.Remove(item, body);
                if (!item || (item.ObjectFlags & 1u) != 0 || item.ParentOid != body.Oid) continue;
                item.ParentOid = null;
                item.IsGoldPurse = false;
                if (hidden) NotifyObjectConsumed(item);
                else ScatterBrokenContainerItem(item, tile);
            }
        }

        /// <summary>A body and its tile, for the console and probes: whether it is dead, the game hours
        /// until it is taken away, what it holds, and what lies on its tile. <paramref name="action"/>:
        /// "kill" kills it as a blow of the player's would, "due" makes its decay fall due now.</summary>
        public string DescribeBody(WorldObject body, string action = "")
        {
            if (!body) return "gone";
            long now = _timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L;
            if (action == "kill") KillCritter(body);
            Vector2Int tile = LiveTileOf(body);
            if (action == "due" && body.DecayAtMs > 0)
            {
                body.DecayAtMs = now;
                ProcessDecay(now);
            }

            string ground = DescribeGround(tile);
            if (!body || (body.ObjectFlags & 1u) != 0) return $"gone tile={tile.x},{tile.y} ground=[{ground}]";
            string wait = body.DecayAtMs <= 0 ? "none"
                : ((body.DecayAtMs - now) / (double)GameCalendar.MsPerHour).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + "h";
            Vector2Int global = tile + _worldDeltas.RenderOrigin;
            return $"dead={body.IsDead} decay={wait} items={body.Inventory?.Count ?? 0} tile={tile.x},{tile.y} global={global.x},{global.y} ground=[{ground}]";
        }

        /// <summary><see cref="DescribeGround"/> of a tile named as the map names it — the name that
        /// stays good when the world is put together again around another place — with whether its
        /// sector is loaded: <c>loaded=True ground=[…]</c>.</summary>
        public string DescribeGroundAt(int globalX, int globalY)
        {
            if (_worldState == null) return "no world";
            Vector2Int tile = new Vector2Int(globalX, globalY) - _worldDeltas.RenderOrigin;
            return $"loaded={_worldState.IsSectorLoaded(WorldState.SectorOf(tile.x, tile.y))} ground=[{DescribeGround(tile)}]";
        }

        /// <summary>What lies on a tile besides the living: items, containers with the number of things
        /// in them, scenery made at run time.</summary>
        public string DescribeGround(Vector2Int tile)
        {
            List<WorldObject> here = _worldState?.ObjectsAt(tile);
            var text = new System.Text.StringBuilder();
            if (here == null) return "";
            foreach (WorldObject obj in here)
            {
                if (!obj || (obj.ObjectFlags & 1u) != 0 || IsCritter(obj)) continue;
                if (text.Length > 0) text.Append("; ");
                text.Append(obj.Type == ObjectType.Container ? $"{obj.DisplayName ?? "container"} x{obj.Inventory?.Count ?? 0}"
                    : obj.PrototypeNumber == PoolOfBloodPrototype ? "pool of blood"
                    : obj.DisplayName ?? obj.Type.ToString());
                if (obj.DecayAtMs > 0 || obj.ItemDecayAtMs > 0)
                    text.Append(" +").Append(HoursLeft(System.Math.Max(obj.DecayAtMs, obj.ItemDecayAtMs), "0.#")).Append('h');
                if (obj.PrototypeNumber != JunkPilePrototype || obj.Inventory == null) continue;
                // What a pile holds has its own two days: {41.985h 41.985h}; "-" for a thing that has none.
                text.Append(" {");
                for (int i = 0; i < obj.Inventory.Count; i++)
                {
                    WorldObject item = obj.Inventory[i];
                    if (i > 0) text.Append(' ');
                    text.Append(item && item.ItemDecayAtMs > 0 ? HoursLeft(item.ItemDecayAtMs, "0.###") + "h" : "-");
                }

                text.Append('}');
            }

            return text.ToString();
        }

        private string HoursLeft(long atMs, string format)
            => ((atMs - (_timeOfDay ? _timeOfDay.Calendar.TotalMs : 0L)) / (double)GameCalendar.MsPerHour)
                .ToString(format, System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The death of a critter starts its day (critter.c:746), unless it is flagged never
        /// to decay.</summary>
        private void StartBodyDecay(WorldObject body)
        {
            if (body && (body.CritterFlags2 & NoDecay) == 0) ScheduleDecay(body);
        }

        /// <summary><c>sub_432D90</c> (anim.c:12970): once the body has fallen, a pool of blood is laid
        /// under it — not under the undead, machines, elementals or one turned to stone, and not on a
        /// tile that cannot be walked on — and goes after two days.</summary>
        private void LayPoolOfBlood(WorldObject body)
        {
            const int Undead = 0x4, Mechanical = 0x20000000;
            const uint Elemental = 0x400, Stoned = 0x10000;
            if (!body || !body.IsDead || _worldState == null) return;
            if ((body.CritterFlags & (Undead | Mechanical)) != 0 || (body.CritterFlags2 & Elemental) != 0
                || (body.SpellFlags & Stoned) != 0) return;
            Vector2Int tile = LiveTileOf(body);
            if (!_worldState.IsWalkable(tile.x, tile.y)) return;
            WorldObject pool = SpawnSpellObject(PoolOfBloodPrototype, tile);
            if (!pool) return;
            ShowPoolOfBlood(pool, AnimateScenery);
            _permanentSpellObjects.Add(pool);
            ScheduleDecay(pool);
        }

        // AG_ANIMATE (0x432D90, 0x42CC80) runs once. Keep the settled frame in the object
        // so even a save made during the spread restores a still pool.
        private void ShowPoolOfBlood(WorldObject pool, bool animate)
        {
            if (!pool.View || _art == null) return;
            string path = ResolveObjectArt(pool.ArtId);
            int last = _art.FrameCount(path) - 1;
            if (last < 1 || last > ArtFrameMask) return;
            uint settled = (pool.ArtId & ~((uint)ArtFrameMask << ArtFrameShift)) | ((uint)last << ArtFrameShift);
            if (!animate)
            {
                pool.SetArt(settled);
                return;
            }

            pool.ArtId = settled;
            (Sprite[] frames, float fps) = GetCritterAnimation(path, 0);
            var animator = pool.gameObject.AddComponent<SpriteFrameAnimator>();
            animator.PlayOnce(frames, fps, null, () => Destroy(animator), holdLast: true);
        }

        /// <summary>A body raised from the dead is not taken away, and the pool it lay in goes with the
        /// raising (combat.c:2160, <c>combat_remove_blood_splotch</c> 0x4B5E90).</summary>
        private void CancelBodyDecay(WorldObject body)
        {
            if (!body) return;
            body.DecayAtMs = 0;
            _decaying.Remove(body);
            List<WorldObject> here = _worldState?.ObjectsAt(LiveTileOf(body));
            if (here == null) return;
            foreach (WorldObject obj in new List<WorldObject>(here))
            {
                if (!obj || obj.Type != ObjectType.Scenery || obj.PrototypeNumber != PoolOfBloodPrototype) continue;
                obj.DecayAtMs = 0;
                _decaying.Remove(obj);
                NotifyObjectConsumed(obj);
                break;
            }
        }
    }
}
