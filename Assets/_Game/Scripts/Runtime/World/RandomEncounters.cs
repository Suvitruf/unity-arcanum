using System;
using System.Collections.Generic;
using Arcanum.Formats;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Saves;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What the meetings on the way need of the world: where the party is, and the creatures made.</summary>
    public interface IEncounterWorld
    {
        /// <summary>Null until the party stands in the world.</summary>
        WorldObject Player { get; }
        Vector2Int PlayerTile { get; }
        Vector2Int PlayerGlobalTile { get; }
        TimeOfDay Clock { get; }

        /// <summary>The party stands, and no change of map is on or asked for.</summary>
        bool IsPartyPutDown { get; }

        /// <summary>The map the party is on is the land between the places, the first of <c>rules/MapList.mes</c>.</summary>
        bool IsOnOverland { get; }

        /// <summary>The place that the party is in, 0 on the way between them.</summary>
        int CurrentAreaId();

        int TownMapAt(Vector2Int globalTile);
        Vector2Int GlobalToRenderTile(Vector2Int global);
        bool IsSectorLoaded(Vector2Int tile);

        /// <summary>The tile's own blocking (<c>tile_is_blocking</c>, retail 0x4D7110): the block bit of the sector, a facade,
        /// blocking ground. A tree or a rock on it does not count.</summary>
        bool IsTerrainBlocked(Vector2Int tile);

        /// <summary>A creature is on the tile, a dead one too.</summary>
        bool IsCreatureAt(Vector2Int tile, bool ignoreParty);

        /// <summary>How the player walks, as if no creature were in the way.</summary>
        /// <param name="isPreview">The way is only looked at: no script of a door runs.</param>
        ActorTraversal WalkOfPlayer(bool isPreview);

        /// <param name="createdAt">The tile it was meant for, which becomes its home.</param>
        /// <param name="partyAt">Where the party was then. By that distance it thinks for the first time.</param>
        WorldObject SpawnCreature(int proto, Vector2Int tile, Vector2Int createdAt, Vector2Int partyAt);

        void SetRotation(WorldObject creature, int rotation);
        bool RestMenuOpen { get; }
        void CloseRestMenu();

        /// <summary>Closes the map of the world or of a town. False when none was open.</summary>
        bool CloseMaps();
    }

    /// <summary>The meetings on the way (<c>wmap_rnd.c</c>): when the next check is due, whether somebody is met and who, and
    /// where they stand. The tables and the roll itself are <see cref="WmapRndData"/> and <see cref="WmapRndCheck"/>. Lives as
    /// long as a session.</summary>
    public sealed class RandomEncounters
    {
        private const int Directions = 8;
        private const int NoDirection = 8; // the ninth draw: the tile of the party itself

        // Where the party was when the monsters were rolled for on a journey, and the free tiles on the way out of there. The
        // original makes them before the party is moved (wmap_rnd_encounter_spawn before teleport_do), here the place has to
        // be loaded first. In global tiles.
        private sealed class Departure
        {
            public Vector2Int Party;
            public readonly List<Vector2Int>[] Paths = new List<Vector2Int>[Directions + 1];
        }

        private readonly IEncounterWorld _world;
        private readonly DatVirtualFileSystem _vfs;
        private readonly GameTexts _texts;
        private readonly GameTables _tables;
        private readonly GameState _state;
        private readonly WorldTravel _travel;
        private readonly Lazy<TerrainGrid> _terrain;
        private readonly Dictionary<int, int> _triggerCounts = new Dictionary<int, int>(); // how often each entry was met
        private WmapRndData _data;    // null: there are no meetings, the file is missing or malformed
        private long _nextFireMs = -1; // of the game clock; -1 until the first check is set
        private bool _isCheckForced;

        // Who was met and is not there yet: they come when their place is loaded.
        private WmapRndEncounter _pending;
        private Vector2Int _pendingAt; // the global tile it was rolled for
        private Departure _pendingDeparture;

        public RandomEncounters(IEncounterWorld world, DatVirtualFileSystem vfs, GameTexts texts, GameTables tables, GameState state,
            WorldTravel travel)
        {
            _world = world;
            _vfs = vfs;
            _texts = texts;
            _tables = tables;
            _state = state;
            _travel = travel;
            _terrain = new Lazy<TerrainGrid>(ReadTerrain);
        }

        /// <summary>The country around each sector of the land between the places. Null when the install has none.</summary>
        public TerrainGrid Terrain => _terrain.Value;

        /// <summary>Nobody is met in this session (engine <c>wmap_rnd_disable</c>, the <c>-norandom</c> switch, main.c:131).</summary>
        public bool AreOff { get; set; }

        /// <summary>Somebody was met and will stand there as soon as the place is loaded.</summary>
        public bool IsPending => _pending != null;

        /// <summary>Reads the tables. A malformed file switches the meetings off, as in the original.</summary>
        public void Read()
        {
            try
            {
                MesFile rules = _texts.Read("rules/wmap_rnd.mes");
                if (rules != null) _data = WmapRndData.FromMes(rules);
            }
            catch (DatFormatException e)
            {
                Debug.LogWarning($"[WmapRnd] rules/wmap_rnd.mes is malformed — encounters disabled: {e.Message}");
            }
        }

        /// <summary>The hour of the next check and how often each entry was met (<c>wmap_rnd_save</c>).</summary>
        public void Capture(WorldSaveData save)
        {
            save.WmapNextFireMs = _nextFireMs;
            save.WmapTriggers = null;
            if (_triggerCounts.Count == 0) return;
            save.WmapTriggers = new List<WmapTriggerRecord>();
            foreach (KeyValuePair<int, int> met in _triggerCounts)
                save.WmapTriggers.Add(new WmapTriggerRecord { Num = met.Key, Count = met.Value });
        }

        public void Restore(WorldSaveData save)
        {
            _nextFireMs = save.WmapNextFireMs;
            _triggerCounts.Clear();
            if (save.WmapTriggers == null) return;
            foreach (WmapTriggerRecord met in save.WmapTriggers) _triggerCounts[met.Num] = met.Count;
        }

        /// <summary>On foot and in the rest menu: the check at its hour (<c>wmap_rnd_timeevent_process</c>), and those who were
        /// met before and whose place is loaded now.</summary>
        public void Tick()
        {
            SpawnPending();
            if (_travel.IsActive || !TakeCheck()) return;
            // wmap_rnd_check asks whether the rest interface is up (wmap_rnd.c:1003): the menu counts, not only an hour slept.
            if (!Roll(_world.PlayerGlobalTile, isSleeping: _world.RestMenuOpen)) return;

            // retail 0x559602-0x559627: a map that is up is closed and refuses to open for four seconds, otherwise an open rest
            // menu is closed.
            if (_world.CloseMaps()) _travel.LockForEncounter();
            else if (_world.RestMenuOpen) _world.CloseRestMenu();
        }

        /// <summary>The check on a journey, after each hour of it.</summary>
        /// <param name="globalTile">Where the cross stands.</param>
        /// <returns>Somebody was met: the party is to be put down there, and the map stays closed for a while.</returns>
        public bool CheckJourney(Vector2Int globalTile)
        {
            if (!TakeCheck() || !Roll(globalTile, isSleeping: false)) return false;
            _travel.LockForEncounter();
            return true;
        }

        /// <summary>The check after an hour slept. Asleep one is met five times as often.</summary>
        public void CheckSleep()
        {
            if (_nextFireMs >= 0 && TakeCheck()) Roll(_world.PlayerGlobalTile, isSleeping: true);
        }

        /// <summary>For the console (<c>/encounters now</c>): the next check is due at once, and its first draw, whether anybody
        /// is met at all, passes. The rest is the game's: the place, its table and the entry.</summary>
        public void ForceCheck()
        {
            if (_world.Clock) _nextFireMs = _world.Clock.Calendar.TotalMs;
            _isCheckForced = true;
        }

        /// <summary>The tile of the k-th monster from the first (retail 0x5594E0, garbled in arcanum-ce; k begins anew for
        /// every kind, so kinds overlap): (0,1), (1,1), (1,2), (1,0), (2,1), (2,2), (2,0), (3,1)…</summary>
        public static Vector2Int SpawnOffset(int k)
            => k == 0 ? new Vector2Int(0, 1) : new Vector2Int((k - 1) / 3 + 1, k % 3);

        // True when a check is due. The next one is set at once, 300 to 700 game minutes on (wmap_rnd_schedule).
        private bool TakeCheck()
        {
            if (_data == null || !_world.Clock) return false;
            long now = _world.Clock.Calendar.TotalMs;
            bool isDue = _nextFireMs >= 0 && now >= _nextFireMs;
            if (isDue || _nextFireMs < 0) _nextFireMs = now + 60000L * RandomBetween(300, 700);
            return isDue;
        }

        // The gates of the time event (retail 0x5595B0: the land between the places, and outside all of them), then
        // wmap_rnd_check for the tile.
        private bool Roll(Vector2Int globalTile, bool isSleeping)
        {
            if (AreOff || !_world.IsOnOverland || _world.CurrentAreaId() != 0) return false;
            WorldObject player = _world.Player;
            var context = new WmapRndContext
            {
                TileX = globalTile.x,
                TileY = globalTile.y,
                Sleeping = isSleeping,
                Hour = (int)_world.Clock.Hour,
                // The tables say "MaxLevel: 50" for "to the end of the game": a level past retail's last one (NoLevelLimit)
                // meets what level 50 meets.
                PcLevel = player && player.Critter != null ? Mathf.Min(player.Critter.Level, LevelTable.RetailMaxLevel) : 1,
                InTown = _world.TownMapAt(globalTile) != 0, // townmap_get(sector) != 0 (retail 0x558EDC)
                GlobalFlagSet = flag => _state.GlobalFlag(flag) != 0,
                WmapTerrainAt = TerrainAt,
                RandomBetween = _isCheckForced ? PassFirst() : RandomBetween,
                TriggerCounts = _triggerCounts,
            };
            _isCheckForced = false;
            if (!WmapRndCheck.TryRoll(_data, in context, out WmapRndEncounter met)) return false;
            _pending = met;
            _pendingAt = globalTile;
            _pendingDeparture = _travel.IsActive ? CaptureDeparture() : null;
            Debug.Log($"[WmapRnd] encounter — table {met.TableIndex}, entry {{{met.MessageNum}}} at {globalTile}.");
            return true;
        }

        private static Func<int, int, int> PassFirst()
        {
            bool isFirst = true;
            return (low, high) =>
            {
                if (!isFirst) return RandomBetween(low, high);
                isFirst = false;
                return low;
            };
        }

        /// <summary>Puts those who were met where they belong (<c>wmap_rnd_encounter_spawn</c>, retail 0x559260), once the
        /// party has been put down. They are ordinary creatures: whether they attack is their faction's matter.</summary>
        public void SpawnPending()
        {
            if (_pending == null || !_world.IsPartyPutDown) return;
            WmapRndEncounter met = _pending;
            Departure departure = _pendingDeparture;
            _pending = null;
            _pendingDeparture = null;

            // They stand round the tile of the roll: the party's own on foot and at rest, the middle of the sector under the
            // cross on a journey. A journey broken off lands on that very sector (WorldMapWindow.Land), so it is loaded by now,
            // unless it cannot be built here and the landing fell back on an earlier one. The original fills such a sector with
            // one plain tile and puts the monsters on it, ours lets them go.
            Vector2Int at = _world.GlobalToRenderTile(_pendingAt);
            if (_world.IsSectorLoaded(at)) Spawn(met, at, departure);
            else Debug.Log($"[WmapRnd] the encounter at {_pendingAt} is in a sector that cannot be loaded — let go.");
        }

        private void Spawn(WmapRndEncounter met, Vector2Int at, Departure departure)
        {
            bool isJourney = departure != null;
            Vector2Int partyAt = isJourney ? _world.GlobalToRenderTile(departure.Party) : _world.PlayerTile;
            Vector2Int origin = at + (RandomBetween(1, 100) < 51 ? new Vector2Int(-6, 0) : new Vector2Int(0, -6));
            int spawned = 0;
            foreach ((int basicPrototype, int count) in met.Spawns)
            {
                // The numbers of the table are basic prototypes (wmap_rnd_encounter_build_object → sub_4685A0, retail 0x468867).
                int proto = basicPrototype + ArcanumSectorDemo.BasicPrototypeOffset;
                for (int k = 0; k < count; k++)
                {
                    Vector2Int meant = origin + SpawnOffset(k);
                    Vector2Int tile = meant;
                    if (_world.IsTerrainBlocked(meant))
                    {
                        Vector2Int? displaced = Displace(departure, RandomBetween(0, NoDirection));
                        if (!displaced.HasValue) continue;
                        tile = displaced.Value;
                    }

                    // Whoever is on the tile, a body too, keeps the monster away. On a journey the party is not there yet when
                    // the original looks.
                    if (_world.IsCreatureAt(tile, ignoreParty: isJourney)) continue;
                    WorldObject monster = _world.SpawnCreature(proto, tile, meant, partyAt);
                    if (!monster) continue;
                    // They face the place they were rolled for (retail 0x55945A-0x55949F).
                    if (tile != at) _world.SetRotation(monster, LocationMath.Rotation(tile.x, tile.y, at.x, at.y));
                    spawned++;
                }
            }

            Debug.Log($"[WmapRnd] spawned {spawned} monster(s) round {_pendingAt} (entry {{{met.MessageNum}}}).");
        }

        // A free tile for a monster whose own is blocked. Only such a one costs a draw of the direction.
        private Vector2Int? Displace(Departure departure, int direction)
        {
            if (departure == null)
            {
                List<Vector2Int> path = FreeTiles(direction);
                return path.Count == 0 ? null : path[0];
            }

            // Those who came before it may have taken one of them.
            foreach (Vector2Int step in departure.Paths[direction])
            {
                Vector2Int tile = _world.GlobalToRenderTile(step);
                if (!_world.IsCreatureAt(tile, ignoreParty: true)) return tile;
            }

            return null;
        }

        private Departure CaptureDeparture()
        {
            var departure = new Departure { Party = _world.PlayerGlobalTile };
            Vector2Int toGlobal = _world.PlayerGlobalTile - _world.PlayerTile;
            // Directions that may never be drawn are looked at too, so no door's script may run.
            ActorTraversal walk = _world.WalkOfPlayer(isPreview: true);
            for (int direction = 0; direction <= NoDirection; direction++)
            {
                List<Vector2Int> path = FreeTiles(direction, walk);
                for (int i = 0; i < path.Count; i++) path[i] += toGlobal;
                departure.Paths[direction] = path;
            }

            return departure;
        }

        /// <summary>The free tiles on the way six tiles out from the party (<c>target_find_displacement_loc</c>, 0x4F4E40). It
        /// looks at the starting tile before it walks, and without a path or a direction that is the only one. The party's own
        /// tile may be free: on a journey it is switched off, and <c>object_list_location</c> (0x4409F9) does not see it.</summary>
        internal List<Vector2Int> FreeTiles(int direction, ActorTraversal walk = null)
        {
            const int Distance = 6;
            Vector2Int start = _world.PlayerTile;
            List<Vector2Int> path = direction == NoDirection ? new List<Vector2Int>()
                : Pathfinding.FindCombatPath(start, start + IsoProjection.DirDelta[direction] * Distance, walk ?? _world.WalkOfPlayer(isPreview: false));
            if (path.Count >= Distance + 2) path.Clear();
            path.Insert(0, start);
            path.RemoveAll(tile => _world.IsCreatureAt(tile, ignoreParty: false) || _world.IsTerrainBlocked(tile));
            return path;
        }

        // The country of a tile as the tables count it (1-9), 0 when there is none.
        private int TerrainAt(long tileX, long tileY)
            => Terrain == null ? WmapTerrain.Invalid : WmapTerrain.FromTerrainId(Terrain.TerrainId((int)(tileX >> 6), (int)(tileY >> 6)));

        private TerrainGrid ReadTerrain()
        {
            string overland = _tables.Maps?.GetName(1);
            string path = overland != null ? ("maps/" + overland).ToLowerInvariant() + "/terrain.tdf" : null;
            if (path == null || _vfs == null || !_vfs.Exists(path)) return null;
            try
            {
                return TerrainGrid.Read(_vfs.ReadAllBytes(path));
            }
            catch (DatFormatException e)
            {
                Debug.LogWarning($"[WmapRnd] {path} cannot be read: {e.Message}");
                return null;
            }
        }

        // random_between: both ends can come up.
        private static int RandomBetween(int low, int high) => UnityEngine.Random.Range(low, high + 1);
    }
}
