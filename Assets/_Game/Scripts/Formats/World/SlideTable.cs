using System.Collections.Generic;
using Arcanum.Formats.Text;

namespace Arcanum.Formats.World
{
    /// <summary>One endgame/death slide from <c>rules/slide.mes</c>: a full-screen 8-bit BMP in the
    /// module's <c>slide/</c> folder plus a narration MP3 in <c>sound/speech/slide/</c>.</summary>
    public sealed class SlideEntry
    {
        public int Id;
        public string Bmp; // file name within slide/
        public string Mp3; // file name within sound/speech/slide/
    }

    /// <summary>
    /// Reads <c>rules/slide.mes</c> (the engine's <c>gameslide.c</c> table): each entry is
    /// <c>{id}{bmp mp3}</c>. Scripts queue slides by id (<c>SAT_QUEUE_SLIDE</c>) and the endgame plays
    /// the queue (<c>SAT_END_GAME_AND_PLAY_SLIDES</c>); slide 0 is the default death slide, used when
    /// the player dies with nothing queued.
    /// </summary>
    public sealed class SlideTable
    {
        /// <summary>The default death slide id (used when script 998 queues nothing).</summary>
        public const int DefaultDeathSlide = 0;

        private readonly Dictionary<int, SlideEntry> _byId = new Dictionary<int, SlideEntry>();

        public SlideEntry Get(int id) => _byId.TryGetValue(id, out SlideEntry e) ? e : null;

        public IEnumerable<SlideEntry> Entries => _byId.Values;

        public int Count => _byId.Count;

        public static SlideTable Read(MesFile mes)
        {
            var table = new SlideTable();
            if (mes == null) return table;

            foreach (KeyValuePair<int, string> kv in mes.Entries)
            {
                string[] parts = kv.Value.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                table._byId[kv.Key] = new SlideEntry { Id = kv.Key, Bmp = parts[0], Mp3 = parts[1] };
            }
            return table;
        }
    }
}
