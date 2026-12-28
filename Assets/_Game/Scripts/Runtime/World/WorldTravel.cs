using System.Collections.Generic;
using Arcanum.Formats.World;
using Arcanum.Runtime.Character;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>What a journey over the world map needs of the world that is left.</summary>
    public interface ITravelWorld
    {
        WorldObject Player { get; }
        Critter LocalCritter { get; }
        Vector2Int PlayerGlobalTile { get; }

        /// <summary>The number of the map the party is on, in <c>rules/MapList.mes</c>.</summary>
        int CurrentMapId { get; }

        int CurrentTownMap { get; }
        bool TryGetMapEntry(out MapListEntry entry);
        bool SectorIsBlocked(int x, int y);

        /// <summary>The player leaves combat mode, unless the party is under attack.</summary>
        bool LeaveCombatModeFor();

        string CannotTravelInCombatText { get; }
        IEnumerable<WorldObject> AllFollowersOf(WorldObject leader);
        void StopAttacking(WorldObject critter);

        /// <summary>The player finishes the step under way and forgets where it was going and what for.</summary>
        void StopPlayer();

        void AllowAttacking(WorldObject follower);

        /// <summary>The object is switched on or off as in <c>critter_toggle_on_off</c>, and its picture with it.</summary>
        void SwitchPlayer(bool off);

        /// <summary>The music and the sounds of the place that is left are over for good.</summary>
        void SilenceSchemes();

        void PassHour();
    }

    /// <summary>A journey over the world map (engine <c>wmap_ui.c</c>): when the map may open, what setting out does to the
    /// party, and what an hour of it is. The map window moves the party (<see cref="UI.WorldMapWindow"/>), the areas are
    /// <see cref="WorldAreas"/>. Lives as long as a session.</summary>
    public sealed class WorldTravel
    {
        private const int EncounterLine = 602;   // mes/WorldMap.mes "You cannot access the World Map during an encounter."
        private const int UnavailableLine = 605; // "The World Map is not available."
        private const float EncounterLockSeconds = 4f;

        private readonly ITravelWorld _world;
        private readonly WorldAreas _areas;
        private readonly TownMapBook _maps;
        private readonly GameEvents _events;
        private readonly UI.HudMessages _messages;
        private bool _isActive;
        private bool _hasSwitchedPlayerOff;

        public WorldTravel(ITravelWorld world, WorldAreas areas, TownMapBook maps, GameEvents events, UI.HudMessages messages)
        {
            _world = world;
            _areas = areas;
            _maps = maps;
            _events = events;
            _messages = messages;
        }

        /// <summary>Realtime until which the world map refuses to open (engine END_RANDOM_ENCOUNTER, 4 s).</summary>
        public float LockedUntil { get; private set; }

        /// <summary>A journey is under way (engine <c>WMAP_UI_STATE_MOVING</c>). Entering it (wmap_ui.c:1683-1698) the player's
        /// object is switched off — nothing in the world it left sees or attacks it — its followers and it stop fighting, and
        /// the travel music starts; leaving it (:1714-1724) the object is switched back on before the party is put down. The
        /// walking encounter pump defers to the journey meanwhile, and the timed save waits.</summary>
        public bool IsActive
        {
            get => _isActive;
            set
            {
                if (_isActive == value) return;
                _isActive = value;
                WorldObject player = _world.Player;
                if (value)
                {
                    if (player && !player.Off)
                    {
                        _world.SwitchPlayer(off: true);
                        _hasSwitchedPlayerOff = true;
                        _world.StopAttacking(player);
                    }

                    _world.SilenceSchemes();
                }
                else if (_hasSwitchedPlayerOff)
                {
                    _hasSwitchedPlayerOff = false;
                    if (player && player.Off)
                    {
                        _world.SwitchPlayer(off: false);
                        // wmap_ui.c:1419,1720 — leaving the moving state releases Back Off.
                        foreach (WorldObject follower in _world.AllFollowersOf(player)) _world.AllowAttacking(follower);
                    }
                }

                _events.World.RaiseTravelChanged(value);
            }
        }

        /// <summary>The engine's tests before the map window is built (<c>wmap_ui_open_internal</c>, retail 0x5607E0), in its
        /// order: no player, or the player dead or unconscious — nothing happens; an encounter in the last four seconds — line
        /// 602; the party in a blocked sector — line 605; the party under attack — line 600, otherwise the player leaves
        /// combat mode. Only that last step changes anything. True = the map may open.</summary>
        public bool MayOpenMap()
        {
            Critter pc = _world.LocalCritter;
            if (!_world.Player || pc == null || pc.Stats.Hp <= 0 || (pc.Body && pc.Body.IsDead) || CombatStats.IsUnconscious(pc)) return false;
            if (Time.realtimeSinceStartup < LockedUntil) return Refuse(_maps.Line(EncounterLine));
            Vector2Int at = _world.PlayerGlobalTile;
            if (_world.SectorIsBlocked(at.x, at.y)) return Refuse(_maps.Line(UnavailableLine));
            return _world.LeaveCombatModeFor() || Refuse(_world.CannotTravelInCombatText);
        }

        /// <summary>The map opens, over the town or the world: the player stops (<c>sub_424070</c> at priority 4,
        /// wmap_ui.c:1231).</summary>
        public void StopForMap() => _world.StopPlayer();

        /// <summary>The location the world map shows the party at (engine <c>wmap_ui_create</c>,
        /// wmap_ui.c:1467-1482): its own tile on the overland; on any other map, the location of the area
        /// that map belongs to (MapList <c>Area:</c>). False when the engine would refuse the world map
        /// ("The World Map is not available.") — the map is not in the list, or its area is −1.</summary>
        public bool TryGetLocation(out long tileX, out long tileY)
        {
            Vector2Int own = _world.PlayerGlobalTile;
            tileX = own.x;
            tileY = own.y;
            if (!_world.TryGetMapEntry(out MapListEntry entry)) return false;
            if (entry.Type == MapType.StartMap) return true;
            if (entry.Area == -1) return false;
            tileX = tileY = 0;
            if (_areas.TryGet(entry.Area, out Area area))
            {
                tileX = area.TileX;
                tileY = area.TileY;
            }

            return true;
        }

        /// <summary>Whether a route can be plotted on the world map from here (engine <c>dword_66D880</c>, set in
        /// <c>sub_560EF0</c>): the party is on the map the world map is keyed to (<c>MapKeyedTo:</c> in
        /// <c>WorldMap/WorldMap.mes</c>) and not inside a town map.</summary>
        public bool CanPlotRoute(int mapKeyedTo) => _world.CurrentMapId == mapKeyedTo && _world.CurrentTownMap == TownMapTable.None;

        /// <summary>A journey sets out, or goes on from a waypoint (engine <c>sub_565140</c>, retail 0x565140): every spell the
        /// player keeps up is let go (<c>magictech_demaintain_spells</c>).</summary>
        public void BeginLeg()
        {
            Critter pc = _world.LocalCritter;
            if (pc != null) Casting.Maintenance?.EndAll(pc);
        }

        /// <summary>An hour of a journey passes (engine <c>sub_564EE0</c> → <c>timeevent_inc_datetime</c>, the same jump of the
        /// clock an hour slept makes): the clock moves on, and what was due meanwhile, fatigue recovery or poison, happens
        /// once.</summary>
        public void PassHour() => _world.PassHour();

        /// <summary>A random encounter fired while a window that the engine closes for it was up
        /// (<c>wmap_rnd_timeevent_process</c>, retail 0x559602-0x559627): the map refuses to open for the next four real
        /// seconds (<c>wmap_ui_encounter_start</c>).</summary>
        public void LockForEncounter() => LockedUntil = Time.realtimeSinceStartup + EncounterLockSeconds;

        /// <summary>The place the party is at is not on the world map: the player is told that there is none (605).</summary>
        public void TellUnavailable() => Refuse(_maps.Line(UnavailableLine));

        private bool Refuse(string text)
        {
            _messages.Hint(text);
            return false;
        }
    }
}
