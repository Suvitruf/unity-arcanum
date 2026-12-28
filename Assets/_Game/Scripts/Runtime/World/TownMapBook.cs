using System;
using System.Collections.Generic;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The town maps (engine <c>townmap.c</c>): the index <c>rules/townmap.mes</c>, each map's <c>.tmi</c> layout, which of
    /// its tiles the hero has seen (<c>&lt;name&gt;.tmf</c> in the engine's save) and the notes on it (<c>&lt;name&gt;.tmn</c>).
    /// The player's own notes on the world map lie here as well. Lives as long as a session.
    /// </summary>
    public sealed class TownMapBook
    {
        private readonly DatVirtualFileSystem _vfs;
        private readonly GameTexts _texts;
        private readonly Dictionary<int, TownMapInfo> _infos = new Dictionary<int, TownMapInfo>();
        private readonly Dictionary<int, TownMapFog> _fogs = new Dictionary<int, TownMapFog>();
        private readonly Dictionary<int, byte[]> _savedFogs = new Dictionary<int, byte[]>(); // not yet opened
        private readonly Dictionary<int, TownMapNotes> _notes = new Dictionary<int, TownMapNotes>();
        private readonly Dictionary<int, byte[]> _savedNotes = new Dictionary<int, byte[]>(); // not yet opened
        private TownMapTable _index;

        public TownMapBook(DatVirtualFileSystem vfs, GameTexts texts)
        {
            _vfs = vfs;
            _texts = texts;
        }

        /// <summary>A tile of a town map became known, or a whole map: the map window redraws while it is open.</summary>
        public event Action<int> FogChanged;

        public TownMapTable Index => _index ??= TownMapTable.FromMes(_texts.Read("rules/townmap.mes"));

        /// <summary><c>mes/WorldMap.mes</c>: the map window's rollover texts (499–512) and refusals (600–640).</summary>
        public MesFile Text => _texts.File("mes/WorldMap.mes");

        /// <summary>The notes the player wrote on the world map (the cut "Message Quill", <c>GameplaySettings.PlayerMapNotes</c>).
        /// Positions are world-map pixels from the top-left corner. Kept, and saved, whether or not the feature is switched
        /// on.</summary>
        public TownMapNotes WorldMapNotes { get; private set; } = new TownMapNotes();

        /// <summary>The map coordinate last pointed at on the world map (engine <c>stru_64E7E8</c>): x = map width − sector x
        /// (the axis is mirrored), y = sector y. The town map shows it unchanged.</summary>
        public Vector2Int CursorCoords { get; set; }

        /// <summary>A line of <see cref="Text"/>, or "" when it is missing.</summary>
        public string Line(int line) => Text != null && Text.TryGet(line, out string text) ? text : "";

        /// <summary>A town map's layout (engine <c>townmap_info</c>); null when the map has no <c>.tmi</c>.</summary>
        public TownMapInfo InfoOf(int map)
        {
            if (map == TownMapTable.None) return null;
            if (_infos.TryGetValue(map, out TownMapInfo info)) return info;
            string name = Index?.Name(map);
            byte[] data = name != null ? ReadFile(TownMapTable.InfoPath(name)) : null;
            info = data != null ? TownMapInfo.Read(data) : null;
            _infos[map] = info;
            return info;
        }

        /// <summary>The player's knowledge of a town map; null when the map has no layout.</summary>
        public TownMapFog FogOf(int map)
        {
            if (_fogs.TryGetValue(map, out TownMapFog fog)) return fog;
            TownMapInfo info = InfoOf(map);
            if (info == null) return null;
            _savedFogs.TryGetValue(map, out byte[] saved);
            _savedFogs.Remove(map);
            fog = new TownMapFog(info, saved);
            _fogs[map] = fog;
            return fog;
        }

        /// <summary>Engine <c>townmap_tile_known_get</c>: the tile's bit is set AND its bitmap exists.</summary>
        public bool IsTileKnown(int map, int index)
        {
            TownMapFog fog = FogOf(map);
            return fog != null && fog.IsKnown(index) && _vfs.Exists(TownMapTable.TilePath(Index.Name(map), index));
        }

        /// <summary>The picture of a tile, or null when there is none.</summary>
        public byte[] ReadTile(int map, int index) => ReadFile(TownMapTable.TilePath(Index.Name(map), index));

        /// <summary>Engine <c>townmap_mark_visited</c>: the map tile that shows a tile of the world becomes known.</summary>
        public void MarkVisited(int map, Vector2Int globalTile)
        {
            TownMapInfo info = InfoOf(map);
            if (info == null) return;
            int index = info.TileIndexAt(globalTile.x, globalTile.y);
            if (index >= 0 && FogOf(map).SetKnown(index)) FogChanged?.Invoke(map);
        }

        /// <summary>A whole map becomes known (<c>SAT_UNFOG_TOWNMAP</c> → <c>townmap_set_known(map, true)</c>).</summary>
        public void Reveal(int map)
        {
            TownMapFog fog = FogOf(map);
            if (fog == null) return;
            fog.SetAll(true);
            FogChanged?.Invoke(map);
        }

        /// <summary>The notes of a town map; null for <see cref="TownMapTable.None"/>.</summary>
        public TownMapNotes NotesOf(int map)
        {
            if (map == TownMapTable.None) return null;
            if (_notes.TryGetValue(map, out TownMapNotes notes)) return notes;
            _savedNotes.TryGetValue(map, out byte[] saved);
            _savedNotes.Remove(map);
            notes = TownMapNotes.Read(saved);
            _notes[map] = notes;
            return notes;
        }

        /// <summary>Engine <c>wmap_ui_mark_townmap</c> (0x564AF0): a quest mark at a tile, with a name to it. None when
        /// another note already sits within 9 map pixels.</summary>
        public bool AddMark(int map, Vector2Int globalTile, string name)
        {
            TownMapInfo info = InfoOf(map);
            if (info == null) return false;
            info.TryLocToCoords(globalTile.x, globalTile.y, out int x, out int y); // outside the picture: 0,0, as the engine
            TownMapNotes notes = NotesOf(map);
            if (notes.Find(x, y) != null) return false;
            if (notes.Add(x, y, MapNoteType.Quest, name, MapNote.SystemFlag) != null) return true;
            Debug.LogWarning("[TownMap] the town map's notes are full; the mark was not added.");
            return false;
        }

        public void Capture(Saves.WorldSaveData save)
        {
            save.WorldMapNotes = WorldMapNotes.Notes.Count > 0 ? Convert.ToBase64String(WorldMapNotes.Write()) : null;
            Dictionary<int, string> notes = null, fogs = null;
            foreach (KeyValuePair<int, TownMapNotes> entry in _notes)
                if (entry.Value.Notes.Count > 0) Put(ref notes, entry.Key, entry.Value.Write());
            foreach (KeyValuePair<int, byte[]> entry in _savedNotes) Put(ref notes, entry.Key, entry.Value);
            foreach (KeyValuePair<int, TownMapFog> entry in _fogs) Put(ref fogs, entry.Key, entry.Value.Bits);
            foreach (KeyValuePair<int, byte[]> entry in _savedFogs) Put(ref fogs, entry.Key, entry.Value);
            save.TownMapNotes = notes;
            save.TownMapFog = fogs;
        }

        public void Restore(Saves.WorldSaveData save)
        {
            _notes.Clear();
            _fogs.Clear();
            Take(save?.TownMapNotes, _savedNotes, "notes");
            Take(save?.TownMapFog, _savedFogs, "fog");
            WorldMapNotes = new TownMapNotes();
            if (string.IsNullOrEmpty(save?.WorldMapNotes)) return;
            try { WorldMapNotes = TownMapNotes.Read(Convert.FromBase64String(save.WorldMapNotes)); }
            catch (FormatException) { Debug.LogWarning("[WorldMap] unreadable world-map notes in the save."); }
        }

        private static void Put(ref Dictionary<int, string> table, int map, byte[] data)
            => (table ??= new Dictionary<int, string>())[map] = Convert.ToBase64String(data);

        private static void Take(Dictionary<int, string> from, Dictionary<int, byte[]> to, string what)
        {
            to.Clear();
            if (from == null) return;
            foreach (KeyValuePair<int, string> entry in from)
            {
                try { to[entry.Key] = Convert.FromBase64String(entry.Value); }
                catch (FormatException) { Debug.LogWarning($"[TownMap] unreadable {what} of town map {entry.Key} in the save."); }
            }
        }

        private byte[] ReadFile(string path) => _vfs != null && _vfs.Exists(path) ? _vfs.ReadAllBytes(path) : null;
    }
}
