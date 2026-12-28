using UnityEngine;

namespace Arcanum.Runtime.World
{
    public sealed partial class ArcanumSectorDemo
    {
        private int _musicScheme, _ambientScheme;   // what is heard, and goes into the save

        // objlist_notify_sector_changed (retail 0x4F2330): the sounds of a sector replace what is heard, and a
        // sector without its own leaves everything as it was.
        private void TickSectorSound()
        {
            if (_transitioning || !_playerCtrl) return;
            Vector2Int global = PlayerGlobalTile;
            Vector2Int sector = WorldState.SectorOf(global.x, global.y);
            if (sector == _map.HeardSector) return;
            Vector2Int tile = PlayerTile;
            if (!_map.Sectors.TryGetValue(WorldState.SectorOf(tile.x, tile.y), out SectorHandle handle)) return; // not read yet
            _map.HeardSector = sector;
            if (handle.MusicScheme != 0 || handle.AmbientScheme != 0) SetScheme(handle.MusicScheme, handle.AmbientScheme);
        }

        private void SetScheme(int music, int ambient)
        {
            _musicScheme = music;
            _ambientScheme = ambient;
            _events?.World.RaiseSchemeChanged(music, ambient);
        }

        // gsound_load (retail 0x41B0F0): a loaded game goes on with the sounds it was saved with, whatever the
        // sector has. A new game starts with those of the map.
        private void RestoreSchemes()
        {
            PublishMapScheme();
            Saves.WorldSaveData saved = _saves?.Data?.World;
            if (saved == null || string.IsNullOrEmpty(saved.Map) || !saved.MusicScheme.HasValue) return;
            SetScheme(saved.MusicScheme.Value, saved.AmbientScheme ?? 0);
            Vector2Int global = PlayerGlobalTile;
            _map.HeardSector = WorldState.SectorOf(global.x, global.y);
        }
    }
}
