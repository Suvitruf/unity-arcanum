using System.Collections.Generic;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    // Journeys over the world map: what WorldTravel and RandomEncounters ask of the world.
    public sealed partial class ArcanumSectorDemo : ITravelWorld, IEncounterWorld
    {
        bool IEncounterWorld.IsPartyPutDown => !_transitioning && !_pendingJump.HasValue && _playerObject && _playerCtrl;

        bool IEncounterWorld.IsOnOverland
        {
            get
            {
                string name = _tables.Maps?.GetName(1);
                return name != null && string.Equals(_map.Folder, "maps/" + name, System.StringComparison.OrdinalIgnoreCase);
            }
        }

        int IEncounterWorld.TownMapAt(Vector2Int globalTile) => TownMapAt(globalTile);

        bool IEncounterWorld.IsSectorLoaded(Vector2Int tile) => _map.State != null && _map.State.IsSectorLoaded(WorldState.SectorOf(tile.x, tile.y));

        bool IEncounterWorld.IsTerrainBlocked(Vector2Int tile) => _map.State.IsTerrainBlocked(tile);

        bool IEncounterWorld.IsCreatureAt(Vector2Int tile, bool ignoreParty) => CritterAt(tile, countDead: true, ignoreParty);

        ActorTraversal IEncounterWorld.WalkOfPlayer(bool isPreview) => isPreview
            ? new ActorTraversal(this, _playerObject, ignoreCritters: true, preview: true)
            : MovementFor(_playerObject, ignoreCritters: true);

        // Ordinary creatures, without OCF_ENCOUNTER: that is for those a script makes.
        WorldObject IEncounterWorld.SpawnCreature(int proto, Vector2Int tile, Vector2Int createdAt, Vector2Int partyAt)
            => SpawnWorldActor(proto, tile, createdAt: createdAt, partyAt: partyAt);

        void IEncounterWorld.SetRotation(WorldObject creature, int rotation) => SetRotation(creature, rotation);

        bool IEncounterWorld.CloseMaps()
        {
            bool isAnyOpen = false;
            if (!_windows) return false;
            if (_windows.TryGetOpenWindow(out UI.WorldMapWindow world))
            {
                world.Close();
                isAnyOpen = true;
            }

            if (_windows.TryGetOpenWindow(out UI.LocalMapWindow town))
            {
                town.Close();
                isAnyOpen = true;
            }

            return isAnyOpen;
        }

        /// <summary>For the button of the interface that opens the map (<see cref="UI.WorldMapWindow.OpenMap"/>).</summary>
        internal WorldTravel Travel => _travel;

        /// <summary>A line of <c>mes/WorldMap.mes</c>, or "" when it is missing.</summary>

        // ── blocked sectors ───────────────────────────────────────────────────────────────────────────

        /// <summary><see cref="Script.IScriptHost"/>: <c>SAT_TOGGLE_SECTOR_BLOCKED</c>, on the current map.</summary>
        public void ToggleSectorBlocked(int x, int y) => _sectorFiles.ToggleBlocked(_map.Folder, x, y);

        /// <summary><see cref="Script.IScriptHost"/>: <c>SCT_SECTOR_IS_BLOCKED</c>, on the current map.</summary>
        public bool SectorIsBlocked(int x, int y) => _sectorFiles.IsBlocked(_map.Folder, x, y);

        /// <summary>The path of a journey between two sectors of the map the party is on
        /// (<see cref="SectorFiles.FindRoute"/>).</summary>
        public int MakeWorldPath(Vector2Int fromSector, Vector2Int toSector, byte[] steps, int start, int max)
        {
            return _sectorFiles.FindRoute(_map.Folder, _encounters.Terrain, fromSector, toSector, steps, start, max);
        }

        // ── what a journey asks of the world. What is public answers by itself ────────────────────────

        int ITravelWorld.CurrentMapId => CurrentMapId;

        bool ITravelWorld.TryGetMapEntry(out MapListEntry entry) => TryGetMapEntry(out entry);

        IEnumerable<WorldObject> ITravelWorld.AllFollowersOf(WorldObject leader) => AllFollowersOf(leader);

        void ITravelWorld.StopAttacking(WorldObject critter) => StopAttacking(critter);

        void ITravelWorld.StopPlayer()
        {
            if (_playerCtrl) _playerCtrl.DropEverything();
        }

        void ITravelWorld.AllowAttacking(WorldObject follower) => AllowAttacking(follower);

        // critter_toggle_on_off for the player's own object: the OF_OFF state and the picture, but the
        // GameObject stays active — it carries the controller and the camera's target.
        void ITravelWorld.SwitchPlayer(bool off)
        {
            _playerObject.Off = off;
            _playerObject.ObjectFlags = off ? _playerObject.ObjectFlags | (uint)OF_Off : _playerObject.ObjectFlags & ~(uint)OF_Off;
            if (_playerObject.View) _playerObject.View.enabled = !off;
        }

        void ITravelWorld.SilenceSchemes() => _musicScheme = _ambientScheme = 0; // see MusicService.SetTravel

        void ITravelWorld.PassHour()
        {
            if (_timeOfDay) _timeOfDay.Skip(1f);
            _sim?.ClockJumped(GameSecondsPerHour);
        }

        internal void KeepWalkerInView()
        {
            if (_camController && _playerObject) _camController.KeepInView(_playerObject.transform);
        }

        /// <summary>The map the world map travels over — the one of type START_MAP
        /// (<c>map_by_type(MAP_TYPE_START_MAP)</c>, wmap_ui.c:1771); 1 when the list names none.</summary>
        public int StartMapId => StartMap?.MapId ?? 1;

        private MapListEntry? StartMap
        {
            get
            {
                if (_tables.Maps != null)
                    foreach (MapListEntry entry in _tables.Maps.Entries)
                        if (entry.Type == MapType.StartMap)
                            return entry;
                return null;
            }
        }

        /// <summary>Whether a map transition is under way — the map window waits it out.</summary>
        public bool IsChangingMap => _transitioning || _pendingJump.HasValue;
    }
}
