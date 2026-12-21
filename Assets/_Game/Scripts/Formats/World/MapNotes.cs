using System.Collections.Generic;
using System.IO;

namespace Arcanum.Formats.World
{
    /// <summary>The marker kinds of the map window (engine <c>WmapNoteType</c>, wmap_ui.c:37-45). The
    /// number is the index into the engine's table of icon arts and label colours.</summary>
    public enum MapNoteType
    {
        Note = 0,     // art 142
        Skull = 1,    // art 144
        Chest = 2,    // art 141
        Quest = 3,    // art 143 — the only kind retail ever puts on a town map
        Cross = 4,    // art 204 — the player and the followers; never stored
        Loc = 5,      // art 205 — a known area on the world map
        Waypoint = 6, // art 206
        NewLoc = 7,   // art 814 — the last discovered area
    }

    /// <summary>One map note (engine <c>WmapNote</c>, wmap_ui.c:103-112). <see cref="X"/> /
    /// <see cref="Y"/> are map pixels: town-map bitmap pixels on a town map.</summary>
    public sealed class MapNote
    {
        /// <summary>Flag 0x2: made by the game, not by the player (not editable).</summary>
        public const uint SystemFlag = 0x2;

        /// <summary>Flag 0x4: the engine's "label buffer allocated" bit. Runtime only, but the engine
        /// writes it to the file — dropped on load.</summary>
        public const uint RuntimeLabelFlag = 0x4;

        public int Id;
        public uint Flags;
        public int X;
        public int Y;
        public MapNoteType Type;
        public string Text = "";
    }

    /// <summary>
    /// The notes of one map: a town map, or the world map (the engine keeps one array per map mode and
    /// the same record for both). For a town map — the engine's <c>wmap_ui_town_notes</c> array and its save file
    /// <c>Save\Current\&lt;town map name&gt;.tmn</c> (<c>wmap_ui_town_notes_save</c> 0x560040 /
    /// <c>wmap_ui_town_notes_load</c> 0x564FD0). Little-endian: <c>int32 count</c>, <c>int32 nextId</c>,
    /// then per note <c>id, flags, x, y</c>, the label rectangle <c>x, y, 222, 50</c>, <c>type</c>, the
    /// text length and the text as single-byte characters without a terminator.
    /// </summary>
    public sealed class TownMapNotes
    {
        /// <summary>The array holds 200 notes, but adding is refused at 199 (wmap_ui.c:3453).</summary>
        public const int Capacity = 199;

        /// <summary>Ids below 200 are the world map's area markers; notes count up from here.</summary>
        public const int FirstId = 200;

        /// <summary>A note is hit within this many pixels of its position on both axes, inclusive
        /// (half of the largest note icon, 19×18 — <c>find_note_by_coords_mode</c> 0x563E00).</summary>
        public const int HitHalfSize = 9;

        public const int MaxTextLength = 249; // char str[250]

        private const int LabelWidth = 222, LabelHeight = 50; // largest icon width 19 + 203, wmap_ui.c:746

        private readonly List<MapNote> _notes = new List<MapNote>();

        public IReadOnlyList<MapNote> Notes => _notes;

        public int NextId { get; private set; } = FirstId;

        /// <summary>The note at a map pixel, searching from the newest to the oldest; null when none.</summary>
        public MapNote Find(int x, int y) => Find(x, y, HitHalfSize);

        /// <summary>The same search with another box, for a map shown scaled down.</summary>
        public MapNote Find(int x, int y, int halfSize)
        {
            for (int i = _notes.Count - 1; i >= 0; i--)
            {
                MapNote note = _notes[i];
                if (x >= note.X - halfSize && x <= note.X + halfSize
                    && y >= note.Y - halfSize && y <= note.Y + halfSize) return note;
            }
            return null;
        }

        /// <summary>Appends a note (engine <c>wmap_note_add_mode</c>, 0x564160); null when the array is full.</summary>
        public MapNote Add(int x, int y, MapNoteType type, string text, uint flags)
        {
            if (_notes.Count >= Capacity) return null;
            text ??= "";
            var note = new MapNote
            {
                Id = NextId++,
                Flags = flags,
                X = x,
                Y = y,
                Type = type,
                Text = text.Length > MaxTextLength ? text.Substring(0, MaxTextLength) : text,
            };
            _notes.Add(note);
            return note;
        }

        /// <summary>Removes a note by id, the later ones moving up (engine <c>wmap_note_remove</c>,
        /// 0x564210); false when there is no such note.</summary>
        public bool Remove(int id)
        {
            for (int i = 0; i < _notes.Count; i++)
            {
                if (_notes[i].Id != id) continue;
                _notes.RemoveAt(i);
                return true;
            }
            return false;
        }

        /// <summary>Whether a note text is worth keeping: anything but spaces (engine
        /// <c>sub_5643C0</c>). An empty or blank text deletes the note instead.</summary>
        public static bool HasText(string text)
        {
            if (text == null) return false;
            foreach (char ch in text)
                if (ch != ' ') return true;
            return false;
        }

        public static TownMapNotes Read(byte[] data)
        {
            var notes = new TownMapNotes();
            if (data == null || data.Length < 8) return notes;
            using var reader = new BinaryReader(new MemoryStream(data));
            int count = reader.ReadInt32();
            notes.NextId = reader.ReadInt32();
            for (int i = 0; i < count && notes._notes.Count < Capacity + 1; i++)
            {
                if (reader.BaseStream.Length - reader.BaseStream.Position < 40) break;
                var note = new MapNote
                {
                    Id = reader.ReadInt32(),
                    Flags = reader.ReadUInt32() & ~MapNote.RuntimeLabelFlag,
                    X = reader.ReadInt32(),
                    Y = reader.ReadInt32(),
                };
                reader.BaseStream.Position += 16; // the label rectangle is derived from x, y
                note.Type = (MapNoteType)reader.ReadInt32();
                int length = reader.ReadInt32();
                if (length < 0 || length > reader.BaseStream.Length - reader.BaseStream.Position) break;
                byte[] text = reader.ReadBytes(length);
                var chars = new char[text.Length];
                for (int c = 0; c < text.Length; c++) chars[c] = (char)text[c];
                note.Text = new string(chars);
                notes._notes.Add(note);
            }
            return notes;
        }

        public byte[] Write()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(_notes.Count);
            writer.Write(NextId);
            foreach (MapNote note in _notes)
            {
                writer.Write(note.Id);
                writer.Write(note.Flags);
                writer.Write(note.X);
                writer.Write(note.Y);
                writer.Write(note.X);
                writer.Write(note.Y);
                writer.Write(LabelWidth);
                writer.Write(LabelHeight);
                writer.Write((int)note.Type);
                string text = note.Text ?? "";
                writer.Write(text.Length);
                for (int c = 0; c < text.Length; c++) writer.Write(text[c] <= 0xFF ? (byte)text[c] : (byte)'?');
            }
            writer.Flush();
            return stream.ToArray();
        }
    }
}
